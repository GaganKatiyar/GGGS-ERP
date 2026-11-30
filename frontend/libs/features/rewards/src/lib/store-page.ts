import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, ViewEncapsulation, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { RewardsApi } from '@gggs/shared/experience';
import type { CatalogItem, RewardWallet } from '@gggs/shared/models';
import { FormDialog } from '@gggs/shared/ui';
import { RewardArt } from './art/reward-art';
import { burst } from './art/confetti';
import { errorText } from './rewards-shared';

/** An icon for a catalogue item, from its category (and a few names), drawn in the category's colours. */
const ICONS: Record<string, string> = {
  vouchers: '<rect x="3" y="6" width="18" height="12" rx="2"/><path d="M3 10h18M7 15h4"/>',
  merchandise: '<path d="M8 4 3 7l2 4 2-1v10h10V10l2 1 2-4-5-3a4 4 0 0 1-8 0Z"/>',
  electronics: '<path d="M4 15v-3a8 8 0 0 1 16 0v3"/><rect x="3" y="14" width="4" height="6" rx="1.5"/><rect x="17" y="14" width="4" height="6" rx="1.5"/>',
  experiences: '<circle cx="12" cy="12" r="4"/><path d="M12 2v2M12 20v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2 12h2M20 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4"/>',
  other: '<path d="M20 12v9H4v-9M2 7h20v5H2zM12 21V7M12 7S10.5 3 8 3.5 6 7 12 7Zm0 0s1.5-4 4-3.5S18 7 12 7Z"/>',
};

export function itemArt(item: Pick<CatalogItem, 'category' | 'name'>): { readonly css: string; readonly svg: string } {
  const key = item.category.trim().toLowerCase();
  const css = key in ICONS && key !== 'other' ? key : 'other';
  const icon = /lunch|meal|food/i.test(item.name) ? '<path d="M5 3v8a3 3 0 0 0 6 0V3M8 3v18M17 3c-2 2-3 5-3 8h3v10"/>' : ICONS[css];
  return { css: 'sr-art-' + css, svg: `<svg viewBox="0 0 24 24" aria-hidden="true">${icon}</svg>` };
}

/** Spending points: the catalogue by category, with what each costs against one's balance. */
@Component({
  selector: 'gggs-store-page',
  imports: [DatePipe, RouterLink, RewardArt, FormDialog],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/sr-base.css', './styles/sr-parts.css', './styles/sr-store.css'],
  template: `
    <div class="sr">
      <div class="sr-head">
        <div>
          <span class="sr-eyebrow"><i></i>Spend your points</span>
          <h2>Rewards store</h2>
          <p>Swap points for vouchers, kit and time off. The rewards team fulfils requests and tells you when it's done.</p>
        </div>
        <div class="sr-acts"><a class="sr-btn sr-btn--ghost" routerLink="/me/rewards/points">My points</a></div>
      </div>

      @if (wallet(); as w) {
        <section class="sr-wallet">
          <span class="sr-wallet__coin"></span>
          <div><b class="sr-wallet__bal">{{ w.balance }}</b><span>points · worth {{ w.balance * w.pointValue }} {{ w.currency }}</span></div>
          @if (w.expiringSoon && w.nextExpiry) {
            <div class="sr-wallet__exp"><b>{{ w.expiringSoon }} points</b> lapse on {{ w.nextExpiry | date: 'd MMM y' }}. Spend them first.</div>
          } @else {
            <div class="sr-wallet__exp">No points lapse in the next 30 days.</div>
          }
        </section>
      }

      @if (notice()) {
        <p class="alert alert--success" role="status">{{ notice() }}</p>
      }
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }

      <div class="sr-chips" style="margin-bottom: 16px" role="group" aria-label="Category">
        @for (category of categories(); track category) {
          <button type="button" class="sr-chip" [class.sr-chip--on]="category === shown()" [attr.aria-pressed]="category === shown()" (click)="shown.set(category)">{{ category }}</button>
        }
      </div>

      <div class="sr-items">
        @for (card of cards(); track card.item.id) {
          <article class="sr-item">
            <div class="sr-item__art {{ card.art.css }}">
              <span [gggsRewardArt]="card.art.svg"></span>
              @if (card.item.stock !== undefined && card.item.stock !== null) {
                <span class="sr-item__stock">{{ card.item.stock }} left</span>
              }
            </div>
            <div class="sr-item__body">
              <span class="sr-tag" style="align-self: flex-start">{{ card.item.category }}</span>
              <b>{{ card.item.name }}</b>
              <p>{{ card.item.description ?? '' }}</p>
              <div class="sr-item__foot">
                <span class="sr-cost"><i class="sr-coin-ico"></i>{{ card.item.pointsCost }}</span>
                <button type="button" class="sr-btn sr-btn--red sr-btn--sm" [disabled]="card.short > 0 || card.item.stock === 0" (click)="confirm.set(card.item)">{{ card.item.stock === 0 ? 'Out of stock' : 'Redeem' }}</button>
              </div>
              @if (card.short > 0) {
                <span class="sr-need">{{ card.short }} more points to go</span>
                <div class="sr-bar"><i [style.width.%]="card.progress"></i></div>
              }
            </div>
          </article>
        } @empty {
          <div class="sr-empty">The store is empty for now.</div>
        }
      </div>
    </div>

    <gggs-form-dialog [visible]="!!confirm()" (visibleChange)="!$event && confirm.set(null)" [title]="'Redeem ' + (confirm()?.name ?? '') + '?'" description="The rewards team fulfils it and tells you. You can cancel until then." [saveLabel]="'Redeem ' + (confirm()?.pointsCost ?? 0) + ' points'" [busy]="busy()" [error]="formError()" (save)="redeem()">
      @if (confirm(); as item) {
        <div class="sr" style="display: grid; gap: 8px">
          <div style="display: flex; justify-content: space-between"><span>Your points</span><b>{{ wallet()?.balance ?? 0 }}</b></div>
          <div style="display: flex; justify-content: space-between"><span>{{ item.name }}</span><b>− {{ item.pointsCost }}</b></div>
          <div style="display: flex; justify-content: space-between; border-top: 1px solid var(--gggs-color-border); padding-top: 8px"><span>Left after</span><b>{{ (wallet()?.balance ?? 0) - item.pointsCost }}</b></div>
        </div>
      }
    </gggs-form-dialog>
  `,
})
export class StorePage {
  private readonly api = inject(RewardsApi);

  protected readonly wallet = signal<RewardWallet | null>(null);
  private readonly catalog = signal<readonly CatalogItem[]>([]);
  protected readonly shown = signal('All');
  protected readonly confirm = signal<CatalogItem | null>(null);
  protected readonly busy = signal(false);
  protected readonly notice = signal<string | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly formError = signal<string | null>(null);

  protected readonly categories = computed(() => ['All', ...new Set(this.catalog().map((item) => item.category))]);
  protected readonly cards = computed(() => {
    const balance = this.wallet()?.balance ?? 0;
    return this.catalog()
      .filter((item) => this.shown() === 'All' || item.category === this.shown())
      .map((item) => ({ item, art: itemArt(item), short: item.pointsCost - balance, progress: Math.min(100, Math.round((balance / item.pointsCost) * 100)) }));
  });

  constructor() {
    this.refresh();
  }

  protected async redeem(): Promise<void> {
    const item = this.confirm();
    if (!item) return;
    this.busy.set(true);
    this.formError.set(null);
    try {
      await this.api.redeem(item.id);
      this.confirm.set(null);
      this.notice.set(`Requested: ${item.name}. The rewards team will be in touch.`);
      burst(innerWidth / 2, innerHeight / 2, 90);
      this.refresh();
    } catch (error) {
      this.formError.set(errorText(error, 'The reward could not be redeemed.'));
    } finally {
      this.busy.set(false);
    }
  }

  private refresh(): void {
    this.api.wallet().then((wallet) => this.wallet.set(wallet), (error: unknown) => this.error.set(errorText(error, 'Your points could not be loaded.')));
    this.api.catalog().then((items) => this.catalog.set(items), (error: unknown) => this.error.set(errorText(error, 'The store could not be loaded.')));
  }
}
