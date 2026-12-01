import { ChangeDetectionStrategy, Component, ViewEncapsulation, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { Skeleton } from '@gggs/shared/ui';
import { CrmApi } from './crm-api';
import type { ActivityItem, ForecastRow, ForecastView, Scoreboard } from './crm-models';
import { ACTIVITY_ICON, CrmAvatar, errorText, money, relative } from './crm-shared';

/** CRM › Forecast: this quarter by owner, won and what is likely to close, against each target. */
@Component({
  selector: 'gggs-crm-forecast-page',
  imports: [FormsModule, Skeleton, CrmAvatar],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-flow.css'],
  template: `
    <div class="crm">
      <div class="crm-head">
        <div>
          <h1>Forecast</h1>
          <p>Commit is open deals at 70% or more closing this quarter; best case adds those at 50% or more. Move deals on the pipeline and this follows.</p>
        </div>
        <div class="crm-acts">
          <button type="button" class="btn btn--sm" (click)="shift(-1)" aria-label="Previous quarter"><i class="pi pi-chevron-left" aria-hidden="true"></i></button>
          <b>{{ view()?.label ?? '' }}</b>
          <button type="button" class="btn btn--sm" (click)="shift(1)" aria-label="Next quarter"><i class="pi pi-chevron-right" aria-hidden="true"></i></button>
        </div>
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (view(); as v) {
        <div class="crm-kpis">
          <div class="crm-card crm-kpi"><span>Target</span><b>{{ money(total().target, v.currency) }}</b></div>
          <div class="crm-card crm-kpi"><span>Won so far</span><b>{{ money(total().won, v.currency) }}</b><span>{{ pct(total().won, total().target) }} of target</span></div>
          <div class="crm-card crm-kpi"><span>Won + commit</span><b>{{ money(total().won + total().commit, v.currency) }}</b><span>{{ pct(total().won + total().commit, total().target) }} of target</span></div>
          <div class="crm-card crm-kpi"><span>Best case</span><b>{{ money(total().won + total().bestCase, v.currency) }}</b></div>
          <div class="crm-card crm-kpi"><span>Open pipeline in quarter</span><b>{{ money(total().pipeline, v.currency) }}</b></div>
        </div>
        <section class="crm-card">
          <h3>{{ headline() }}</h3>
          <div class="table-wrap">
            <table class="table crm-table">
              <thead><tr><th>Owner</th><th class="crm-r">Target</th><th class="crm-r">Won</th><th class="crm-r">Commit</th><th class="crm-r">Best case</th><th style="min-width: 12rem">Won, then commit</th></tr></thead>
              <tbody>
                @for (row of v.rows; track row.ownerEmployeeId) {
                  <tr>
                    <td><span class="crm-person"><gggs-crm-avatar [name]="row.name" />{{ row.name }}</span></td>
                    <td class="crm-r">
                      @if (canSet) {
                        <input type="number" min="0" step="100000" style="width: 8.5rem; text-align: right" [ngModel]="row.target" (change)="setTarget(row, $any($event.target).value)" [attr.aria-label]="'Target for ' + row.name" />
                      } @else {
                        {{ money(row.target, v.currency) }}
                      }
                    </td>
                    <td class="crm-r">{{ money(row.won, v.currency) }}</td>
                    <td class="crm-r">{{ money(row.commit, v.currency) }}</td>
                    <td class="crm-r">{{ money(row.bestCase, v.currency) }}</td>
                    <td>
                      <span class="crm-bar" style="height: 0.75rem" [title]="pct(row.won + row.commit, row.target) + ' of target'">
                        <i [style.width.%]="part(row.won, row.target)"></i><i class="crm-bar--soft" [style.width.%]="part(row.commit, row.target)"></i>
                      </span>
                    </td>
                  </tr>
                } @empty {
                  <tr><td colspan="6" class="crm-empty">No deals close in this quarter and no targets are set.</td></tr>
                }
              </tbody>
            </table>
          </div>
        </section>
      } @else if (!error()) {
        <gggs-skeleton [lines]="6" />
      }
    </div>
  `,
})
export class CrmForecastPage {
  private readonly api = inject(CrmApi);
  protected readonly canSet = inject(PermissionStore).has('crm.settings.manage');
  protected readonly view = signal<ForecastView | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly total = computed(() => {
    const rows = this.view()?.rows ?? [];
    const sum = (key: keyof Omit<ForecastRow, 'ownerEmployeeId' | 'name'>): number => rows.reduce((total, row) => total + row[key], 0);
    return { target: sum('target'), won: sum('won'), commit: sum('commit'), bestCase: sum('bestCase'), pipeline: sum('pipeline') };
  });
  protected readonly headline = computed(() => {
    const t = this.total();
    return t.target > 0 ? `The team is on course for ${this.pct(t.won + t.commit, t.target)} of the quarter's target` : 'Set targets to see the team against them';
  });

  constructor() {
    void this.load();
  }

  private async load(year?: number, quarter?: number): Promise<void> {
    try {
      this.view.set(await this.api.forecast(year, quarter));
      this.error.set(null);
    } catch (error) {
      this.error.set(errorText(error, 'The forecast could not be loaded.'));
    }
  }

  protected shift(by: number): void {
    const v = this.view();
    if (!v) {
      return;
    }

    let quarter = v.quarter + by;
    let year = v.year;
    if (quarter < 1) {
      quarter = 4;
      year--;
    } else if (quarter > 4) {
      quarter = 1;
      year++;
    }

    void this.load(year, quarter);
  }

  protected async setTarget(row: ForecastRow, value: string): Promise<void> {
    const v = this.view();
    if (!v) {
      return;
    }

    try {
      await this.api.saveTarget(row.ownerEmployeeId, v.year, v.quarter, Math.max(0, +value || 0));
      await this.load(v.year, v.quarter);
    } catch (error) {
      this.error.set(errorText(error, 'The target could not be saved.'));
    }
  }

  protected money(value: number, currency: string): string {
    return money(value, currency);
  }

  protected pct(value: number, of: number): string {
    return of > 0 ? `${Math.round((value / of) * 100)}%` : '—';
  }

  protected part(value: number, of: number): number {
    return of > 0 ? Math.min(100, (value / of) * 100) : 0;
  }
}

/** The scoreboard on Sales home: who has won what this financial year. */
@Component({
  selector: 'gggs-crm-scoreboard',
  imports: [Skeleton, CrmAvatar],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css'],
  template: `
    <section class="crm-card">
      <h3>Scoreboard</h3>
      <p class="crm-hint">Deals won and lost in {{ board()?.label ?? 'this financial year' }}, open pipeline and activity logged in the last 30 days.</p>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (board(); as b) {
        <div class="table-wrap">
          <table class="table crm-table">
            <thead><tr><th>Rank</th><th>Owner</th><th class="crm-r">Won</th><th class="crm-r">Value won</th><th class="crm-r">Win rate</th><th class="crm-r">Open pipeline</th><th class="crm-r">Activities</th></tr></thead>
            <tbody>
              @for (row of b.rows; track row.ownerEmployeeId; let i = $index) {
                <tr>
                  <td><b>#{{ i + 1 }}</b></td>
                  <td><span class="crm-person"><gggs-crm-avatar [name]="row.name" />{{ row.name }}</span></td>
                  <td class="crm-r">{{ row.won }}</td>
                  <td class="crm-r">{{ money(row.wonAmount, b.currency) }}</td>
                  <td class="crm-r">{{ row.won + row.lost ? row.winRate + '%' : '—' }}</td>
                  <td class="crm-r">{{ money(row.openAmount, b.currency) }}</td>
                  <td class="crm-r">{{ row.activities }}</td>
                </tr>
              } @empty {
                <tr><td colspan="7" class="crm-empty">No deals yet.</td></tr>
              }
            </tbody>
          </table>
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="4" />
      }
    </section>
  `,
})
export class CrmScoreboard {
  private readonly api = inject(CrmApi);
  protected readonly board = signal<Scoreboard | null>(null);
  protected readonly error = signal<string | null>(null);

  constructor() {
    this.api.scoreboard().then((board) => this.board.set(board), (error: unknown) => this.error.set(errorText(error, 'The scoreboard could not be loaded.')));
  }

  protected money(value: number, currency: string): string {
    return money(value, currency);
  }
}

/** CRM › Deal feed: everything that happened to the deals one can see, newest first. */
@Component({
  selector: 'gggs-crm-feed-page',
  imports: [RouterLink, Skeleton],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-flow.css'],
  template: `
    <div class="crm">
      <div class="crm-head"><div><h1>Deal feed</h1><p>Stage changes, wins, calls, emails and notes across the deals you can see.</p></div></div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      <section class="crm-card">
        @if (items(); as list) {
          <ul class="crm-tl">
            @for (item of list; track item.id) {
              <li>
                <span class="crm-ic"><i [class]="icons[item.kind]" aria-hidden="true"></i></span>
                <div><b>{{ item.byName ?? 'Nuts and Bolts' }}</b> · {{ item.text }} · <a [routerLink]="['/crm/pipeline', item.dealId]">{{ item.companyName }}: {{ item.dealName }}</a><small>{{ when(item.at) }}</small></div>
              </li>
            } @empty {
              <li style="display: block"><p class="crm-hint">Nothing has happened yet.</p></li>
            }
          </ul>
        } @else if (!error()) {
          <gggs-skeleton [lines]="8" />
        }
      </section>
    </div>
  `,
})
export class CrmFeedPage {
  private readonly api = inject(CrmApi);
  protected readonly icons = ACTIVITY_ICON;
  protected readonly items = signal<readonly ActivityItem[] | null>(null);
  protected readonly error = signal<string | null>(null);

  constructor() {
    this.api.feed().then((items) => this.items.set(items), (error: unknown) => this.error.set(errorText(error, 'The feed could not be loaded.')));
  }

  protected when(iso: string): string {
    return relative(iso);
  }
}
