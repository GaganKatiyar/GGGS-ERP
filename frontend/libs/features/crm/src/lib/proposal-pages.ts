import { ChangeDetectionStrategy, Component, ViewEncapsulation, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { OrganisationStore } from '@gggs/core/tenant';
import { PermissionStore } from '@gggs/core/permissions';
import { Skeleton } from '@gggs/shared/ui';
import { CrmApi } from './crm-api';
import type { HandoverDetail, HandoverItem, HandoverRow, ProposalDetail, ProposalRow } from './crm-models';
import { CrmChip, HANDOVER_LABEL, HANDOVER_TONE, PROPOSAL_FLOW, PROPOSAL_LABEL, PROPOSAL_TONE, errorText, fullMoney, money, shortDate } from './crm-shared';

/** CRM › Proposals: every version sent or being written. */
@Component({
  selector: 'gggs-crm-proposals-page',
  imports: [Skeleton, CrmChip],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css'],
  template: `
    <div class="crm">
      <div class="crm-head"><div><h1>Proposals</h1><p>Scope and price from the estimate. A discount above the limit goes to Approvals before the proposal can be sent.</p></div></div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (rows(); as list) {
        <div class="table-wrap">
          <table class="table crm-table">
            <thead><tr><th>Proposal</th><th>Status</th><th class="crm-r">Discount</th><th class="crm-r">Value</th><th>Valid until</th></tr></thead>
            <tbody>
              @for (row of list; track row.id) {
                <tr class="crm-link" (click)="open(row.id)">
                  <td><b>{{ row.companyName }}: {{ row.title }}</b><span class="crm-sub">Version {{ row.version }}</span></td>
                  <td><gggs-crm-chip [label]="labels[row.status]" [tone]="tones[row.status]" /></td>
                  <td class="crm-r">{{ row.discountPercent }}%</td>
                  <td class="crm-r">{{ money(row.net, row.currency) }}</td>
                  <td>{{ date(row.validUntil) }}</td>
                </tr>
              } @empty {
                <tr><td colspan="5" class="crm-empty">No proposals yet. Start one from a deal.</td></tr>
              }
            </tbody>
          </table>
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="6" />
      }
    </div>
  `,
})
export class CrmProposalsPage {
  private readonly api = inject(CrmApi);
  private readonly router = inject(Router);
  protected readonly labels = PROPOSAL_LABEL;
  protected readonly tones = PROPOSAL_TONE;
  protected readonly rows = signal<readonly ProposalRow[] | null>(null);
  protected readonly error = signal<string | null>(null);

  constructor() {
    this.api.proposals().then((rows) => this.rows.set(rows), (error: unknown) => this.error.set(errorText(error, 'The proposals could not be loaded.')));
  }

  protected money(value: number, currency: string): string {
    return money(value, currency);
  }

  protected date(iso: string): string {
    return shortDate(iso);
  }

  protected open(id: string): void {
    void this.router.navigate(['/crm/proposals', id]);
  }
}

/** A proposal as the customer will read it, with its discount, approval and answer. */
@Component({
  selector: 'gggs-crm-proposal-page',
  imports: [FormsModule, RouterLink, Skeleton, CrmChip],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-flow.css', './styles/crm-doc.css', './styles/crm-edit.css'],
  template: `
    <div class="crm">
      @if (error()) {
        <p class="alert alert--danger crm-noprint" role="alert">{{ error() }}</p>
      }
      @if (proposal(); as p) {
        <div class="crm-head crm-noprint">
          <div>
            <a class="crm-sub" routerLink="/crm/proposals">← Proposals</a>
            <h1>Proposal v{{ p.row.version }}: {{ p.row.title }}</h1>
            <p><a [routerLink]="['/crm/pipeline', p.row.dealId]">{{ p.row.dealName }}</a> · {{ p.row.companyName }} · <gggs-crm-chip [label]="labels[p.row.status]" [tone]="tones[p.row.status]" /></p>
          </div>
          <div class="crm-acts">
            <button type="button" class="btn" (click)="print()"><i class="pi pi-print" aria-hidden="true"></i> Print or save as PDF</button>
            @if (canManage) {
              @switch (p.row.status) {
                @case ('Draft') {
                  <button type="button" class="btn" [disabled]="busy()" (click)="save()">Save</button>
                  <button type="button" class="btn btn--primary" [disabled]="busy()" (click)="submit()">{{ needsApproval() ? 'Send discount for approval' : 'Approve' }}</button>
                }
                @case ('InReview') {
                  @if (p.row.workflowInstanceId) {
                    <a class="btn btn--primary" [routerLink]="['/approvals/requests', p.row.workflowInstanceId]">Open in Approvals</a>
                  }
                }
                @case ('Approved') {
                  <button type="button" class="btn btn--primary" [disabled]="busy()" (click)="act('sent')">Mark as sent</button>
                }
                @case ('Sent') {
                  <button type="button" class="btn" [disabled]="busy()" (click)="act('declined')">Customer declined</button>
                  <button type="button" class="btn btn--primary" [disabled]="busy()" (click)="act('accepted')">Customer accepted</button>
                }
              }
              @if (p.row.status !== 'Draft') {
                <button type="button" class="btn" [disabled]="busy()" (click)="revise()">New version</button>
              }
            }
          </div>
        </div>
        <div class="crm-path crm-noprint">
          @for (s of flow; track s; let i = $index) {
            <button type="button" disabled [class.crm-done]="i < flowIndex()" [class.crm-cur]="i === flowIndex()">{{ labels[s] }}</button>
          }
        </div>
        @if (p.row.status === 'Accepted') {
          <div class="crm-note crm-note--ok crm-noprint">Accepted. Mark the deal won when the paperwork is in. <a [routerLink]="['/crm/pipeline', p.row.dealId]">Open the deal</a></div>
        }
        <div class="crm-g2">
          <article class="crm-paper">
            <span class="crm-sub">Proposal · version {{ p.row.version }} · valid until {{ date(validUntil()) }}</span>
            <h2>{{ title() }}</h2>
            <span>Prepared for {{ p.row.companyName }}{{ p.companyCity ? ', ' + p.companyCity : '' }} by {{ company() }}</span>
            <div class="crm-rule"></div>
            <h3>Scope</h3>
            <p>{{ scope() || 'Scope as agreed with you.' }}</p>
            <h3>Commercials</h3>
            <div class="table-wrap">
              <table class="table crm-table">
                <thead><tr><th>Item</th><th class="crm-r">Hours</th></tr></thead>
                <tbody>
                  @for (line of p.lines; track $index) {
                    <tr><td>{{ line.role }}</td><td class="crm-r">{{ line.hours }}</td></tr>
                  } @empty {
                    <tr><td>Delivery of the scope above</td><td class="crm-r">—</td></tr>
                  }
                  <tr><td>Price</td><td class="crm-r">{{ full(p.row.gross) }}</td></tr>
                  <tr><td>Discount ({{ discount() }}%)</td><td class="crm-r">− {{ full(p.row.gross * discount() / 100) }}</td></tr>
                  <tr><td><b>Total, excluding GST</b></td><td class="crm-r"><b>{{ full(p.row.gross * (1 - discount() / 100)) }}</b></td></tr>
                </tbody>
              </table>
            </div>
            @if (terms()) {
              <h3>Terms</h3>
              <p>{{ terms() }}</p>
            }
          </article>
          <div class="crm-stack crm-noprint">
            <section class="crm-card">
              <h3>Discount</h3>
              <label class="field"><span class="field__label">Discount %</span><input type="number" min="0" max="90" [disabled]="!editable()" [ngModel]="discount()" (ngModelChange)="discount.set(+$event || 0)" /></label>
              @if (needsApproval()) {
                <div class="crm-note crm-note--warn" style="margin-top: 0.6rem">Above {{ p.discountLimitPercent }}% the discount needs approval. It goes to the Approvals inbox, like a leave request.</div>
              } @else {
                <p class="crm-sub" style="margin-top: 0.6rem">Up to {{ p.discountLimitPercent }}% you approve it yourself.</p>
              }
            </section>
            @if (editable()) {
              <section class="crm-card">
                <h3>Content</h3>
                <div class="form-grid">
                  <label class="field form-grid__full"><span class="field__label">Title</span><input type="text" maxlength="200" [ngModel]="title()" (ngModelChange)="title.set($event)" /></label>
                  <label class="field form-grid__full">
                    <span class="field__label">Price from</span>
                    <select [ngModel]="estimateId()" (ngModelChange)="estimateId.set($event)">
                      <option value="">Typed in</option>
                      @for (item of p.estimates; track item.id) {
                        <option [value]="item.id">Estimate v{{ item.version }} · {{ full(item.price) }}</option>
                      }
                    </select>
                  </label>
                  @if (!estimateId()) {
                    <label class="field"><span class="field__label">Price</span><input type="number" min="0" [ngModel]="gross()" (ngModelChange)="gross.set(+$event || 0)" /></label>
                  }
                  <label class="field"><span class="field__label">Valid until</span><input type="date" [ngModel]="validUntil()" (ngModelChange)="validUntil.set($event)" /></label>
                  <label class="field form-grid__full"><span class="field__label">Scope</span><textarea rows="6" maxlength="8000" [ngModel]="scope()" (ngModelChange)="scope.set($event)"></textarea></label>
                  <label class="field form-grid__full"><span class="field__label">Terms</span><textarea rows="3" maxlength="4000" [ngModel]="terms()" (ngModelChange)="terms.set($event)"></textarea></label>
                </div>
              </section>
            }
          </div>
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="12" />
      }
    </div>
  `,
})
export class CrmProposalPage {
  private readonly api = inject(CrmApi);
  private readonly router = inject(Router);
  readonly id = input.required<string>();
  protected readonly company = inject(OrganisationStore).name;
  protected readonly canManage = inject(PermissionStore).has('crm.proposal.manage');
  protected readonly labels = PROPOSAL_LABEL;
  protected readonly tones = PROPOSAL_TONE;
  protected readonly flow = PROPOSAL_FLOW;
  protected readonly proposal = signal<ProposalDetail | null>(null);
  protected readonly title = signal('');
  protected readonly estimateId = signal('');
  protected readonly gross = signal(0);
  protected readonly discount = signal(0);
  protected readonly validUntil = signal('');
  protected readonly scope = signal('');
  protected readonly terms = signal('');
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly editable = computed(() => this.proposal()?.row.status === 'Draft' && this.canManage);
  protected readonly needsApproval = computed(() => this.discount() > (this.proposal()?.discountLimitPercent ?? 10));
  protected readonly flowIndex = computed(() => this.flow.indexOf(this.proposal()?.row.status ?? 'Draft'));

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => this.api.proposal(id).then((p) => this.show(p), (error: unknown) => this.error.set(errorText(error, 'The proposal could not be loaded.'))));
    });
  }

  private show(p: ProposalDetail): void {
    this.proposal.set(p);
    this.title.set(p.row.title);
    this.estimateId.set(p.estimateId ?? '');
    this.gross.set(p.row.gross);
    this.discount.set(p.row.discountPercent);
    this.validUntil.set(p.row.validUntil);
    this.scope.set(p.scope ?? '');
    this.terms.set(p.terms ?? '');
    this.error.set(null);
  }

  protected full(value: number): string {
    return fullMoney(value, this.proposal()?.row.currency ?? 'INR');
  }

  protected date(iso: string): string {
    return shortDate(iso);
  }

  protected print(): void {
    window.print();
  }

  private async run(call: () => Promise<ProposalDetail>): Promise<ProposalDetail | null> {
    this.busy.set(true);
    this.error.set(null);
    try {
      const saved = await call();
      this.show(saved);
      return saved;
    } catch (error) {
      this.error.set(errorText(error, 'That did not work.'));
      return null;
    } finally {
      this.busy.set(false);
    }
  }

  protected save(): Promise<ProposalDetail | null> {
    const p = this.proposal();
    if (!p) {
      return Promise.resolve(null);
    }

    return this.run(() => this.api.saveProposal(p.row.id, {
      dealId: p.row.dealId, title: this.title(), estimateId: this.estimateId() || null, grossAmount: this.gross(), currency: p.row.currency,
      discountPercent: this.discount(), validUntil: this.validUntil(), scope: this.scope() || null, terms: this.terms() || null,
    }));
  }

  protected async submit(): Promise<void> {
    if (await this.save()) {
      await this.run(() => this.api.proposalAction(this.id(), 'submit'));
    }
  }

  protected act(action: 'sent' | 'accepted' | 'declined'): void {
    void this.run(() => this.api.proposalAction(this.id(), action));
  }

  protected async revise(): Promise<void> {
    const created = await this.run(() => this.api.proposalAction(this.id(), 'revise'));
    if (created) {
      void this.router.navigate(['/crm/proposals', created.row.id]);
    }
  }
}

/** CRM › Handovers: won deals being handed to delivery. */
@Component({
  selector: 'gggs-crm-handovers-page',
  imports: [Skeleton, CrmChip],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css'],
  template: `
    <div class="crm">
      <div class="crm-head"><div><h1>Handovers</h1><p>Winning a deal starts one. Approving the deal's Sales booking creates the customer and the project; delivery accepts once the checklist is done.</p></div></div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (rows(); as list) {
        <div class="table-wrap">
          <table class="table crm-table">
            <thead><tr><th>Deal</th><th>Status</th><th>Checklist</th><th>Booking</th><th>Kick-off</th><th class="crm-r">Value</th></tr></thead>
            <tbody>
              @for (row of list; track row.id) {
                <tr class="crm-link" (click)="open(row.id)">
                  <td><b>{{ row.dealName }}</b><span class="crm-sub">{{ row.companyName }}</span></td>
                  <td><gggs-crm-chip [label]="labels[row.status]" [tone]="tones[row.status]" /></td>
                  <td>{{ row.done }} of {{ row.total }}</td>
                  <td>{{ row.bookingReference ?? 'Not recorded' }}{{ row.projectId ? ' · approved' : '' }}</td>
                  <td>{{ date(row.kickoffOn) }}</td>
                  <td class="crm-r">{{ money(row.amount, row.currency) }}</td>
                </tr>
              } @empty {
                <tr><td colspan="6" class="crm-empty">No handovers. They start when a deal is won.</td></tr>
              }
            </tbody>
          </table>
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="6" />
      }
    </div>
  `,
})
export class CrmHandoversPage {
  private readonly api = inject(CrmApi);
  private readonly router = inject(Router);
  protected readonly labels = HANDOVER_LABEL;
  protected readonly tones = HANDOVER_TONE;
  protected readonly rows = signal<readonly HandoverRow[] | null>(null);
  protected readonly error = signal<string | null>(null);

  constructor() {
    this.api.handovers().then((rows) => this.rows.set(rows), (error: unknown) => this.error.set(errorText(error, 'The handovers could not be loaded.')));
  }

  protected money(value: number, currency: string): string {
    return money(value, currency);
  }

  protected date(iso: string | null): string {
    return shortDate(iso);
  }

  protected open(id: string): void {
    void this.router.navigate(['/crm/handovers', id]);
  }
}

/** A handover: the checklist, the booking and project it waits on, and delivery's acceptance. */
@Component({
  selector: 'gggs-crm-handover-page',
  imports: [FormsModule, RouterLink, Skeleton, CrmChip],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-doc.css', './styles/crm-edit.css'],
  template: `
    <div class="crm">
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (handover(); as h) {
        <div class="crm-head">
          <div>
            <a class="crm-sub" routerLink="/crm/handovers">← Handovers</a>
            <h1>Handover: {{ h.row.dealName }}</h1>
            <p>{{ h.row.companyName }} · {{ money(h.row.amount, h.row.currency) }} · <gggs-crm-chip [label]="labels[h.row.status]" [tone]="tones[h.row.status]" /></p>
          </div>
          <div class="crm-acts">
            <a class="btn" [routerLink]="['/crm/pipeline', h.row.dealId]">Open deal</a>
            @if (h.row.projectId) {
              <a class="btn" [routerLink]="['/projects', h.row.projectId]">Open the project</a>
            } @else if (h.row.bookingId) {
              <a class="btn" [routerLink]="['/sales/bookings', h.row.bookingId]">Open booking {{ h.row.bookingReference }}</a>
            } @else if (canBook) {
              <a class="btn btn--primary" routerLink="/sales/bookings/new" [queryParams]="{ deal: h.row.dealId }">Record the booking</a>
            }
            @if (canManage && h.row.status !== 'Accepted') {
              <button type="button" class="btn" [disabled]="busy()" (click)="save()">Save</button>
              <button type="button" class="btn btn--primary" [disabled]="busy() || !ready()" (click)="accept()">Delivery accepts</button>
            }
          </div>
        </div>
        @if (h.row.status === 'Accepted') {
          <div class="crm-note crm-note--ok">Accepted by {{ h.acceptedByName ?? 'delivery' }} on {{ date(h.acceptedAt) }}.</div>
        } @else if (!h.row.projectId) {
          <div class="crm-note">The booking line ticks itself when the booking is approved in Sales; that also creates the project.</div>
        }
        <div class="crm-g2">
          <section class="crm-card">
            <h3>Checklist <gggs-crm-chip [label]="doneCount() + ' of ' + items().length" [tone]="ready() ? 'ok' : ''" /></h3>
            @for (item of items(); track $index; let i = $index) {
              <label class="crm-check">
                <input type="checkbox" [checked]="item.done" [disabled]="!canManage || h.row.status === 'Accepted' || item.text.startsWith('Booking approved')" (change)="tick(i, $any($event.target).checked)" />
                <span><b>{{ item.text }}</b>
                  @if (canManage && h.row.status !== 'Accepted') {
                    <input type="text" maxlength="300" placeholder="Note" style="width: 100%; margin-top: 0.3rem" [ngModel]="item.note ?? ''" (ngModelChange)="note(i, $event)" [attr.aria-label]="'Note for ' + item.text" />
                  } @else if (item.note) {
                    <small>{{ item.note }}</small>
                  }
                </span>
              </label>
            }
          </section>
          <section class="crm-card">
            <h3>For delivery</h3>
            <div class="form-grid">
              <label class="field"><span class="field__label">Kick-off date</span><input type="date" [disabled]="!canManage || h.row.status === 'Accepted'" [ngModel]="kickoff()" (ngModelChange)="kickoff.set($event)" /></label>
              <label class="field form-grid__full"><span class="field__label">Notes to delivery</span><textarea rows="8" maxlength="4000" [disabled]="!canManage || h.row.status === 'Accepted'" [ngModel]="notes()" (ngModelChange)="notes.set($event)"></textarea></label>
            </div>
          </section>
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="8" />
      }
    </div>
  `,
})
export class CrmHandoverPage {
  private readonly api = inject(CrmApi);
  private readonly permissions = inject(PermissionStore);
  readonly id = input.required<string>();
  protected readonly canManage = this.permissions.hasAny(['crm.proposal.manage', 'crm.deal.manage']);
  protected readonly canBook = this.permissions.has('sales.booking.create');
  protected readonly labels = HANDOVER_LABEL;
  protected readonly tones = HANDOVER_TONE;
  protected readonly handover = signal<HandoverDetail | null>(null);
  protected readonly items = signal<readonly HandoverItem[]>([]);
  protected readonly kickoff = signal('');
  protected readonly notes = signal('');
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly doneCount = computed(() => this.items().filter((item) => item.done).length);
  protected readonly ready = computed(() => this.items().every((item) => item.done) && !!this.handover()?.row.projectId);

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => this.api.handover(id).then((h) => this.show(h), (error: unknown) => this.error.set(errorText(error, 'The handover could not be loaded.'))));
    });
  }

  private show(h: HandoverDetail): void {
    this.handover.set(h);
    this.items.set(h.items);
    this.kickoff.set(h.row.kickoffOn ?? '');
    this.notes.set(h.notesToDelivery ?? '');
    this.error.set(null);
  }

  protected money(value: number, currency: string): string {
    return money(value, currency);
  }

  protected date(iso: string | null): string {
    return shortDate(iso);
  }

  protected tick(index: number, done: boolean): void {
    this.items.update((items) => items.map((item, i) => (i === index ? { ...item, done } : item)));
  }

  protected note(index: number, note: string): void {
    this.items.update((items) => items.map((item, i) => (i === index ? { ...item, note: note || null } : item)));
  }

  private async run(call: () => Promise<HandoverDetail>): Promise<boolean> {
    this.busy.set(true);
    this.error.set(null);
    try {
      this.show(await call());
      return true;
    } catch (error) {
      this.error.set(errorText(error, 'That did not work.'));
      return false;
    } finally {
      this.busy.set(false);
    }
  }

  protected save(): Promise<boolean> {
    return this.run(() => this.api.saveHandover(this.id(), { items: this.items(), kickoffOn: this.kickoff() || null, notesToDelivery: this.notes() || null }));
  }

  protected async accept(): Promise<void> {
    if (await this.save()) {
      await this.run(() => this.api.acceptHandover(this.id()));
    }
  }
}
