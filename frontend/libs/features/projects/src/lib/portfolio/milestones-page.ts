import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ApiError } from '@gggs/core/http';
import { ProjectsApi, isoToday } from '@gggs/shared/delivery';
import type { BillingTrigger, MilestoneStatus } from '@gggs/shared/models';
import { BillingApi } from '@gggs/shared/money';
import { STATE_LABEL, STATE_TONE, day, isTimeBased, money, period } from '../billing/billing-shared';
import {
  BILLING_OPTIONS,
  BILLING_STATES,
  type BillingFilter,
  type MilestoneRow,
  STATUS_OPTIONS,
  type StatusFilter,
  daysBetween,
  filterMilestones,
  joinMilestones,
  matchesBilling,
  matchesStatus,
} from './project-milestones';

const STATUS_LABEL: Record<MilestoneStatus, string> = { Planned: 'Planned', InProgress: 'In progress', Achieved: 'Achieved', Cancelled: 'Cancelled' };
const STATUS_TONE: Record<MilestoneStatus, string> = { Planned: 'idle', InProgress: 'wait', Achieved: 'ok', Cancelled: 'idle' };
const MODEL_SHORT: Record<string, string> = { FixedPrice: 'FP', TimeAndMaterial: 'T&M' };

/**
 * Project Milestones (spec §46): every milestone across the portfolio with its delivery and its billing in one list -
 * what is due, what is late, and what is ready to raise. Everything is loaded once; the filters work in place.
 */
@Component({
  selector: 'gggs-milestones-page',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['../billing/billing-3d.css', '../billing/billing-list.css', '../billing/billing-form.css'],
  styles: `
    .m-bar select { max-width: 10.5rem; }
    .m-progress { display: flex; align-items: center; gap: 0.4rem; font-size: 0.8125rem; }
    .m-progress span { flex: 1; max-width: 3.5rem; height: 0.35rem; border-radius: 999px; background: var(--gggs-color-surface-sunken); box-shadow: var(--s-press); overflow: hidden; }
    .m-progress i { display: block; height: 100%; background: var(--gggs-color-primary); }
    .m-no { color: var(--gggs-color-text-muted); font-variant-numeric: tabular-nums; }
    .m-bill { font-size: 0.72rem; font-weight: 600; color: var(--s-ok); }
    .m-chip { display: inline-block; margin-inline-start: 0.3rem; font-size: 0.66rem; font-weight: 700; padding: 0 0.3rem; border-radius: 0.3rem; border: 1px solid currentColor; }
    .m-chip--fp { color: var(--gggs-color-primary); }
    .m-chip--tm { color: var(--s-warn); }
    .m-none { color: var(--gggs-color-text-muted); }
    .s-table .b-st { font-size: 0.7rem; padding: 0.05rem 0.45rem; }
    button.s-pill { cursor: pointer; font: inherit; font-size: 0.8125rem; }
    button.s-pill[aria-pressed='true'] { border-color: var(--gggs-color-primary); background: var(--gggs-color-surface-sunken); box-shadow: var(--s-press); }
  `,
  template: `
    <div class="s-head">
      <h1>Project Milestones</h1>
      <div class="s-pills" role="group" aria-label="At a glance">
        <button type="button" class="s-pill s-pill--warn" [attr.aria-pressed]="status() === 'overdue'" (click)="toggleStatus('overdue')"><b>{{ count('overdue') }}</b> overdue</button>
        <button type="button" class="s-pill s-pill--info" [attr.aria-pressed]="status() === 'due7'" (click)="toggleStatus('due7')"><b>{{ count('due7') }}</b> due in 7 days</button>
        @if (triggers().length) {
          <button type="button" class="s-pill s-pill--warn" [attr.aria-pressed]="billing() === 'raise'" (click)="toggleBilling('raise')"><b>{{ billingCount('raise') }}</b> to raise</button>
          <button type="button" class="s-pill s-pill--info" [attr.aria-pressed]="billing() === 'progress'" (click)="toggleBilling('progress')"><b>{{ billingCount('progress') }}</b> in billing</button>
        }
        <button type="button" class="s-pill s-pill--ok" [attr.aria-pressed]="billing() === 'billable'" (click)="toggleBilling('billable')"><b>{{ billingCount('billable') }}</b> billable</button>
      </div>
    </div>

    <section class="s-card s-fill">
      <div class="s-bar m-bar">
        <label class="s-search">
          <i class="pi pi-search" aria-hidden="true"></i>
          <input type="search" placeholder="Search milestone, project or customer" aria-label="Search" [value]="search()" (input)="search.set($any($event.target).value)" />
        </label>
        <select aria-label="Status" [value]="status()" (change)="status.set($any($event.target).value)">
          @for (option of statusOptions; track option.key) {
            <option [value]="option.key" [selected]="option.key === status()">{{ option.label }}</option>
          }
        </select>
        <select aria-label="Billing" [value]="billing()" (change)="pickBilling($any($event.target).value)">
          @for (option of billingOptions; track option.key) {
            <option [value]="option.key" [selected]="option.key === billing()">{{ option.label }}</option>
          }
        </select>
        <select aria-label="Customer" [value]="customer()" (change)="pickCustomer($any($event.target).value)">
          <option value="">All customers</option>
          @for (option of customers(); track option.id) {
            <option [value]="option.id" [selected]="option.id === customer()">{{ option.name }}</option>
          }
        </select>
        <select aria-label="Project" [value]="project()" (change)="project.set($any($event.target).value)">
          <option value="">All projects</option>
          @for (option of projects(); track option.id) {
            <option [value]="option.id" [selected]="option.id === project()">{{ option.name }}</option>
          }
        </select>
        <select aria-label="Owner" [value]="owner()" (change)="owner.set($any($event.target).value)">
          <option value="">All</option>
          @for (option of owners(); track option.id) {
            <option [value]="option.id" [selected]="option.id === owner()">{{ option.name }}</option>
          }
        </select>
        @if (filtered()) {
          <button type="button" class="btn btn--ghost btn--sm" (click)="clear()">Clear</button>
        }
      </div>

      <div class="s-scroll">
        @if (error(); as e) {
          <p class="s-empty" role="alert">{{ e }}</p>
        } @else if (!loaded()) {
          <p class="s-empty">Loading…</p>
        } @else if (!shown().length) {
          <p class="s-empty">{{ billing() === 'raise' ? 'Nothing waiting to be raised.' : 'No milestones match.' }}</p>
        } @else {
          <table class="s-table">
            <thead>
              <tr>
                <th scope="col" class="r" style="width: 2.75rem">#</th>
                <th scope="col" style="width: 20%">Milestone</th>
                <th scope="col" style="width: 18%">Project · customer</th>
                <th scope="col" style="width: 10%">Due</th>
                <th scope="col" class="h-xl" style="width: 8%">Progress</th>
                <th scope="col" class="h-lg" style="width: 10%">Owner</th>
                <th scope="col" style="width: 8.5%">Status</th>
                <th scope="col" class="r h-md" style="width: 9%">Amount</th>
                <th scope="col" style="width: 11%">Billing</th>
                <th scope="col" style="width: 5.5rem"><span class="sr-only">Action</span></th>
              </tr>
            </thead>
            <tbody>
              @for (row of shown(); track row.key; let index = $index) {
                <tr class="s-row" tabindex="0" (click)="open(row)" (keydown.enter)="open(row)">
                  <td class="r m-no">{{ index + 1 }}</td>
                  <td>
                    <span class="s-two s-strong" [title]="row.name">{{ row.name }}</span>
                    <span class="s-two">
                      @if (row.isBillable) {
                        <span class="m-bill">Billable</span>
                      }
                      @if (row.trigger; as t) {
                        <span class="m-chip" [class.m-chip--tm]="timeBased(t.billingType)" [class.m-chip--fp]="!timeBased(t.billingType)">{{ model(t.billingType) }}</span>
                        {{ ' ' + (timeBased(t.billingType) ? period(t.periodFrom, t.periodTo) : delivery(row)) }}
                      } @else if (row.requiresAcceptance) {
                        {{ (row.isBillable ? ' · ' : '') + delivery(row) }}
                      }
                    </span>
                  </td>
                  <td>
                    <span class="s-two" [title]="row.projectName">{{ row.projectName }}</span>
                    <span class="s-two">{{ row.customerName ?? 'Internal' }}</span>
                  </td>
                  <td>
                    <span class="s-two">{{ day(row.status === 'Achieved' ? (row.actualDate ?? row.plannedDate) : row.plannedDate) }}</span>
                    @if (row.daysOverdue > 0) {
                      <span class="s-two b-late">{{ row.daysOverdue }} {{ row.daysOverdue === 1 ? 'day' : 'days' }} late</span>
                    } @else if (row.status === 'Planned' || row.status === 'InProgress') {
                      <span class="s-two">{{ inDays(row.plannedDate) }}</span>
                    }
                  </td>
                  <td class="h-xl"><div class="m-progress"><span><i [style.width.%]="row.measuredPercent"></i></span>{{ round(row.measuredPercent) }}%</div></td>
                  <td class="h-lg">{{ row.ownerName ?? '—' }}</td>
                  <td>
                    <span [class]="'b-st b-st--' + (row.daysOverdue > 0 ? 'crit' : statusTone[row.status])">{{ row.daysOverdue > 0 ? 'Late' : statusLabel[row.status] }}</span>
                  </td>
                  <td class="r num h-md">
                    @if (row.trigger; as t) {
                      <span class="s-two">{{ money(t.amount, t.currency) }}</span>
                      @if (t.amountEstimated) {
                        <span class="s-two">so far</span>
                      }
                    } @else {
                      <span class="m-none">—</span>
                    }
                  </td>
                  <td>
                    @if (row.trigger; as t) {
                      <span [class]="'b-st b-st--' + stateTone[t.state]">{{ stateLabel[t.state] }}</span>
                      @if (t.daysLate > 0 && (t.state === 'Ready' || t.state === 'Returned')) {
                        <span class="s-two b-late">{{ t.daysLate }} {{ t.daysLate === 1 ? 'day' : 'days' }} late</span>
                      }
                    } @else {
                      <span class="m-none">—</span>
                    }
                  </td>
                  <td class="r">
                    @if (row.trigger; as t) {
                      <a
                        class="btn btn--sm"
                        [class.btn--primary]="t.canRaise"
                        [routerLink]="['/projects', row.projectId, 'billing', row.key]"
                        (click)="$event.stopPropagation()"
                        >{{ t.canRaise ? (t.state === 'Returned' ? 'Resend' : 'Raise') : 'Open' }}</a
                      >
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
      <div class="s-foot">
        <span>{{ shown().length }} of {{ rows().length }}</span>
        <span>Open a row to see the project's plan. Fixed price is raised once a milestone is delivered and accepted; time and material when its period ends, from approved hours.</span>
      </div>
    </section>
  `,
})
export class MilestonesPage {
  private readonly projectsApi = inject(ProjectsApi);
  private readonly billingApi = inject(BillingApi);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  protected readonly statusOptions = STATUS_OPTIONS;
  protected readonly billingOptions = BILLING_OPTIONS;
  protected readonly statusLabel = STATUS_LABEL;
  protected readonly statusTone = STATUS_TONE;
  protected readonly stateLabel = STATE_LABEL;
  protected readonly stateTone = STATE_TONE;
  protected readonly day = day;
  protected readonly period = period;
  protected readonly money = money;
  protected readonly timeBased = isTimeBased;

  private readonly today = isoToday();

  protected readonly rows = signal<readonly MilestoneRow[]>([]);
  protected readonly triggers = signal<readonly BillingTrigger[]>([]);
  protected readonly loaded = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly status = signal<StatusFilter>('due30');
  protected readonly billing = signal<BillingFilter>('');
  protected readonly search = signal('');
  protected readonly customer = signal('');
  protected readonly project = signal('');
  protected readonly owner = signal('');

  /** The choices come from what is loaded, so every option finds something. */
  protected readonly customers = computed(() => options(this.rows().filter((row) => row.customerKey).map((row) => [row.customerKey!, row.customerName ?? 'Customer'])));
  protected readonly projects = computed(() =>
    options(this.rows().filter((row) => !this.customer() || row.customerKey === this.customer()).map((row) => [row.projectId, row.projectName])),
  );
  protected readonly owners = computed(() => options(this.rows().filter((row) => row.ownerEmployeeId).map((row) => [row.ownerEmployeeId!, row.ownerName ?? 'Someone'])));

  protected readonly shown = computed(() =>
    filterMilestones(
      this.rows(),
      { status: this.status(), billing: this.billing(), customer: this.customer(), project: this.project(), owner: this.owner(), search: this.search() },
      this.today,
    ),
  );
  protected readonly filtered = computed(
    () => !!(this.search() || this.customer() || this.project() || this.owner() || this.billing()) || this.status() !== 'due30',
  );

  constructor() {
    const billing = this.route.snapshot.queryParamMap.get('billing') as BillingFilter | null;
    if (billing && BILLING_OPTIONS.some((option) => option.key === billing)) {
      this.pickBilling(billing);
    }
    void this.load();
  }

  protected count(status: StatusFilter): number {
    return this.rows().filter((row) => matchesStatus(row, status, this.today)).length;
  }

  protected billingCount(billing: BillingFilter): number {
    return this.rows().filter((row) => matchesBilling(row, billing)).length;
  }

  protected toggleStatus(status: StatusFilter): void {
    this.status.set(this.status() === status ? 'due30' : status);
  }

  protected toggleBilling(billing: BillingFilter): void {
    this.pickBilling(this.billing() === billing ? '' : billing);
  }

  /** A billing state looks across every status: a delivered fixed-price milestone is achieved, yet still waiting to be raised. */
  protected pickBilling(billing: BillingFilter): void {
    this.billing.set(billing);
    if (BILLING_STATES[billing]) {
      this.status.set('all');
    } else if (!billing && this.status() === 'all') {
      this.status.set('due30');
    }
  }

  protected pickCustomer(id: string): void {
    this.customer.set(id);
    if (id && this.project() && !this.rows().some((row) => row.projectId === this.project() && row.customerKey === id)) {
      this.project.set('');
    }
  }

  protected clear(): void {
    this.search.set('');
    this.status.set('due30');
    this.billing.set('');
    this.customer.set('');
    this.project.set('');
    this.owner.set('');
  }

  protected open(row: MilestoneRow): void {
    void this.router.navigate(['/projects', row.projectId], { queryParams: { tab: 'plan' } });
  }

  protected model(billingType: string): string {
    return MODEL_SHORT[billingType] ?? billingType;
  }

  protected delivery(row: MilestoneRow): string {
    if (row.status !== 'Achieved') {
      return row.requiresAcceptance ? 'needs customer acceptance' : row.status === 'InProgress' ? 'in delivery' : 'not delivered yet';
    }
    if (row.requiresAcceptance && !row.acceptedOn) {
      return 'waiting for customer acceptance';
    }
    return row.acceptedOn ? `accepted ${day(row.acceptedOn)}` : 'delivered';
  }

  protected inDays(iso: string): string {
    const days = daysBetween(this.today, iso);
    return days === 0 ? 'Today' : days === 1 ? 'Tomorrow' : `In ${days} days`;
  }

  protected round(value: number): number {
    return Math.round(value);
  }

  private async load(): Promise<void> {
    this.error.set(null);
    try {
      // Billing is extra: people who cannot see it still get their milestones.
      const [open, achieved, triggers] = await Promise.all([
        this.projectsApi.portfolioMilestones({ scope: 'allopen' }),
        this.projectsApi.portfolioMilestones({ scope: 'achieved', withinDays: 365 }),
        this.billingApi.triggers().then(
          (list) => list.items,
          () => [] as readonly BillingTrigger[],
        ),
      ]);
      this.triggers.set(triggers);
      this.rows.set(joinMilestones([...open, ...achieved], triggers));
    } catch (error) {
      this.error.set(error instanceof ApiError ? error.message : 'Milestones could not be loaded.');
    } finally {
      this.loaded.set(true);
    }
  }
}

function options(pairs: readonly (readonly [string, string])[]): readonly { id: string; name: string }[] {
  const seen = new Map<string, string>();
  for (const [id, name] of pairs) {
    seen.set(id, name);
  }
  return [...seen].map(([id, name]) => ({ id, name })).sort((first, second) => first.name.localeCompare(second.name));
}
