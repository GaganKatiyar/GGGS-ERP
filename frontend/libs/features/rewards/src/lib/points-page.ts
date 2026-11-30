import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, ViewEncapsulation, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { RewardsApi } from '@gggs/shared/experience';
import type { PointEntryKind, PointLedgerItem, RedemptionItem, RewardWallet } from '@gggs/shared/models';
import { StatusBadge } from '@gggs/shared/ui';
import { RewardArt } from './art/reward-art';
import { errorText } from './rewards-shared';

const LEDGER_ICON: Record<PointEntryKind, { readonly tone: string; readonly svg: string }> = {
  Earned: { tone: 'sr-lic--earn', svg: '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="m12 3 2.7 5.6 6.1.9-4.4 4.3 1 6.1L12 17l-5.4 2.9 1-6.1-4.4-4.3 6.1-.9z"/></svg>' },
  Adjusted: { tone: 'sr-lic--earn', svg: '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 5v14M5 12h14"/></svg>' },
  Redeemed: { tone: 'sr-lic--spend', svg: '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M20 12v9H4v-9M2 7h20v5H2zM12 21V7"/></svg>' },
  Expired: { tone: 'sr-lic--other', svg: '<svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="12" r="8"/><path d="M12 8v4l3 2"/></svg>' },
  Refunded: { tone: 'sr-lic--other', svg: '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M3 12a9 9 0 1 0 3-6.7L3 8M3 3v5h5"/></svg>' },
};

/** One's points: balance, what lapses soon, the full history and one's redemptions. */
@Component({
  selector: 'gggs-points-page',
  imports: [DatePipe, RouterLink, RewardArt, StatusBadge],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/sr-base.css', './styles/sr-parts.css', './styles/sr-store.css', './styles/sr-wall.css'],
  template: `
    <div class="sr">
      <div class="sr-head">
        <div>
          <span class="sr-eyebrow"><i></i>Your wallet</span>
          <h2>My points</h2>
          <p>Points you earn lapse after a while. The soonest to lapse are always spent first.</p>
        </div>
        <div class="sr-acts"><a class="sr-btn sr-btn--gold" routerLink="/me/rewards/store">Open the store</a></div>
      </div>

      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }

      @if (wallet(); as w) {
        <section class="sr-wallet">
          <span class="sr-wallet__coin"></span>
          <div><b class="sr-wallet__bal">{{ w.balance }}</b><span>points · worth {{ w.balance * w.pointValue }} {{ w.currency }}</span></div>
          @if (w.expiringSoon && w.nextExpiry) {
            <div class="sr-wallet__exp"><b>{{ w.expiringSoon }} points</b> lapse on {{ w.nextExpiry | date: 'd MMM y' }}.</div>
          }
        </section>
        <div class="sr-kpis">
          <div class="sr-kpi"><span>Earned this year</span><b>{{ w.earnedThisYear }}</b></div>
          <div class="sr-kpi"><span>Spent this year</span><b>{{ w.redeemedThisYear }}</b></div>
          <div class="sr-kpi"><span>Lapsing in 30 days</span><b>{{ w.expiringSoon }}</b>@if (w.nextExpiry) {<small>from {{ w.nextExpiry | date: 'd MMM y' }}</small>}</div>
          <div class="sr-kpi"><span>Left to give this month</span><b>{{ w.peerAllowanceLeft }}</b><small>of {{ w.peerAllowance }}</small></div>
        </div>
      }

      <div class="sr-bar-row">
        <div class="sr-seg" role="tablist" aria-label="Show">
          <button type="button" role="tab" [class.sr-seg--on]="tab() === 'history'" [attr.aria-selected]="tab() === 'history'" (click)="tab.set('history')">Points history<span class="sr-n">{{ ledger().length }}</span></button>
          <button type="button" role="tab" [class.sr-seg--on]="tab() === 'redemptions'" [attr.aria-selected]="tab() === 'redemptions'" (click)="tab.set('redemptions')">My redemptions<span class="sr-n">{{ redemptions().length }}</span></button>
        </div>
      </div>

      <section class="sr-card sr-panel" style="margin-top: 16px">
        @if (tab() === 'history') {
          <div class="sr-ledger">
            @for (entry of ledger(); track entry.id) {
              <div class="sr-lrow">
                <span class="sr-lic {{ icon(entry).tone }}" [gggsRewardArt]="icon(entry).svg"></span>
                <span>
                  <b>{{ entry.note }}</b>
                  <span>{{ entry.kind }} · {{ entry.occurredOn | date: 'd MMM y' }}@if (entry.expiresOn && entry.remainingPoints > 0) { · {{ entry.remainingPoints }} lapse {{ entry.expiresOn | date: 'd MMM y' }}}</span>
                </span>
                <span class="sr-lpts" [style.color]="entry.points < 0 ? 'var(--gggs-color-danger)' : 'var(--gggs-color-success)'">{{ entry.points > 0 ? '+' : '' }}{{ entry.points }}</span>
              </div>
            } @empty {
              <div class="sr-empty" style="border: 0">No points yet. Medals and awards add them here.</div>
            }
          </div>
        } @else {
          <div class="sr-ledger">
            @for (redemption of redemptions(); track redemption.id) {
              <div class="sr-lrow">
                <span class="sr-lic sr-lic--spend" [gggsRewardArt]="giftIcon"></span>
                <span><b>{{ redemption.itemName }}</b><span>{{ redemption.points }} points · {{ redemption.requestedOn | date: 'd MMM y' }}{{ redemption.note ? ' · ' + redemption.note : '' }}</span></span>
                <span class="sr-lpts">
                  @if (redemption.status === 'Requested') {
                    <button type="button" class="sr-link" (click)="cancel(redemption)">Cancel</button>
                  }
                  <gggs-status-badge [status]="redemption.status" />
                </span>
              </div>
            } @empty {
              <div class="sr-empty" style="border: 0">No redemptions yet. <a class="sr-link" routerLink="/me/rewards/store">Browse the store</a></div>
            }
          </div>
        }
      </section>
    </div>
  `,
})
export class PointsPage {
  private readonly api = inject(RewardsApi);

  protected readonly giftIcon = LEDGER_ICON.Redeemed.svg;
  protected readonly wallet = signal<RewardWallet | null>(null);
  protected readonly ledger = signal<readonly PointLedgerItem[]>([]);
  protected readonly redemptions = signal<readonly RedemptionItem[]>([]);
  protected readonly tab = signal<'history' | 'redemptions'>('history');
  protected readonly error = signal<string | null>(null);

  constructor() {
    this.refresh();
  }

  protected icon(entry: PointLedgerItem) {
    return LEDGER_ICON[entry.kind] ?? LEDGER_ICON.Earned;
  }

  protected async cancel(redemption: RedemptionItem): Promise<void> {
    try {
      await this.api.cancelMine(redemption.id);
      this.refresh();
    } catch (error) {
      this.error.set(errorText(error, 'The redemption could not be cancelled.'));
    }
  }

  private refresh(): void {
    this.api.wallet().then((wallet) => this.wallet.set(wallet), (error: unknown) => this.error.set(errorText(error, 'Your points could not be loaded.')));
    this.api.ledger().then((ledger) => this.ledger.set(ledger), () => undefined);
    this.api.myRedemptions().then((items) => this.redemptions.set(items), () => undefined);
  }
}
