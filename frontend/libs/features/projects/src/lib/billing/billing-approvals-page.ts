import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import type { BillingRequest } from '@gggs/shared/models';
import { BillingApi } from '@gggs/shared/money';
import { SidePanel } from '@gggs/shared/ui';
import { MODEL_LABEL, REQUEST_LABEL, day, hours, isTimeBased, message, money, period } from './billing-shared';

type Tab = 'pending' | 'decided';

/** The billing approver's queue: what project managers raised for billing, with the checks to decide on. */
@Component({
  selector: 'gggs-billing-approvals-page',
  imports: [RouterLink, SidePanel],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./billing-3d.css', './billing-list.css', './billing-form.css'],
  styles: `
    .a-sum { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 0.75rem; align-items: flex-start; }
    .a-sum b.a-amount { font-size: 1.6rem; color: var(--gggs-color-primary); font-variant-numeric: tabular-nums; letter-spacing: -0.02em; }
    .a-acts { display: flex; flex-wrap: wrap; gap: 0.5rem; justify-content: flex-end; }
  `,
  template: `
    <div class="s-head">
      <h1>Billing approvals</h1>
      <div class="s-end s-pills">
        <span class="s-pill s-pill--info"><b>{{ pending().length }}</b> waiting</span>
        <span class="s-pill"><b>{{ waitingValue() }}</b> to approve</span>
        <span class="s-pill" [class.s-pill--warn]="oldest() > 3"><b>{{ oldest() }} {{ oldest() === 1 ? 'day' : 'days' }}</b> oldest</span>
      </div>
    </div>

    <section class="s-card s-fill">
      <div class="s-bar">
        <div class="s-seg" role="group" aria-label="Show">
          <button type="button" [attr.aria-pressed]="tab() === 'pending'" (click)="tab.set('pending')">Waiting ({{ pending().length }})</button>
          <button type="button" [attr.aria-pressed]="tab() === 'decided'" (click)="tab.set('decided')">Decided ({{ decided().length }})</button>
        </div>
        <label class="s-search">
          <i class="pi pi-search" aria-hidden="true"></i>
          <input type="search" placeholder="Search project, customer or milestone" aria-label="Search" [value]="search()" (input)="search.set($any($event.target).value)" />
        </label>
      </div>
      <div class="s-scroll">
        @if (error(); as e) {
          <p class="s-empty" role="alert">{{ e }}</p>
        } @else if (!loaded()) {
          <p class="s-empty">Loading…</p>
        } @else if (!shown().length) {
          <p class="s-empty">{{ tab() === 'pending' ? 'Nothing is waiting for your approval.' : 'Nothing decided in the last four months.' }}</p>
        } @else {
          <table class="s-table">
            <thead>
              <tr>
                <th scope="col" style="width: 26%">Project · customer</th>
                <th scope="col" style="width: 24%">Bills for</th>
                <th scope="col" class="h-md" style="width: 10%">Model</th>
                <th scope="col" class="r" style="width: 12%">Amount</th>
                <th scope="col" class="h-sm" style="width: 14%">Raised</th>
                <th scope="col" style="width: 14%">Status</th>
              </tr>
            </thead>
            <tbody>
              @for (row of shown(); track row.id) {
                <tr class="s-row" tabindex="0" (click)="open(row.id)" (keydown.enter)="open(row.id)">
                  <td><span class="s-two s-strong">{{ row.projectCode }} {{ row.projectName }}</span><span class="s-two">{{ row.customerName ?? 'No customer' }}</span></td>
                  <td><span class="s-two">{{ row.title }}</span><span class="s-two">{{ row.periodFrom ? period(row.periodFrom, row.periodTo) : 'Milestone' }}{{ row.hours ? ' · ' + hours(row.hours) : '' }}</span></td>
                  <td class="h-md"><span class="b-model" [class.b-model--fp]="!timeBased(row.billingType)" [class.b-model--tm]="timeBased(row.billingType)">{{ model(row.billingType) }}</span></td>
                  <td class="r num s-strong">{{ money(row.amount, row.currency) }}</td>
                  <td class="h-sm"><span class="s-two">{{ row.raisedByName ?? '—' }}</span><span class="s-two">{{ day(row.raisedOn) }}</span></td>
                  <td><span class="b-st" [class]="'b-st b-st--' + tone(row)">{{ statusLabel[row.status] }}</span></td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    </section>

    <gggs-side-panel [(visible)]="panelOpen" [wide]="true" [title]="current()?.title ?? 'Billing request'" [subtitle]="subtitle()" saveLabel="" [error]="panelError()">
      @if (current(); as r) {
        <div class="a-sum">
          <div class="stack-sm">
            <div class="s-pills">
              <span class="b-model" [class.b-model--fp]="!timeBased(r.billingType)" [class.b-model--tm]="timeBased(r.billingType)">{{ model(r.billingType) }}</span>
              <span [class]="'b-st b-st--' + tone(r)">{{ statusLabel[r.status] }}</span>
            </div>
            <span class="small">{{ r.projectCode }} {{ r.projectName }} · {{ r.customerName ?? 'No customer' }}</span>
            <span class="small muted">Raised by {{ r.raisedByName ?? 'the project manager' }} on {{ day(r.raisedOn) }}</span>
            <a class="small" [routerLink]="['/projects', r.projectId, 'billing', r.milestoneId]">Open the raise screen</a>
          </div>
          <div class="stack-sm" style="text-align: end">
            <span class="muted small">To bill</span>
            <b class="a-amount">{{ money(r.amount, r.currency, 2) }}</b>
            <span class="muted xs">{{ r.periodFrom ? period(r.periodFrom, r.periodTo) + ' · ' + hours(r.hours) : 'Milestone amount' }}</span>
          </div>
        </div>

        @if (r.note) {
          <p class="s-note"><b>Note from the project manager:</b> {{ r.note }}</p>
        }

        <div class="s-gt">
          <table class="s-table">
            <thead><tr><th scope="col">Line</th><th scope="col" class="r" style="width: 6.5rem">Hours worked</th><th scope="col" class="r" style="width: 5.5rem">Billed</th><th scope="col" class="r" style="width: 6rem">Banked added</th><th scope="col" class="r" style="width: 6.5rem">Qty</th><th scope="col" class="r" style="width: 7rem">Rate</th><th scope="col" class="r" style="width: 8rem">Amount</th></tr></thead>
            <tbody>
              @for (line of r.lines; track $index) {
                <tr>
                  <td><span class="s-two">{{ line.description }}</span>@if (line.role) {<span class="s-two">{{ line.role }}</span>}</td>
                  <td class="r num">{{ line.customerHours !== undefined && line.customerHours !== null ? hours(line.customerHours) : '—' }}</td>
                  <td class="r num">{{ line.billedHours !== undefined && line.billedHours !== null ? hours(line.billedHours) : '—' }}</td>
                  <td class="r num">{{ line.addedHours ? hours(line.addedHours) : '—' }}</td>
                  <td class="r num">{{ line.unit ? line.quantity + ' ' + line.unit.toLowerCase() : line.kind === 'Hours' ? hours(line.quantity) : line.quantity }}</td>
                  <td class="r num">{{ money(line.rate, r.currency, 2) }}</td>
                  <td class="r num">{{ money(line.amount, r.currency, 2) }}</td>
                </tr>
              }
            </tbody>
            <tfoot><tr><td colspan="6">Total</td><td class="r">{{ money(r.amount, r.currency, 2) }}</td></tr></tfoot>
          </table>
        </div>

        @if (r.files?.length || r.noDocumentReason) {
          <section class="s-sec">
            <h3>Support documents</h3>
            <div style="display: flex; flex-wrap: wrap; gap: 0.5rem">
              @for (file of r.files ?? []; track file.id) {
                <a class="s-tag" [href]="fileUrl(r, file.id)" target="_blank" rel="noopener"><i class="pi pi-file" aria-hidden="true"></i> {{ file.fileName }}</a>
              }
            </div>
            @if (r.noDocumentReason) {
              <p class="small">No document attached. Reason: {{ r.noDocumentReason }}</p>
            }
          </section>
        }

        <section class="s-sec">
          <h3>Checks</h3>
          <div class="s-checks">
            @for (check of r.checks; track check.text) {
              <div><i class="pi" [class.pi-check-circle]="check.ok" [class.s-good]="check.ok" [class.pi-exclamation-triangle]="!check.ok" [class.s-soft]="!check.ok" aria-hidden="true"></i><span>{{ check.text }}</span></div>
            }
          </div>
        </section>

        @if (r.status === 'PendingApproval') {
          <label class="s-f">
            <span>Comment (needed to return or reject)</span>
            <textarea maxlength="1000" placeholder="Say what needs to change, or why it is rejected" [value]="comment()" (input)="comment.set($any($event.target).value)"></textarea>
          </label>
          <div class="a-acts">
            <button type="button" class="btn s-danger" [disabled]="busy()" (click)="decide('reject')">Reject</button>
            <button type="button" class="btn" [disabled]="busy()" (click)="decide('return')">Return to PM</button>
            <button type="button" class="btn btn--ok" [disabled]="busy()" (click)="decide('approve')"><i class="pi pi-check" aria-hidden="true"></i> Approve for billing</button>
          </div>
        } @else if (r.decidedOn) {
          <p class="s-note" [class.s-note--ok]="r.status === 'Approved' || r.status === 'Invoiced'" [class.s-note--warn]="r.status === 'Returned'" [class.s-note--crit]="r.status === 'Rejected'">
            {{ statusLabel[r.status] }} by {{ r.decidedByName ?? 'the billing approver' }} on {{ day(r.decidedOn) }}{{ r.decisionComment ? ': ' + r.decisionComment : '.' }}
            @if (r.invoiceNumber) {
              Invoice {{ r.invoiceNumber }}.
            }
          </p>
        }
      } @else {
        <p class="muted">Loading…</p>
      }
    </gggs-side-panel>
  `,
})
export class BillingApprovalsPage {
  private readonly api = inject(BillingApi);

  /** A request to open straight away, from a notification link. */
  readonly request = input<string>();

  protected readonly statusLabel = REQUEST_LABEL;
  protected readonly day = day;
  protected readonly period = period;
  protected readonly money = money;
  protected readonly hours = hours;

  protected readonly timeBased = isTimeBased;

  protected readonly pending = signal<readonly BillingRequest[]>([]);
  protected readonly decided = signal<readonly BillingRequest[]>([]);
  protected readonly loaded = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly tab = signal<Tab>('pending');
  protected readonly search = signal('');
  protected readonly panelOpen = signal(false);
  protected readonly current = signal<BillingRequest | null>(null);
  protected readonly panelError = signal<string | null>(null);
  protected readonly comment = signal('');
  protected readonly busy = signal(false);

  protected readonly shown = computed(() => {
    const term = this.search().trim().toLowerCase();
    const rows = this.tab() === 'pending' ? this.pending() : this.decided();
    return term ? rows.filter((row) => `${row.projectCode} ${row.projectName} ${row.customerName ?? ''} ${row.title}`.toLowerCase().includes(term)) : rows;
  });
  protected readonly waitingValue = computed(() => {
    const rows = this.pending();
    const currencies = [...new Set(rows.map((row) => row.currency))];
    return currencies.length === 1 ? money(rows.reduce((sum, row) => sum + row.amount, 0), currencies[0]) : currencies.length ? `${currencies.length} currencies` : money(0, 'USD');
  });
  protected readonly oldest = computed(() => {
    const today = new Date();
    return this.pending().reduce((max, row) => {
      const [year, month, date] = row.raisedOn.split('-').map(Number);
      return Math.max(max, Math.floor((today.getTime() - new Date(year, month - 1, date).getTime()) / 86_400_000));
    }, 0);
  });
  protected readonly subtitle = computed(() => {
    const request = this.current();
    return request ? `${request.projectCode} · ${request.customerName ?? 'No customer'}` : '';
  });

  constructor() {
    void this.load();
    effect(() => {
      const id = this.request();
      if (id) {
        untracked(() => this.open(id));
      }
    });
  }

  protected fileUrl(request: BillingRequest, fileId: string): string {
    return this.api.fileUrl(request.projectId, request.milestoneId, fileId);
  }

  protected model(billingType: string): string {
    return MODEL_LABEL[billingType] ?? billingType;
  }

  protected tone(request: BillingRequest): string {
    return { PendingApproval: 'wait', Approved: 'ok', Returned: 'crit', Rejected: 'crit', Invoiced: 'paid' }[request.status];
  }

  protected async open(id: string): Promise<void> {
    this.current.set(null);
    this.comment.set('');
    this.panelError.set(null);
    this.panelOpen.set(true);
    try {
      this.current.set(await this.api.request(id));
    } catch (error) {
      this.panelError.set(message(error, 'This request could not be loaded.'));
    }
  }

  protected async decide(decision: 'approve' | 'return' | 'reject'): Promise<void> {
    const request = this.current();
    if (!request) {
      return;
    }
    if (decision !== 'approve' && !this.comment().trim()) {
      this.panelError.set(decision === 'return' ? 'Say what needs to change.' : 'Say why it is rejected.');
      return;
    }
    this.busy.set(true);
    this.panelError.set(null);
    try {
      this.current.set(await this.api.decide(request.id, decision, this.comment().trim()));
      await this.load();
    } catch (error) {
      this.panelError.set(message(error, 'The decision could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }

  private async load(): Promise<void> {
    try {
      const [pending, decided] = await Promise.all([this.api.requests('pending'), this.api.requests('decided')]);
      this.pending.set(pending);
      this.decided.set(decided);
      this.error.set(null);
    } catch (error) {
      this.error.set(message(error, 'Billing approvals could not be loaded.'));
    } finally {
      this.loaded.set(true);
    }
  }
}
