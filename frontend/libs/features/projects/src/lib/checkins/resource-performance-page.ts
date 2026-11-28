import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ApiError } from '@gggs/core/http';
import { CheckInsApi } from '@gggs/shared/delivery';
import type { CheckInPerformance, CheckInSignal, PerformanceRow } from '@gggs/shared/models';
import { FIT_LABEL, FIT_TONE, SIGNAL_LABEL, SIGNAL_TONE, WORKLOAD_LABEL, bar, dayLabel, score, signalText } from './check-ins';

interface Attention {
  readonly key: string;
  readonly row: PerformanceRow;
  readonly signal: CheckInSignal;
}

const HEALTH = { Healthy: { label: 'Healthy', tone: 'info' }, Watch: { label: 'Watch', tone: 'ready' }, AtRisk: { label: 'At risk', tone: 'crit' } } as const;

/**
 * Resource Performance: what check-ins add up to over six weeks - each person's own rating against the
 * reviewer's, their fit, how regularly they check in - next to each project's check-in health, with
 * the signals that need a manager's attention first.
 */
@Component({
  selector: 'gggs-resource-performance-page',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['../billing/billing-3d.css', '../billing/billing-list.css', '../billing/billing-form.css', './check-ins.css', './check-in-admin.css'],
  template: `
    <div class="s-head">
      <h1>Resource Performance</h1>
      <p class="small muted">Self-assessment and reviewer ratings from check-ins, next to how each project is doing.</p>
      <div class="s-end">
        <div class="s-seg" role="group" aria-label="Project">
          <button type="button" [attr.aria-pressed]="project() === ''" (click)="pickProject('')">All projects</button>
          @for (p of data()?.projects ?? []; track p.projectId) {
            <button type="button" [attr.aria-pressed]="project() === p.projectId" (click)="pickProject(p.projectId)">{{ p.code }}</button>
          }
        </div>
        <span class="xs muted">Last 6 weeks · averages over 4</span>
      </div>
    </div>

    @if (error(); as e) {
      <p class="s-note s-note--crit" role="alert">{{ e }}</p>
    }

    @if (!data()) {
      <section class="s-card"><p class="s-empty">{{ error() ? 'Performance could not be loaded.' : 'Loading…' }}</p></section>
    } @else if (!data()!.people.length) {
      <section class="s-card s-card--pad" style="justify-items: center; text-align: center; padding-block: 2.5rem">
        <h2>No check-ins yet</h2>
        <p class="small muted" style="max-width: 32rem">Once projects use check-ins and people send them, their ratings and fit show here. Choose which projects use check-ins in Activity tracking.</p>
        <a class="btn btn--sm" routerLink="/projects/activity-tracking">Activity tracking</a>
      </section>
    } @else {
      <div class="ci-cards">
        @for (p of projects(); track p.projectId) {
          <section class="s-card s-card--pad">
            <div class="ci-row ci-row--between">
              <div>
                <span class="xs" style="color: var(--gggs-color-primary); font-weight: 700">{{ p.code }}</span>
                <h2>{{ p.name }}</h2>
                <span class="xs muted">{{ p.customerName ?? 'Internal' }} · {{ p.people }} {{ p.people === 1 ? 'person' : 'people' }} on check-ins</span>
              </div>
              <span class="b-st b-st--{{ health[p.health].tone }}">{{ health[p.health].label }}</span>
            </div>
            <div class="ci-metrics">
              <div class="ci-metric"><b>{{ p.onTimePercent === null || p.onTimePercent === undefined ? '—' : p.onTimePercent + '%' }}</b><span>On time</span></div>
              <div class="ci-metric"><b>{{ score(p.rating) }}</b><span>Avg rating</span></div>
              <div class="ci-metric"><b>{{ score(p.mood) }}</b><span>Avg satisfaction</span></div>
              <div class="ci-metric"><b>{{ p.openBlockers }}</b><span>Open blockers</span></div>
              <div class="ci-metric"><b>{{ p.fitConcerns }}</b><span>Fit concerns</span></div>
            </div>
          </section>
        }
      </div>

      @if (attention().length) {
        <div class="ci-stack" style="gap: 0.5rem">
          <h2>Needs attention</h2>
          <div class="ci-signals">
            @for (a of attention(); track a.key) {
              <section class="s-card s-card--pad ci-signal">
                <div class="ci-row ci-row--between"><span class="b-st b-st--{{ signalTone[a.signal] }}">{{ signalLabel[a.signal] }}</span><span class="xs muted">{{ a.row.projectCode }}</span></div>
                <b class="small">{{ a.row.employeeName }}</b>
                <span class="xs">{{ text(a.row, a.signal) }}</span>
                <div><button type="button" class="btn btn--sm" (click)="pick(a.row)">View history</button></div>
              </section>
            }
          </div>
        </div>
      }

      <div class="ci-perf">
        <section class="s-card">
          <div class="s-scroll">
            <table class="s-table">
              <thead>
                <tr>
                  <th scope="col" style="width: 24%">Resource</th>
                  <th scope="col" style="width: 9%">Project</th>
                  <th scope="col" class="r" style="width: 10%">Check-ins</th>
                  <th scope="col" class="r" style="width: 10%">Satisfaction</th>
                  <th scope="col" class="r" style="width: 10%">Rating</th>
                  <th scope="col" style="width: 12%">Fit</th>
                  <th scope="col" class="h-md" style="width: 11%">Trend</th>
                  <th scope="col">Signal</th>
                </tr>
              </thead>
              <tbody>
                @for (r of rows(); track rowKey(r)) {
                  <tr [class.s-strong]="rowKey(r) === rowKey(selected()!)" style="cursor: pointer" (click)="pick(r)">
                    <td>
                      <button type="button" class="btn btn--link" style="padding: 0; text-align: start" (click)="pick(r); $event.stopPropagation()">
                        <span class="s-two"><b>{{ r.employeeName }}</b></span>
                      </button>
                      <span class="s-two xs muted">{{ r.roleName ?? 'Team member' }} · {{ r.allocationPercent }}%</span>
                    </td>
                    <td class="small"><b>{{ r.projectCode }}</b></td>
                    <td class="r num">{{ r.expected ? pct(r) + '%' : '—' }}<span class="s-two xs muted">{{ r.onTime }} of {{ r.expected }}</span></td>
                    <td class="r num">{{ score(r.mood) }}</td>
                    <td class="r num">{{ score(r.rating) }}@if (gap(r)) {<span class="s-two xs ci-gap">self +{{ gap(r) }}</span>}</td>
                    <td>@if (r.fit) {<span class="b-st b-st--{{ fitTone[r.fit] }}">{{ fitLabel[r.fit] }}</span>} @else {<span class="muted">—</span>}</td>
                    <td class="h-md">
                      <div class="ci-chart ci-chart--mini" aria-hidden="true">
                        @for (w of r.weeks; track w.weekStart) {
                          <div class="ci-bars"><div class="ci-bar" [style.height.px]="bar(w.mood, 40)"></div><div class="ci-bar ci-bar--pm" [style.height.px]="bar(w.rating, 40)"></div></div>
                        }
                      </div>
                    </td>
                    <td>
                      <span class="ci-row" style="gap: 0.25rem">
                        @for (s of r.signals; track s) {
                          <span class="b-st b-st--{{ signalTone[s] }}">{{ signalLabel[s] }}</span>
                        } @empty {
                          <span class="b-st b-st--info">On track</span>
                        }
                      </span>
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        </section>

        @if (selected(); as s) {
          <section class="s-card s-card--pad">
            <div class="ci-row" style="gap: 0.65rem">
              <span class="ci-av ci-av--lg">{{ initials(s.employeeName) }}</span>
              <div>
                <h2>{{ s.employeeName }}</h2>
                <p class="xs muted">{{ s.roleName ?? 'Team member' }} · {{ s.projectCode }} · {{ s.allocationPercent }}% allocated</p>
              </div>
            </div>
            <div class="ci-chart">
              @for (w of s.weeks; track w.weekStart) {
                <div class="ci-week">
                  <div class="ci-bars">
                    <div class="ci-bar" [style.height.px]="bar(w.mood, 84)" [attr.title]="'Satisfaction ' + (w.mood ?? '—')"></div>
                    <div class="ci-bar ci-bar--pm" [style.height.px]="bar(w.rating, 84)" [attr.title]="'Rating ' + (w.rating ?? '—')"></div>
                  </div>
                  <small>{{ day(w.weekStart) }}</small>
                </div>
              }
            </div>
            <div class="ci-legend"><span><i class="ci-sw"></i>Satisfaction</span><span><i class="ci-sw ci-sw--pm"></i>Rating</span></div>
            <div class="ci-sep"></div>
            <h3>Project fit, week by week</h3>
            <div class="ci-row" style="gap: 0.25rem">
              @for (w of s.weeks; track w.weekStart) {
                @if (w.fit) {
                  <span class="b-st b-st--{{ fitTone[w.fit] }}">{{ day(w.weekStart) }}: {{ fitLabel[w.fit] }}</span>
                }
              }
              @if (!hasFit(s)) {
                <span class="xs muted">No fit given yet.</span>
              }
            </div>
            @if (s.workload) {
              <p class="xs muted">Latest workload: {{ workloadLabel[s.workload].toLowerCase() }}</p>
            }
            <h3>Latest feedback</h3>
            <p class="small">{{ s.latestFeedback || 'No feedback yet.' }}</p>
            @if (s.latestReviewer) {
              <span class="xs muted">{{ s.latestReviewer }}</span>
            }
            <div class="ci-row">
              <a class="btn btn--sm" [routerLink]="['/projects', s.projectId]" [queryParams]="{ tab: 'team' }">Open project team</a>
              <a class="btn btn--sm" routerLink="/projects/check-in-review">Check-in Review</a>
            </div>
          </section>
        }
      </div>
    }
  `,
})
export class ResourcePerformancePage {
  private readonly api = inject(CheckInsApi);

  protected readonly data = signal<CheckInPerformance | null>(null);
  protected readonly project = signal('');
  protected readonly selectedKey = signal<string | null>(null);
  protected readonly error = signal<string | null>(null);

  protected readonly health = HEALTH;
  protected readonly fitLabel = FIT_LABEL;
  protected readonly fitTone = FIT_TONE;
  protected readonly signalLabel = SIGNAL_LABEL;
  protected readonly signalTone = SIGNAL_TONE;
  protected readonly workloadLabel = WORKLOAD_LABEL;
  protected readonly score = score;
  protected readonly bar = bar;
  protected readonly day = dayLabel;
  protected readonly text = signalText;

  protected readonly projects = computed(() => (this.data()?.projects ?? []).filter((p) => !this.project() || p.projectId === this.project()));
  protected readonly rows = computed(() => (this.data()?.people ?? []).filter((r) => !this.project() || r.projectId === this.project()));
  protected readonly selected = computed(() => this.rows().find((r) => this.rowKey(r) === this.selectedKey()) ?? this.rows()[0] ?? null);
  protected readonly attention = computed<readonly Attention[]>(() =>
    this.rows()
      .flatMap((row) => row.signals.map((signal) => ({ key: `${this.rowKey(row)}:${signal}`, row, signal })))
      .slice(0, 6),
  );

  constructor() {
    void this.load();
  }

  protected pickProject(projectId: string): void {
    this.project.set(projectId);
    this.selectedKey.set(null);
  }

  protected pick(row: PerformanceRow): void {
    this.selectedKey.set(this.rowKey(row));
  }

  protected rowKey(row: PerformanceRow | null): string {
    return row ? `${row.employeeId}:${row.projectId}` : '';
  }

  protected pct(row: PerformanceRow): number {
    return Math.round((row.onTime / row.expected) * 100);
  }

  /** How far self-assessment runs ahead of the rating, when it is a signal. */
  protected gap(row: PerformanceRow): string | null {
    return row.signals.includes('PerceptionGap') && row.mood && row.rating ? (row.mood - row.rating).toFixed(1) : null;
  }

  protected hasFit(row: PerformanceRow): boolean {
    return row.weeks.some((week) => !!week.fit);
  }

  protected initials(name: string): string {
    return name
      .split(' ')
      .filter(Boolean)
      .slice(0, 2)
      .map((word) => word[0])
      .join('')
      .toUpperCase();
  }

  private async load(): Promise<void> {
    try {
      this.data.set(await this.api.performance());
    } catch (error) {
      this.error.set(error instanceof ApiError ? error.message : 'Performance could not be loaded.');
    }
  }
}
