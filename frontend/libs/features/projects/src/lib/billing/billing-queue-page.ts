import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import type { BillingRequest } from '@gggs/shared/models';
import { BillingApi } from '@gggs/shared/money';
import { MODEL_LABEL, day, hours, isTimeBased, message, money, period } from './billing-shared';

type Bucket = 'toinvoice' | 'draft' | 'sent' | 'paid';
type View = Bucket | 'all';

const BUCKET_LABEL: Record<Bucket, string> = { toinvoice: 'To invoice', draft: 'Invoice draft', sent: 'Sent', paid: 'Paid' };

/** The accounts team's queue: approved billing waiting for an invoice, and how each invoice is getting on. */
@Component({
  selector: 'gggs-billing-queue-page',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./billing-3d.css', './billing-list.css', './billing-form.css'],
  styles: `
    .q-kpis { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 12rem), 1fr)); gap: 0.75rem; }
    .q-kpi { padding: 0.8rem 0.95rem; display: grid; gap: 0.15rem; }
    .q-kpi b { font-size: 1.45rem; font-weight: 700; letter-spacing: -0.02em; font-variant-numeric: tabular-nums; }
    .q-kpi--crit b { color: var(--gggs-color-danger); }
  `,
  template: `
    <div class="s-head">
      <h1>Billing queue</h1>
      <div class="s-end">
        <a class="btn btn--sm" routerLink="/invoicing"><i class="pi pi-inbox" aria-hidden="true"></i> Invoice Inbox</a>
        <a class="btn btn--sm" routerLink="/invoicing/invoices"><i class="pi pi-file" aria-hidden="true"></i> All invoices</a>
        <a class="btn btn--ghost btn--sm" routerLink="/invoicing/monthly">Monthly billing for retainers and other models</a>
      </div>
    </div>
    @if (createError(); as e) {
      <p class="s-note s-note--crit" role="alert">{{ e }}</p>
    }

    <div class="q-kpis">
      <div class="s-card q-kpi"><span class="muted xs">To invoice</span><b>{{ count('toinvoice') }}</b><span class="muted xs">{{ sum('toinvoice') }}</span></div>
      <div class="s-card q-kpi"><span class="muted xs">Invoice drafts</span><b>{{ count('draft') }}</b><span class="muted xs">Created, not sent</span></div>
      <div class="s-card q-kpi"><span class="muted xs">Sent · awaiting payment</span><b>{{ count('sent') }}</b><span class="muted xs">{{ sum('sent') }}</span></div>
      <div class="s-card q-kpi" [class.q-kpi--crit]="overdue() > 0"><span class="muted xs">Overdue</span><b>{{ overdue() }}</b><span class="muted xs">Past their due date</span></div>
    </div>

    <section class="s-card s-fill">
      <div class="s-bar">
        <div class="s-seg" role="group" aria-label="Show">
          @for (option of views; track option.key) {
            <button type="button" [attr.aria-pressed]="view() === option.key" (click)="view.set(option.key)">{{ option.label }} ({{ option.key === 'all' ? rows().length : count(option.key) }})</button>
          }
        </div>
        <label class="s-search">
          <i class="pi pi-search" aria-hidden="true"></i>
          <input type="search" placeholder="Search project, customer or invoice" aria-label="Search" [value]="search()" (input)="search.set($any($event.target).value)" />
        </label>
      </div>
      <div class="s-scroll">
        @if (error(); as e) {
          <p class="s-empty" role="alert">{{ e }}</p>
        } @else if (!loaded()) {
          <p class="s-empty">Loading…</p>
        } @else if (!shown().length) {
          <p class="s-empty">{{ view() === 'toinvoice' ? 'No approved billing is waiting for an invoice.' : 'Nothing here.' }}</p>
        } @else {
          <table class="s-table">
            <thead>
              <tr>
                <th scope="col" style="width: 24%">Project · customer</th>
                <th scope="col" style="width: 22%">Bills for</th>
                <th scope="col" class="h-md" style="width: 10%">Model</th>
                <th scope="col" class="r" style="width: 11%">Amount</th>
                <th scope="col" class="h-sm" style="width: 13%">Approved</th>
                <th scope="col" style="width: 12%">Status</th>
                <th scope="col" style="width: 9rem"><span class="sr-only">Action</span></th>
              </tr>
            </thead>
            <tbody>
              @for (row of shown(); track row.id) {
                <tr>
                  <td><span class="s-two s-strong">{{ row.projectCode }} {{ row.projectName }}</span><span class="s-two">{{ row.customerName ?? 'No customer' }}</span></td>
                  <td><span class="s-two">{{ row.title }}</span><span class="s-two">{{ row.periodFrom ? period(row.periodFrom, row.periodTo) + ' · ' + hours(row.hours) : 'Milestone' }}</span></td>
                  <td class="h-md"><span class="b-model" [class.b-model--fp]="!timeBased(row.billingType)" [class.b-model--tm]="timeBased(row.billingType)">{{ model(row.billingType) }}</span></td>
                  <td class="r num s-strong">{{ money(row.amount, row.currency) }}</td>
                  <td class="h-sm"><span class="s-two">{{ day(row.decidedOn) }}</span><span class="s-two">{{ row.decidedByName ?? '' }}</span></td>
                  <td>
                    <span [class]="'b-st b-st--' + tone(row)">{{ statusText(row) }}</span>
                    @if (row.invoiceNumber) {
                      <span class="s-two xs muted">{{ row.invoiceNumber }}</span>
                    }
                  </td>
                  <td class="r">
                    @if (bucket(row) === 'toinvoice') {
                      @if (canManage()) {
                        <button type="button" class="btn btn--primary btn--sm" [disabled]="busy()" (click)="create(row)">Create invoice</button>
                      }
                    } @else if (row.invoiceId) {
                      <a class="btn btn--sm" [routerLink]="bucket(row) === 'draft' && canManage() ? ['/invoicing/invoices', row.invoiceId, 'edit'] : ['/invoicing/invoices', row.invoiceId]">{{ bucket(row) === 'draft' ? 'Open draft' : 'View invoice' }}</a>
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    </section>

  `,
})
export class BillingQueuePage {
  private readonly api = inject(BillingApi);
  private readonly router = inject(Router);
  private readonly permissions = inject(PermissionStore);

  protected readonly day = day;
  protected readonly period = period;
  protected readonly money = money;
  protected readonly hours = hours;
  protected readonly timeBased = isTimeBased;
  protected readonly views: readonly { key: View; label: string }[] = [
    { key: 'toinvoice', label: 'To invoice' },
    { key: 'draft', label: 'Drafts' },
    { key: 'sent', label: 'Sent' },
    { key: 'paid', label: 'Paid' },
    { key: 'all', label: 'All' },
  ];

  protected readonly canManage = computed(() => this.permissions.has('project.financials.manage'));
  protected readonly rows = signal<readonly BillingRequest[]>([]);
  protected readonly loaded = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly view = signal<View>('toinvoice');
  protected readonly search = signal('');

  protected readonly busy = signal(false);
  protected readonly createError = signal<string | null>(null);

  protected readonly shown = computed(() => {
    const view = this.view();
    const term = this.search().trim().toLowerCase();
    return this.rows().filter(
      (row) =>
        (view === 'all' || this.bucket(row) === view) &&
        (!term || `${row.projectCode} ${row.projectName} ${row.customerName ?? ''} ${row.title} ${row.invoiceNumber ?? ''}`.toLowerCase().includes(term)),
    );
  });
  protected readonly overdue = computed(() => this.rows().filter((row) => row.invoiceOverdue).length);

  constructor() {
    void this.load();
  }

  protected bucket(row: BillingRequest): Bucket {
    if (row.status !== 'Invoiced' || !row.invoiceStatus) {
      return 'toinvoice';
    }
    return row.invoiceStatus === 'Paid' ? 'paid' : row.invoiceStatus === 'Sent' ? 'sent' : 'draft';
  }

  protected statusText(row: BillingRequest): string {
    return row.invoiceOverdue ? 'Overdue' : BUCKET_LABEL[this.bucket(row)];
  }

  protected tone(row: BillingRequest): string {
    if (row.invoiceOverdue) {
      return 'crit';
    }
    return { toinvoice: 'ok', draft: 'draft', sent: 'info', paid: 'paid' }[this.bucket(row)];
  }

  protected count(bucket: Bucket): number {
    return this.rows().filter((row) => this.bucket(row) === bucket).length;
  }

  protected sum(bucket: Bucket): string {
    const rows = this.rows().filter((row) => this.bucket(row) === bucket);
    const currencies = [...new Set(rows.map((row) => row.currency))];
    if (currencies.length > 1) {
      return `${currencies.length} currencies`;
    }
    return money(rows.reduce((total, row) => total + row.amount, 0), currencies[0] ?? 'USD');
  }

  protected model(billingType: string): string {
    return MODEL_LABEL[billingType] ?? billingType;
  }

  /** Makes the draft from the approved lines and opens it in the invoice editor. */
  protected async create(row: BillingRequest): Promise<void> {
    this.busy.set(true);
    this.createError.set(null);
    try {
      const invoice = await this.api.createInvoice(row.id, {});
      await this.router.navigate(['/invoicing/invoices', invoice.id, 'edit']);
    } catch (error) {
      this.createError.set(message(error, 'The invoice could not be created.'));
    } finally {
      this.busy.set(false);
    }
  }


  private async load(): Promise<void> {
    try {
      this.rows.set(await this.api.requests('queue'));
      this.error.set(null);
    } catch (error) {
      this.error.set(message(error, 'The billing queue could not be loaded.'));
    } finally {
      this.loaded.set(true);
    }
  }
}
