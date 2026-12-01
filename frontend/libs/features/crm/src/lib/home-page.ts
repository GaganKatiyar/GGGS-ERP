import { ChangeDetectionStrategy, Component, ViewEncapsulation, computed, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { Skeleton } from '@gggs/shared/ui';
import { CrmApi } from './crm-api';
import { CrmDealDialog, type DealDialogSeed } from './crm-dialogs';
import type { ActivityItem, CrmHome, DealDetail } from './crm-models';
import { CrmScoreboard } from './insight-pages';
import { ACTIVITY_ICON, CrmAvatar, CrmChip, errorText, money, relative, shortDate } from './crm-shared';

/** CRM › Sales home: the pipeline at a glance, what needs the rep today and the scoreboard. */
@Component({
  selector: 'gggs-crm-home-page',
  imports: [RouterLink, Skeleton, CrmAvatar, CrmChip, CrmDealDialog, CrmScoreboard],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-flow.css'],
  template: `
    <div class="crm">
      <div class="crm-head">
        <div>
          <h1>Sales home</h1>
          <p>Your pipeline, what closes soon and what needs you today. {{ home()?.quarterLabel ?? '' }}</p>
        </div>
        <div class="crm-acts">
          @if (canLeads) {
            <a class="btn" routerLink="/crm/inbound"><i class="pi pi-inbox" aria-hidden="true"></i> Inbound queue{{ home()?.inbound ? ' · ' + home()!.inbound : '' }}</a>
          }
          @if (canDeal) {
            <button type="button" class="btn btn--primary" (click)="newDeal()"><i class="pi pi-plus" aria-hidden="true"></i> New deal</button>
          }
        </div>
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (home(); as h) {
        <div class="crm-kpis">
          <div class="crm-card crm-kpi"><span>Open pipeline</span><b>{{ money(h.openAmount, h.currency) }}</b><span>{{ h.openDeals }} deals</span></div>
          <div class="crm-card crm-kpi"><span>Weighted pipeline</span><b>{{ money(h.weighted, h.currency) }}</b><span>by stage probability</span></div>
          <div class="crm-card crm-kpi"><span>Won this quarter</span><b>{{ money(h.wonThisQuarter, h.currency) }}</b><span>{{ h.wonCountThisQuarter }} deals</span></div>
          <div class="crm-card crm-kpi"><span>Win rate</span><b>{{ h.winRate }}%</b><span>won ÷ closed, last 12 months</span></div>
          <div class="crm-card crm-kpi"><span>Leads to work</span><b>{{ h.leadsToWork }}</b><span>new or not reached yet</span></div>
        </div>
        <div class="crm-g2">
          <div class="crm-stack">
            <section class="crm-card">
              <h3>Pipeline by stage <a class="btn btn--sm" routerLink="/crm/pipeline">Open board</a></h3>
              @for (stage of h.stages; track stage.stageId) {
                <a class="crm-hrow" routerLink="/crm/pipeline">
                  <b>{{ stage.name }} <span class="crm-muted">· {{ stage.count }}</span></b>
                  <span class="crm-bar"><i [style.width.%]="share(stage.amount)" [style.background]="stage.colour"></i></span>
                  <em>{{ money(stage.amount, h.currency) }}</em>
                </a>
              }
            </section>
            <section class="crm-card">
              <h3>Closing in the next 30 days</h3>
              <div class="table-wrap">
                <table class="table crm-table">
                  <thead><tr><th>Deal</th><th>Stage</th><th>Close</th><th>Owner</th><th class="crm-r">Amount</th></tr></thead>
                  <tbody>
                    @for (deal of h.closing; track deal.id) {
                      <tr class="crm-link" (click)="open(deal.id)">
                        <td><b>{{ deal.name }}</b><span class="crm-sub">{{ deal.companyName }}</span></td>
                        <td><gggs-crm-chip [label]="deal.stageName" /></td>
                        <td [class.text-danger]="deal.closeOn < todayIso">{{ date(deal.closeOn) }}</td>
                        <td><gggs-crm-avatar [name]="deal.ownerName" /></td>
                        <td class="crm-r">{{ money(deal.amount, deal.currency) }}</td>
                      </tr>
                    } @empty {
                      <tr><td colspan="5" class="crm-empty">Nothing is due to close in the next 30 days.</td></tr>
                    }
                  </tbody>
                </table>
              </div>
            </section>
          </div>
          <div class="crm-stack">
            <section class="crm-card">
              <h3>My day <gggs-crm-chip [label]="openTasks() + ' left'" /></h3>
              @for (task of tasks(); track task.id) {
                <label class="crm-task" [class.crm-task--done]="task.done">
                  <input type="checkbox" [checked]="task.done" (change)="tick(task, $any($event.target).checked)" />
                  <span>
                    {{ task.text }}
                    @if (task.dealId) {
                      <a [routerLink]="['/crm/pipeline', task.dealId]">{{ task.dealName }}</a>
                    } @else if (task.leadId) {
                      <a [routerLink]="['/crm/leads', task.leadId]">{{ task.leadName }}</a>
                    }
                  </span>
                  <small [class.text-danger]="!task.done && !!task.dueOn && task.dueOn < todayIso">{{ date(task.dueOn) }}</small>
                </label>
              } @empty {
                <p class="crm-hint">No tasks. Add one from a deal or lead.</p>
              }
            </section>
            <section class="crm-card">
              <h3>Recent activity <a class="btn btn--sm" routerLink="/crm/feed">Deal feed</a></h3>
              <ul class="crm-tl">
                @for (item of h.recent; track item.id) {
                  <li>
                    <span class="crm-ic"><i [class]="icons[item.kind]" aria-hidden="true"></i></span>
                    <div>{{ item.text }} · <a [routerLink]="['/crm/pipeline', item.dealId]">{{ item.dealName }}</a><small>{{ item.byName ?? 'Nuts and Bolts' }} · {{ when(item.at) }}</small></div>
                  </li>
                } @empty {
                  <li style="display: block"><p class="crm-hint">Nothing yet.</p></li>
                }
              </ul>
            </section>
          </div>
        </div>
        <gggs-crm-scoreboard />
      } @else if (!error()) {
        <gggs-skeleton [lines]="8" />
      }
    </div>
    <gggs-crm-deal-dialog [(visible)]="dealOpen" [seed]="seed()" (saved)="created($event)" />
  `,
})
export class CrmHomePage {
  private readonly api = inject(CrmApi);
  private readonly router = inject(Router);
  private readonly permissions = inject(PermissionStore);

  protected readonly canDeal = this.permissions.has('crm.deal.manage');
  protected readonly canLeads = this.permissions.has('crm.lead.view');
  protected readonly icons = ACTIVITY_ICON;
  protected readonly todayIso = new Date().toISOString().slice(0, 10);
  protected readonly home = signal<CrmHome | null>(null);
  protected readonly tasks = signal<readonly ActivityItem[]>([]);
  protected readonly error = signal<string | null>(null);
  protected readonly dealOpen = signal(false);
  protected readonly seed = signal<DealDialogSeed | null>(null);
  protected readonly openTasks = computed(() => this.tasks().filter((task) => !task.done).length);
  private readonly maxStage = computed(() => Math.max(1, ...(this.home()?.stages ?? []).map((stage) => stage.amount)));

  constructor() {
    void this.load();
  }

  private async load(): Promise<void> {
    try {
      const home = await this.api.home();
      this.home.set(home);
      this.tasks.set(home.tasks);
    } catch (error) {
      this.error.set(errorText(error, 'The sales home could not be loaded.'));
    }
  }

  protected money(value: number, currency: string): string {
    return money(value, currency);
  }

  protected date(iso: string | null): string {
    return shortDate(iso);
  }

  protected when(iso: string): string {
    return relative(iso);
  }

  protected share(amount: number): number {
    return (amount / this.maxStage()) * 100;
  }

  protected open(id: string): void {
    void this.router.navigate(['/crm/pipeline', id]);
  }

  protected newDeal(): void {
    this.seed.set({ title: 'New deal', values: {} });
    this.dealOpen.set(true);
  }

  protected created(deal: DealDetail): void {
    void this.router.navigate(['/crm/pipeline', deal.row.id]);
  }

  protected async tick(task: ActivityItem, done: boolean): Promise<void> {
    try {
      const saved = await this.api.complete(task.id, done);
      this.tasks.update((list) => list.map((item) => (item.id === saved.id ? saved : item)));
    } catch (error) {
      this.error.set(errorText(error, 'The task could not be updated.'));
    }
  }
}
