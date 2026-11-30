import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, ViewEncapsulation, computed, inject, signal } from '@angular/core';
import { RewardsApi } from '@gggs/shared/experience';
import type { RedemptionItem, RedemptionStatus } from '@gggs/shared/models';
import { FormDialog, StatusBadge } from '@gggs/shared/ui';
import { RewardAvatar, errorText } from './rewards-shared';

type Filter = RedemptionStatus | 'All';

/** Redemptions to fulfil (with a note the person sees) or to cancel, which refunds the points. */
@Component({
  selector: 'gggs-rewards-redemptions-page',
  imports: [DatePipe, FormDialog, StatusBadge, RewardAvatar],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/sr-base.css', './styles/sr-parts.css', './styles/sr-admin.css', './styles/sr-wall.css'],
  template: `
    <div class="sr">
      <div class="sr-head">
        <div>
          <span class="sr-eyebrow"><i></i>Programme team</span>
          <h2>Redemptions</h2>
          <p>Fulfil what people asked for, or cancel and refund the points.</p>
        </div>
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      <div class="sr-seg" role="group" aria-label="Status" style="margin-bottom: 16px">
        @for (option of filters(); track option.key) {
          <button type="button" [class.sr-seg--on]="filter() === option.key" [attr.aria-pressed]="filter() === option.key" (click)="filter.set(option.key)">{{ option.key }}<span class="sr-n">{{ option.count }}</span></button>
        }
      </div>
      <section class="sr-card">
        @if (rows().length) {
          <div class="sr-table">
            <table>
              <thead><tr><th scope="col">Item</th><th scope="col">Person</th><th scope="col" class="sr-num">Points</th><th scope="col">Asked on</th><th scope="col">Status</th><th scope="col"><span class="sr-only">Actions</span></th></tr></thead>
              <tbody>
                @for (row of rows(); track row.id) {
                  <tr>
                    <td><b>{{ row.itemName }}</b>@if (row.note) {<div class="sr-role">{{ row.note }}</div>}</td>
                    <td><span class="sr-cellp"><gggs-sr-avatar [name]="row.employeeName ?? ''" [size]="30" /><b>{{ row.employeeName }}</b></span></td>
                    <td class="sr-num">{{ row.points }}</td>
                    <td>{{ row.requestedOn | date: 'd MMM y' }}</td>
                    <td><gggs-status-badge [status]="row.status" /></td>
                    <td style="text-align: right; white-space: nowrap">
                      @if (row.status === 'Requested') {
                        <button type="button" class="sr-link" (click)="start(row, 'cancel')">Cancel</button>
                        <button type="button" class="sr-btn sr-btn--red sr-btn--sm" (click)="start(row, 'fulfil')">Fulfil</button>
                      }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        } @else {
          <div class="sr-empty" style="border: 0">Nothing here.</div>
        }
      </section>
    </div>

    <gggs-form-dialog [visible]="!!acting()" (visibleChange)="!$event && acting.set(null)" [title]="acting()?.action === 'fulfil' ? 'Fulfil ' + acting()?.row?.itemName : 'Cancel and refund?'" [description]="acting()?.action === 'fulfil' ? 'For ' + acting()?.row?.employeeName + '. They see your note.' : acting()?.row?.points + ' points go back to ' + acting()?.row?.employeeName + '.'" [saveLabel]="acting()?.action === 'fulfil' ? 'Mark as fulfilled' : 'Cancel and refund'" [danger]="acting()?.action === 'cancel'" [busy]="busy()" [error]="formError()" (save)="finish()">
      <label class="field">
        <span class="field__label">{{ acting()?.action === 'fulfil' ? 'Note for the person' : 'Reason' }}</span>
        <input type="text" maxlength="500" [placeholder]="acting()?.action === 'fulfil' ? 'Voucher code, delivery details' : 'For example: out of stock in their size'" [value]="note()" (input)="note.set($any($event.target).value)" />
      </label>
    </gggs-form-dialog>
  `,
})
export class RewardsRedemptionsPage {
  private readonly api = inject(RewardsApi);

  private readonly all = signal<readonly RedemptionItem[]>([]);
  protected readonly filter = signal<Filter>('Requested');
  protected readonly acting = signal<{ readonly row: RedemptionItem; readonly action: 'fulfil' | 'cancel' } | null>(null);
  protected readonly note = signal('');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly formError = signal<string | null>(null);

  protected readonly filters = computed(() => (['Requested', 'Fulfilled', 'Cancelled', 'All'] as const).map((key) => ({ key, count: this.all().filter((row) => key === 'All' || row.status === key).length })));
  protected readonly rows = computed(() => this.all().filter((row) => this.filter() === 'All' || row.status === this.filter()));

  constructor() {
    this.refresh();
  }

  protected start(row: RedemptionItem, action: 'fulfil' | 'cancel'): void {
    this.note.set(action === 'fulfil' && /voucher/i.test(row.itemName) ? 'Code sent to your email' : '');
    this.formError.set(null);
    this.acting.set({ row, action });
  }

  protected async finish(): Promise<void> {
    const acting = this.acting();
    if (!acting) return;
    this.busy.set(true);
    this.formError.set(null);
    try {
      await this.api.redemptionAction(acting.row.id, acting.action, this.note().trim() || null);
      this.acting.set(null);
      this.refresh();
    } catch (error) {
      this.formError.set(errorText(error, 'The redemption could not be changed.'));
    } finally {
      this.busy.set(false);
    }
  }

  private refresh(): void {
    this.api.redemptions().then((rows) => this.all.set(rows), (error: unknown) => this.error.set(errorText(error, 'The redemptions could not be loaded.')));
  }
}
