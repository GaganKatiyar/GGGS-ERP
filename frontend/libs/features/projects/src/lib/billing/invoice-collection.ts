import { ChangeDetectionStrategy, Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { EmployeeSelect } from '@gggs/shared/employee-reference';
import type { DisputeOutcome, InvoiceCollectionView } from '@gggs/shared/models';
import { BillingApi } from '@gggs/shared/money';
import { SidePanel, localIsoDate } from '@gggs/shared/ui';
import { day, message, money } from './billing-shared';

type Panel = 'pay' | 'writeoff' | 'dispute' | 'resolve' | null;

interface HistoryRow {
  readonly key: string;
  readonly date: string;
  readonly kind: string;
  readonly tone: string;
  readonly text: string;
  readonly sub: string;
  readonly amount: string;
}

const WRITE_OFF_REASONS = ["Bank charges deducted by the customer's bank", 'Small balance not worth collecting', 'Short payment agreed with the customer', 'Not collectible (bad debt)'];
const DISPUTE_REASONS = ['Hours or quantity', 'Rate or amount', 'Work not accepted / quality', 'PO or reference missing', 'Billed to the wrong entity', 'Other'];
const OUTCOMES: readonly { key: DisputeOutcome; label: string; hint: string }[] = [
  { key: 'Accepted', label: 'Customer accepted the invoice as it is', hint: 'Collection resumes; the due date does not change.' },
  { key: 'CreditNote', label: 'Credit note for part of it', hint: 'A credit note is issued for this amount (tax included); the rest stays due.' },
  { key: 'WriteOff', label: 'Write off part of it', hint: 'This amount is written off; the project manager and account manager are told.' },
  { key: 'Reissue', label: 'Cancel and re-issue a corrected invoice', hint: 'The invoice is cancelled and the approved billing goes back to the billing queue for a corrected invoice. Not possible once payments are recorded.' },
];

/**
 * Collecting a sent invoice: what is received (part or all, with TDS and bank charges), written off, disputed and still
 * outstanding, the actions for each, and the history.
 */
@Component({
  selector: 'gggs-invoice-collection',
  imports: [ReactiveFormsModule, SidePanel, EmployeeSelect],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./billing-3d.css', './billing-list.css', './billing-form.css'],
  styles: `
    .c-tiles { display: grid; grid-template-columns: repeat(auto-fit, minmax(8.5rem, 1fr)); gap: 0; border: 1px solid var(--gggs-color-border); border-radius: 0.7rem; overflow: hidden; }
    .c-tiles div { padding: 0.55rem 0.75rem; border-inline-end: 1px solid var(--gggs-color-border); }
    .c-tiles div:last-child { border-inline-end: 0; }
    .c-tiles span { display: block; font-size: 0.7rem; color: var(--gggs-color-text-muted); }
    .c-tiles b { font-size: 0.95rem; font-variant-numeric: tabular-nums; }
    .c-acts { display: flex; flex-wrap: wrap; gap: 0.4rem; }
    .c-dispute { padding: 0.6rem 0.75rem; border-radius: 0.6rem; background: #f3eefe; border: 1px solid #ddd0fb; color: #3b1a85; font-size: 0.8125rem; line-height: 1.5; }
    .c-calc { font-size: 0.8125rem; background: var(--gggs-color-surface-sunken); border-radius: 0.5rem; padding: 0.5rem 0.65rem; line-height: 1.55; }
  `,
  template: `
    @if (view(); as v) {
      <section class="s-sec stack-sm" aria-label="Collection">
        <div class="s-sec__h"><h2>Collection</h2></div>
        <div class="c-tiles">
          <div><span>Invoice total</span><b>{{ money(v.total, v.currency, 2) }}</b></div>
          <div><span>Received</span><b style="color: var(--s-ok)">{{ money(v.received, v.currency, 2) }}</b></div>
          <div><span>Written off · credited</span><b>{{ money(v.writtenOff + v.credited, v.currency, 2) }}</b></div>
          <div><span>{{ v.outstanding < 0 ? 'Excess received' : 'Outstanding' }}</span><b [style.color]="v.outstanding > 0 ? 'var(--s-warn)' : 'var(--s-ok)'">{{ money(abs(v.outstanding), v.currency, 2) }}</b></div>
        </div>
        @if (openDispute(); as d) {
          <div class="c-dispute" role="status">
            <b>Disputed since {{ day(d.raisedOn) }}: {{ d.reason }}</b> · {{ money(d.amount, v.currency, 2) }} in question{{ d.ownerName ? ' · owner ' + d.ownerName : '' }}<br />
            @if (d.note) {
              {{ d.note }}<br />
            }
            Reminders are paused and past-due days do not count until it is resolved.
          </div>
        }
        @if (v.canManage && (v.status === 'Sent' || v.status === 'Paid')) {
          <div class="c-acts">
            @if (v.status === 'Sent') {
              <button type="button" class="btn btn--primary btn--sm" (click)="open('pay')">Record payment</button>
              @if (!v.disputed) {
                <button type="button" class="btn btn--sm" (click)="open('writeoff')">Write off balance</button>
                <button type="button" class="btn btn--sm" (click)="open('dispute')">Raise dispute</button>
              } @else {
                <button type="button" class="btn btn--sm" (click)="open('resolve')">Resolve dispute</button>
              }
            }
          </div>
        }
        @if (history().length) {
          <div class="s-gt">
            <table class="s-table">
              <thead><tr><th scope="col" style="width: 6.5rem">Date</th><th scope="col" style="width: 7.5rem">What</th><th scope="col">Details</th><th scope="col" class="r" style="width: 8rem">Amount</th></tr></thead>
              <tbody>
                @for (row of history(); track row.key) {
                  <tr>
                    <td>{{ row.date }}</td>
                    <td><span [class]="'b-st b-st--' + row.tone">{{ row.kind }}</span></td>
                    <td><span class="s-two">{{ row.text }}</span><span class="s-two">{{ row.sub }}</span></td>
                    <td class="r num">{{ row.amount }}</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
        @if (error(); as e) {
          <p class="s-note s-note--crit" role="alert">{{ e }}</p>
        }
      </section>

      <gggs-side-panel [visible]="panel() === 'pay'" (visibleChange)="close($event)" title="Record payment" [subtitle]="v.number + ' · outstanding ' + money(v.outstanding, v.currency, 2)" saveLabel="Save payment" [busy]="busy()" [error]="panelError()" [saveDisabled]="payApplied() <= 0" (save)="savePayment()">
        <div class="s-grid">
          <label class="s-f"><span>Received on</span><input type="date" [max]="today" [value]="payDate()" (change)="payDate.set($any($event.target).value)" /></label>
          <label class="s-f"><span>Mode</span>
            <select [value]="payMode()" (change)="payMode.set($any($event.target).value)">
              <option value="Wire transfer">Wire transfer</option><option value="NEFT / RTGS">NEFT / RTGS</option><option value="Cheque">Cheque</option><option value="UPI">UPI</option>
            </select>
          </label>
          <label class="s-f"><span>Amount received ({{ v.currency }})</span><input type="number" min="0" step="0.01" [value]="payAmount()" (input)="payAmount.set(+$any($event.target).value)" /></label>
          <label class="s-f"><span>TDS deducted ({{ v.currency }})</span><input type="number" min="0" step="0.01" [value]="payTds()" (input)="payTds.set(+$any($event.target).value)" /></label>
          <label class="s-f"><span>Bank charges ({{ v.currency }})</span><input type="number" min="0" step="0.01" [value]="payCharges()" (input)="payCharges.set(+$any($event.target).value)" /></label>
          @if (v.currency !== 'INR') {
            <label class="s-f"><span>INR credited to the bank</span><input type="number" min="0" step="0.01" [value]="payInr() ?? ''" (input)="payInr.set($any($event.target).value === '' ? null : +$any($event.target).value)" /></label>
          }
        </div>
        <label class="s-f"><span>Reference / UTR</span><input type="text" maxlength="100" [value]="payReference()" (input)="payReference.set($any($event.target).value)" /></label>
        <p class="c-calc">
          Settles <b>{{ money(payApplied(), v.currency, 2) }}</b> of the invoice (received + TDS + bank charges).
          @if (payRate(); as rate) {
            <br />Rate on receipt ₹{{ rate.toFixed(2) }} per {{ v.currency }}.
          }
          @if (payApplied() > v.outstanding && v.outstanding >= 0) {
            <br /><b>{{ money(payApplied() - v.outstanding, v.currency, 2) }}</b> more than is outstanding: kept on the customer's account as excess received.
          }
        </p>
      </gggs-side-panel>

      <gggs-side-panel [visible]="panel() === 'writeoff'" (visibleChange)="close($event)" title="Write off balance" [subtitle]="v.number + ' · outstanding ' + money(v.outstanding, v.currency, 2)" saveLabel="Write off" [busy]="busy()" [error]="panelError()" [saveDisabled]="woAmount() <= 0 || woAmount() > v.outstanding" (save)="saveWriteOff()">
        <label class="s-f"><span>Amount ({{ v.currency }})</span><input type="number" min="0" step="0.01" [value]="woAmount()" (input)="woAmount.set(+$any($event.target).value)" /></label>
        <label class="s-f"><span>Reason</span>
          <select [value]="woReason()" (change)="woReason.set($any($event.target).value)">
            @for (reason of writeOffReasons; track reason) {
              <option [value]="reason" [selected]="reason === woReason()">{{ reason }}</option>
            }
          </select>
        </label>
        <label class="s-f"><span>Note</span><textarea rows="3" maxlength="1000" [value]="woNote()" (input)="woNote.set($any($event.target).value)" placeholder="Why, and who agreed"></textarea></label>
        <p class="s-note">It is written off at once. The project manager and account manager are told.</p>
      </gggs-side-panel>

      <gggs-side-panel [visible]="panel() === 'dispute'" (visibleChange)="close($event)" title="Raise dispute" [subtitle]="v.number" saveLabel="Raise dispute" [busy]="busy()" [error]="panelError()" [saveDisabled]="dpAmount() <= 0 || !dpNote().trim()" (save)="saveDispute()">
        <label class="s-f"><span>What the customer questions</span>
          <select [value]="dpReason()" (change)="dpReason.set($any($event.target).value)">
            @for (reason of disputeReasons; track reason) {
              <option [value]="reason" [selected]="reason === dpReason()">{{ reason }}</option>
            }
          </select>
        </label>
        <label class="s-f"><span>Amount in question ({{ v.currency }})</span><input type="number" min="0" step="0.01" [value]="dpAmount()" (input)="dpAmount.set(+$any($event.target).value)" /></label>
        <div class="s-f"><span>Owner</span><gggs-employee-select [formControl]="owner" ariaLabel="Dispute owner" /><span class="s-hint">The project manager, unless you choose someone else.</span></div>
        <label class="s-f"><span>What the customer said</span><textarea rows="3" maxlength="1000" [value]="dpNote()" (input)="dpNote.set($any($event.target).value)"></textarea></label>
        <p class="s-note">Reminders stop and past-due days pause while the dispute is open. The owner, project manager and account manager are told.</p>
      </gggs-side-panel>

      <gggs-side-panel [visible]="panel() === 'resolve'" (visibleChange)="close($event)" title="Resolve dispute" [subtitle]="openDispute() ? openDispute()!.reason + ' · ' + money(openDispute()!.amount, v.currency, 2) : ''" saveLabel="Resolve" [busy]="busy()" [error]="panelError()" [saveDisabled]="!rsNote().trim() || (needsAmount() && (rsAmount() <= 0 || rsAmount() > v.outstanding))" (save)="saveResolve()">
        <label class="s-f"><span>Outcome</span>
          <select [value]="rsOutcome()" (change)="rsOutcome.set($any($event.target).value)">
            @for (option of outcomes; track option.key) {
              <option [value]="option.key" [disabled]="option.key === 'Reissue' && v.received > 0" [selected]="option.key === rsOutcome()">{{ option.label }}</option>
            }
          </select>
        </label>
        @if (needsAmount()) {
          <label class="s-f"><span>Amount ({{ v.currency }})</span><input type="number" min="0" step="0.01" [value]="rsAmount()" (input)="rsAmount.set(+$any($event.target).value)" /></label>
        }
        <label class="s-f"><span>How it was resolved</span><textarea rows="3" maxlength="1000" [value]="rsNote()" (input)="rsNote.set($any($event.target).value)"></textarea></label>
        <p class="s-note">{{ outcomeHint() }}</p>
      </gggs-side-panel>
    }
  `,
})
export class InvoiceCollection {
  private readonly api = inject(BillingApi);

  readonly invoiceId = input.required<string>();
  /** Something changed the invoice: the page reloads it. */
  readonly changed = output<void>();

  protected readonly money = money;
  protected readonly day = day;
  protected readonly writeOffReasons = WRITE_OFF_REASONS;
  protected readonly disputeReasons = DISPUTE_REASONS;
  protected readonly outcomes = OUTCOMES;
  protected readonly today = localIsoDate();

  protected readonly view = signal<InvoiceCollectionView | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly panel = signal<Panel>(null);
  protected readonly busy = signal(false);
  protected readonly panelError = signal<string | null>(null);

  protected readonly payDate = signal(localIsoDate());
  protected readonly payMode = signal('Wire transfer');
  protected readonly payAmount = signal(0);
  protected readonly payTds = signal(0);
  protected readonly payCharges = signal(0);
  protected readonly payInr = signal<number | null>(null);
  protected readonly payReference = signal('');
  protected readonly woAmount = signal(0);
  protected readonly woReason = signal(WRITE_OFF_REASONS[0]);
  protected readonly woNote = signal('');
  protected readonly dpReason = signal(DISPUTE_REASONS[0]);
  protected readonly dpAmount = signal(0);
  protected readonly dpNote = signal('');
  protected readonly owner = new FormControl<string | null>(null);
  protected readonly rsOutcome = signal<DisputeOutcome>('CreditNote');
  protected readonly rsAmount = signal(0);
  protected readonly rsNote = signal('');

  protected readonly payApplied = computed(() => (Number(this.payAmount()) || 0) + (Number(this.payTds()) || 0) + (Number(this.payCharges()) || 0));
  protected readonly payRate = computed(() => {
    const inr = this.payInr();
    return inr && this.payAmount() > 0 ? inr / this.payAmount() : null;
  });
  protected readonly openDispute = computed(() => this.view()?.disputes.find((dispute) => !dispute.resolvedOn) ?? null);
  protected readonly needsAmount = computed(() => this.rsOutcome() === 'CreditNote' || this.rsOutcome() === 'WriteOff');
  protected readonly outcomeHint = computed(() => OUTCOMES.find((option) => option.key === this.rsOutcome())?.hint ?? '');
  protected readonly history = computed<readonly HistoryRow[]>(() => {
    const view = this.view();
    if (!view) {
      return [];
    }
    const rows: (HistoryRow & { sort: string })[] = [];
    for (const payment of view.payments) {
      rows.push({
        key: `p${payment.id}`,
        sort: payment.receivedOn,
        date: day(payment.receivedOn),
        kind: 'Payment',
        tone: 'ok',
        text: `${money(payment.amount, view.currency, 2)} by ${payment.mode}${payment.reference ? ' · ' + payment.reference : ''}`,
        sub: `TDS ${money(payment.tds, view.currency, 2)} · bank charges ${money(payment.bankCharges, view.currency, 2)}${payment.inrCredited ? ' · ' + money(payment.inrCredited, 'INR', 2) + ' credited' : ''}${payment.recordedBy ? ' · by ' + payment.recordedBy : ''}`,
        amount: money(payment.applied, view.currency, 2),
      });
    }
    for (const writeOff of view.writeOffs) {
      rows.push({ key: `w${writeOff.id}`, sort: writeOff.on, date: day(writeOff.on), kind: 'Write-off', tone: 'crit', text: writeOff.reason, sub: `${writeOff.note ?? ''}${writeOff.by ? ' · by ' + writeOff.by : ''}`, amount: money(writeOff.amount, view.currency, 2) });
    }
    for (const dispute of view.disputes) {
      rows.push({ key: `d${dispute.id}`, sort: dispute.raisedOn, date: day(dispute.raisedOn), kind: 'Disputed', tone: 'wait', text: `${dispute.reason}${dispute.ownerName ? ' · owner ' + dispute.ownerName : ''}`, sub: dispute.note ?? '', amount: money(dispute.amount, view.currency, 2) });
      if (dispute.resolvedOn) {
        const label = { Accepted: 'Accepted as invoiced', CreditNote: 'Credit note', WriteOff: 'Written off', Reissue: 'Cancelled for re-issue' }[dispute.outcome ?? 'Accepted'];
        rows.push({ key: `r${dispute.id}`, sort: dispute.resolvedOn, date: day(dispute.resolvedOn), kind: 'Resolved', tone: 'paid', text: label, sub: dispute.resolutionNote ?? '', amount: dispute.resolvedAmount ? money(dispute.resolvedAmount, view.currency, 2) : '' });
      }
    }
    return rows.sort((first, second) => first.sort.localeCompare(second.sort));
  });

  constructor() {
    effect(() => {
      const id = this.invoiceId();
      untracked(() => void this.load(id));
    });
  }

  protected abs(value: number): number {
    return Math.abs(value);
  }

  protected open(panel: Exclude<Panel, null>): void {
    const view = this.view();
    if (!view) {
      return;
    }
    const outstanding = Math.max(0, view.outstanding);
    this.panelError.set(null);
    if (panel === 'pay') {
      this.payDate.set(localIsoDate());
      this.payMode.set('Wire transfer');
      this.payAmount.set(outstanding);
      this.payTds.set(0);
      this.payCharges.set(0);
      this.payInr.set(null);
      this.payReference.set('');
    } else if (panel === 'writeoff') {
      this.woAmount.set(outstanding);
      this.woReason.set(WRITE_OFF_REASONS[0]);
      this.woNote.set('');
    } else if (panel === 'dispute') {
      this.dpReason.set(DISPUTE_REASONS[0]);
      this.dpAmount.set(outstanding);
      this.dpNote.set('');
      this.owner.setValue(view.defaultOwnerEmployeeId ?? null);
    } else {
      this.rsOutcome.set('CreditNote');
      this.rsAmount.set(this.openDispute()?.amount ?? 0);
      this.rsNote.set('');
    }
    this.panel.set(panel);
  }

  protected close(visible: boolean): void {
    if (!visible) {
      this.panel.set(null);
    }
  }

  protected savePayment(): Promise<void> {
    return this.run((id) =>
      this.api.recordPayment(id, {
        receivedOn: this.payDate(),
        mode: this.payMode(),
        amount: Number(this.payAmount()) || 0,
        tds: Number(this.payTds()) || 0,
        bankCharges: Number(this.payCharges()) || 0,
        inrCredited: this.payInr(),
        reference: this.payReference().trim() || null,
      }),
    );
  }

  protected saveWriteOff(): Promise<void> {
    return this.run((id) => this.api.writeOff(id, { amount: Number(this.woAmount()) || 0, reason: this.woReason(), note: this.woNote().trim() || null }));
  }

  protected saveDispute(): Promise<void> {
    return this.run((id) => this.api.raiseDispute(id, { reason: this.dpReason(), amount: Number(this.dpAmount()) || 0, ownerEmployeeId: this.owner.value || null, note: this.dpNote().trim() || null }));
  }

  protected saveResolve(): Promise<void> {
    return this.run((id) => this.api.resolveDispute(id, { outcome: this.rsOutcome(), amount: this.needsAmount() ? Number(this.rsAmount()) || 0 : null, note: this.rsNote().trim() }));
  }

  private async run(action: (id: string) => Promise<InvoiceCollectionView>): Promise<void> {
    this.busy.set(true);
    this.panelError.set(null);
    try {
      this.view.set(await action(this.invoiceId()));
      this.panel.set(null);
      this.changed.emit();
    } catch (error) {
      this.panelError.set(message(error, 'That could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }

  private async load(id: string): Promise<void> {
    this.error.set(null);
    try {
      this.view.set(await this.api.collection(id));
    } catch (error) {
      this.error.set(message(error, 'Payments could not be loaded.'));
    }
  }
}
