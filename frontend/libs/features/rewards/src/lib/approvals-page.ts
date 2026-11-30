import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, ViewEncapsulation, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { RewardsApi } from '@gggs/shared/experience';
import type { RecognitionItem } from '@gggs/shared/models';
import { RewardArt, artFor } from './art/reward-art';
import { errorText, relative, titleOf } from './rewards-shared';

/**
 * Spot awards and trophies that wait on an approver. The decision itself is taken in Approvals,
 * where the workflow routes it; this is the programme team's view of what is in flight.
 */
@Component({
  selector: 'gggs-rewards-approvals-page',
  imports: [DatePipe, RouterLink, RewardArt],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/sr-base.css', './styles/sr-parts.css', './styles/sr-admin.css'],
  template: `
    <div class="sr">
      <div class="sr-head">
        <div>
          <span class="sr-eyebrow"><i></i>Programme team</span>
          <h2>Approvals</h2>
          <p>Spot awards and trophies need a second pair of eyes before they reach the person. Approvers decide in Approvals; cash is paid with the next payroll once approved.</p>
        </div>
        <div class="sr-acts"><a class="sr-btn sr-btn--ghost" routerLink="/approvals">Open my approvals</a></div>
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @for (card of cards(); track card.item.id) {
        <article class="sr-card sr-appr">
          <span [gggsRewardArt]="card.art"></span>
          <div>
            <h4>{{ card.item.giverName ?? 'The company' }} → {{ card.item.recipientName }}</h4>
            <p>{{ card.item.message }}</p>
            <div class="sr-tags">
              <span class="sr-tag">{{ card.title }}</span>
              <span class="sr-tag">{{ card.item.points }} points</span>
              @if (card.item.cashAmount) {
                <span class="sr-tag">{{ card.item.cashAmount }} cash</span>
              }
              <span class="sr-tag" [title]="card.item.givenOn | date: 'd MMM y'">Asked {{ card.when }}</span>
            </div>
          </div>
          <div class="sr-acts">
            @if (card.item.workflowInstanceId) {
              <a class="sr-btn sr-btn--red sr-btn--sm" [routerLink]="['/approvals/requests', card.item.workflowInstanceId]">Open the request</a>
            }
          </div>
        </article>
      } @empty {
        @if (loaded()) {
          <div class="sr-empty">Nothing is waiting. New spot awards and trophies that need approval appear here.</div>
        }
      }
    </div>
  `,
})
export class RewardsApprovalsPage {
  private readonly api = inject(RewardsApi);

  private readonly pending = signal<readonly RecognitionItem[]>([]);
  protected readonly loaded = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly cards = computed(() => this.pending().map((item) => ({ item, art: artFor(item, { shine: false }), title: titleOf(item), when: relative(item.givenOn).toLowerCase() })));

  constructor() {
    this.api.recognitions('Pending').then(
      (items) => {
        this.pending.set(items);
        this.loaded.set(true);
      },
      (error: unknown) => this.error.set(errorText(error, 'The approvals could not be loaded.')),
    );
  }
}
