import { DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, ViewEncapsulation, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { EmployeeSelect } from '@gggs/shared/employee-reference';
import { RewardsApi } from '@gggs/shared/experience';
import type { RewardDashboard } from '@gggs/shared/models';
import { FormDialog } from '@gggs/shared/ui';
import { RewardArt, medalSvg } from './art/reward-art';
import { RewardAvatar, TIER_LABEL, errorText } from './rewards-shared';

/** The programme at a glance: how recognition flows, what waits on the team, and the budgets. */
@Component({
  selector: 'gggs-rewards-overview-page',
  imports: [DecimalPipe, FormsModule, RouterLink, EmployeeSelect, FormDialog, RewardArt, RewardAvatar],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/sr-base.css', './styles/sr-parts.css', './styles/sr-store.css', './styles/sr-admin.css'],
  template: `
    <div class="sr">
      <div class="sr-head">
        <div>
          <span class="sr-eyebrow"><i></i>Programme team</span>
          <h2>Programme overview</h2>
          <p>How recognition is flowing this year, what is waiting on you, and how much budget each team has left.</p>
        </div>
        @if (canProgram) {
          <div class="sr-acts"><button type="button" class="sr-btn sr-btn--ghost" (click)="openAdjust()">Adjust points</button></div>
        }
      </div>

      @if (notice()) {
        <p class="alert alert--success" role="status">{{ notice() }}</p>
      }
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }

      @if (dashboard(); as d) {
        <div class="sr-kpis">
          <div class="sr-kpi"><span>Recognitions this month</span><b>{{ d.recognitionsThisMonth }}</b></div>
          <div class="sr-kpi"><span>Points awarded this year</span><b>{{ d.pointsAwardedThisYear | number }}</b><small>worth {{ d.valueAwardedThisYear | number: '1.0-0' }}</small></div>
          <a class="sr-kpi" routerLink="/rewards/approvals"><span>Awaiting approval</span><b>{{ d.pendingApprovals }}</b><small>Open approvals</small></a>
          <a class="sr-kpi" routerLink="/rewards/redemptions"><span>Redemptions to fulfil</span><b>{{ d.pendingRedemptions }}</b><small>Open redemptions</small></a>
          <div class="sr-kpi"><span>Points outstanding</span><b>{{ d.pointsOutstanding | number }}</b><small>unspent in wallets</small></div>
        </div>

        <div class="sr-grid2">
          <section class="sr-card sr-panel">
            <div class="sr-panel-head"><div><h3>Medals given this year</h3><p>By tier. Peer medals keep the base wide; platinum stays rare.</p></div></div>
            @for (row of tiers(); track row.tier) {
              <div class="sr-brow"><b><span [gggsRewardArt]="row.art"></span>{{ row.label }}</b><div class="sr-bar"><i [style.width.%]="row.share"></i></div><span class="sr-v">{{ row.count }}</span></div>
            }
          </section>
          <section class="sr-card sr-panel">
            <div class="sr-panel-head"><div><h3>Budgets {{ year }}</h3><p>Manager medals and awards draw from these.</p></div>@if (canProgram) {<a class="sr-link" style="margin-left: auto" routerLink="/rewards/programme">Manage</a>}</div>
            @for (budget of d.budgets; track budget.id) {
              <div class="sr-brow"><b>{{ budget.department }}</b><div class="sr-bar" [class.sr-bar--hot]="budget.usedPercent >= 90"><i [style.width.%]="budget.usedPercent > 100 ? 100 : budget.usedPercent"></i></div><span class="sr-v">{{ budget.usedPercent }}% · {{ budget.points - budget.used | number }} left</span></div>
            } @empty {
              <p class="sr-role">No budgets set, so manager medals are unlimited.</p>
            }
          </section>
          <section class="sr-card sr-panel">
            <div class="sr-panel-head"><div><h3>Most recognised this quarter</h3><p>By points received.</p></div></div>
            @for (leader of d.topRecipients; track leader.employeeId) {
              <div class="sr-leader"><gggs-sr-avatar [name]="leader.name ?? ''" [size]="34" /><span><b>{{ leader.name }}</b></span><span class="sr-v">{{ leader.points | number }} pts · {{ leader.count }}</span></div>
            } @empty {
              <p class="sr-role">No one yet this quarter.</p>
            }
          </section>
          <section class="sr-card sr-panel">
            <div class="sr-panel-head"><div><h3>Most generous this quarter</h3><p>People who recognise others most often.</p></div></div>
            @for (leader of d.topGivers; track leader.employeeId) {
              <div class="sr-leader"><gggs-sr-avatar [name]="leader.name ?? ''" [size]="34" /><span><b>{{ leader.name }}</b></span><span class="sr-v">{{ leader.count }} given</span></div>
            } @empty {
              <p class="sr-role">No one yet this quarter.</p>
            }
          </section>
        </div>
      }
    </div>

    <gggs-form-dialog [(visible)]="adjustOpen" title="Adjust points" description="Adds or takes points outside the rules, with a reason the person sees." [busy]="busy()" [error]="formError()" [saveDisabled]="!adjustEmployee() || !adjustPoints() || !adjustNote().trim()" (save)="adjust()">
      <div class="stack">
        <label class="field"><span class="field__label">Employee</span><gggs-employee-select [ngModel]="adjustEmployee()" (ngModelChange)="adjustEmployee.set($event)" /></label>
        <label class="field"><span class="field__label">Points (negative to take away)</span><input type="number" [value]="adjustPoints()" (input)="adjustPoints.set(+$any($event.target).value)" /></label>
        <label class="field"><span class="field__label">Why</span><input type="text" maxlength="250" placeholder="For example: hackathon prize" [value]="adjustNote()" (input)="adjustNote.set($any($event.target).value)" /></label>
      </div>
    </gggs-form-dialog>
  `,
})
export class RewardsOverviewPage {
  private readonly api = inject(RewardsApi);

  protected readonly canProgram = inject(PermissionStore).has('reward.program.manage');
  protected readonly year = new Date().getFullYear();
  protected readonly dashboard = signal<RewardDashboard | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly adjustOpen = signal(false);
  protected readonly adjustEmployee = signal<string | null>(null);
  protected readonly adjustPoints = signal(0);
  protected readonly adjustNote = signal('');
  protected readonly busy = signal(false);
  protected readonly formError = signal<string | null>(null);

  protected readonly tiers = computed(() => {
    const rows = this.dashboard()?.medalsByTier ?? [];
    const most = Math.max(1, ...rows.map((row) => row.count));
    return rows.map((row) => ({ ...row, label: TIER_LABEL[row.tier], share: (row.count / most) * 100, art: medalSvg({ tier: row.tier, emblem: 'Star', ribbon: false, mini: true, shine: false }) }));
  });

  constructor() {
    this.api.dashboard().then((dashboard) => this.dashboard.set(dashboard), (error: unknown) => this.error.set(errorText(error, 'The overview could not be loaded.')));
  }

  protected openAdjust(): void {
    this.adjustEmployee.set(null);
    this.adjustPoints.set(0);
    this.adjustNote.set('');
    this.formError.set(null);
    this.adjustOpen.set(true);
  }

  protected async adjust(): Promise<void> {
    this.busy.set(true);
    this.formError.set(null);
    try {
      await this.api.adjust(this.adjustEmployee() ?? '', this.adjustPoints(), this.adjustNote().trim());
      this.adjustOpen.set(false);
      this.notice.set('Points adjusted.');
      this.dashboard.set(await this.api.dashboard());
    } catch (error) {
      this.formError.set(errorText(error, 'The points could not be adjusted.'));
    } finally {
      this.busy.set(false);
    }
  }
}
