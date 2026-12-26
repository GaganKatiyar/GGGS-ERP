import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { HasPermissionDirective, PermissionStore } from '@gggs/core/permissions';
import { ProjectsApi, isoToday } from '@gggs/shared/delivery';
import { downloadCsv } from '@gggs/shared/insight';
import type { DeliveryProjectRow, Milestone, ProjectDetail, ProjectItem, ProjectStage } from '@gggs/shared/models';
import { PROJECT_STAGES, STAGE_LABELS } from '@gggs/shared/models';
import { BillingApi } from '@gggs/shared/money';
import { MODEL_LABEL, day, message } from '../billing/billing-shared';
import { ProjectForm } from '../project-form';
import {
  type CustomerGroup,
  type DashboardRow,
  type HealthFilter,
  type MarginFilter,
  type SortKey,
  type StatusFilter,
  buildRows,
  csvRows,
  daysLeft,
  filterRows,
  fte,
  groupByCustomer,
  marginBand,
  sortRows,
} from './project-dashboard';

const HEALTH: Record<string, { label: string; tone: string }> = {
  Red: { label: 'Red', tone: 'crit' },
  Amber: { label: 'Amber', tone: 'ready' },
  Green: { label: 'Green', tone: 'ok' },
  NotAssessed: { label: 'Not assessed', tone: 'idle' },
};
const MODEL_SHORT: Record<string, string> = { FixedPrice: 'FP', TimeAndMaterial: 'T&M' };
const PAGE = 200;

/**
 * Project Dashboard (spec §39, §79): every project in reach with its health, progress, dates and team, and for those
 * who see project financials the FTE and margin, grouped by customer or as one list. Loaded once; filters work in place.
 */
@Component({
  selector: 'gggs-project-dashboard-page',
  imports: [RouterLink, HasPermissionDirective, ProjectForm],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['../billing/billing-3d.css', '../billing/billing-list.css', '../billing/billing-form.css'],
  styles: `
    .p-bar select { max-width: 11rem; }
    .p-mine { display: inline-flex; align-items: center; gap: 0.35rem; font-size: 0.8125rem; white-space: nowrap; }
    .p-gap { flex: 1; }
    .p-no { color: var(--gggs-color-text-muted); font-variant-numeric: tabular-nums; }
    .p-cust td { background: var(--gggs-color-surface-sunken); font-weight: 600; }
    .p-cust td span { font-weight: 400; color: var(--gggs-color-text-muted); }
    .p-chip { display: inline-block; margin-inline-end: 0.3rem; font-size: 0.66rem; font-weight: 700; padding: 0 0.3rem; border-radius: 0.3rem; border: 1px solid currentColor; }
    .p-chip--fp { color: var(--gggs-color-primary); }
    .p-chip--tm { color: var(--s-warn); }
    .p-progress { display: flex; align-items: center; gap: 0.4rem; font-size: 0.8125rem; font-variant-numeric: tabular-nums; }
    .p-progress span { flex: 1; max-width: 4.5rem; height: 0.35rem; border-radius: 999px; background: var(--gggs-color-surface-sunken); box-shadow: var(--s-press); overflow: hidden; }
    .p-progress i { display: block; height: 100%; background: var(--gggs-color-primary); }
    .p-soon { color: var(--s-warn); }
    .p-margin { display: inline-flex; min-width: 2.8rem; justify-content: center; padding: 0.1rem 0.45rem; border-radius: 999px; font-weight: 700; font-size: 0.72rem; color: #fff; }
    .p-margin--high { background: var(--s-ok); }
    .p-margin--mid { background: var(--s-warn); }
    .p-margin--low { background: var(--s-crit); }
    .p-margin--na { background: var(--gggs-color-border-strong); color: var(--gggs-color-text); }
    .p-sort { border: 0; background: none; padding: 0; font: inherit; color: inherit; letter-spacing: inherit; text-transform: inherit; cursor: pointer; }
    .p-sort:hover { color: var(--gggs-color-text); }
    .s-table .b-st { font-size: 0.7rem; padding: 0.05rem 0.45rem; }
    button.s-pill, a.s-pill { cursor: pointer; font: inherit; font-size: 0.8125rem; text-decoration: none; }
    button.s-pill[aria-pressed='true'] { border-color: var(--gggs-color-primary); background: var(--gggs-color-surface-sunken); box-shadow: var(--s-press); }
  `,
  template: `
    <div class="s-head">
      <h1>Project Dashboard</h1>
      <div class="s-pills" role="group" aria-label="At a glance">
        <span class="s-pill"><b>{{ shown().length }}</b> {{ shown().length === 1 ? 'project' : 'projects' }}</span>
        <span class="s-pill"><b>{{ customerCount() }}</b> {{ customerCount() === 1 ? 'customer' : 'customers' }}</span>
        <button type="button" class="s-pill s-pill--warn" [attr.aria-pressed]="health() === 'atrisk'" (click)="health.set(health() === 'atrisk' ? '' : 'atrisk')">
          <b>{{ red() }}</b> red · <b>{{ amber() }}</b> amber
        </button>
        <a class="s-pill s-pill--warn" routerLink="/projects/milestones"><b>{{ lateMilestones() }}</b> overdue milestones</a>
        <span class="s-pill"><b>{{ people() }}</b> people</span>
        @if (finance()) {
          <span class="s-pill s-pill--info"><b>{{ fte(allocated()) }}</b> allocated · <b>{{ fte(billed()) }}</b> billed FTE</span>
        }
      </div>
      <button type="button" class="btn btn--primary" *gggsHasPermission="'project.project.create'" (click)="formOpen.set(true)">New project</button>
    </div>

    <section class="s-card s-fill">
      <div class="s-bar p-bar">
        <label class="s-search">
          <i class="pi pi-search" aria-hidden="true"></i>
          <input type="search" placeholder="Search project, code or customer" aria-label="Search" [value]="search()" (input)="search.set($any($event.target).value)" />
        </label>
        <select aria-label="Customer" [value]="customer()" (change)="customer.set($any($event.target).value)">
          <option value="">All customers</option>
          @for (option of customers(); track option.id) {
            <option [value]="option.id" [selected]="option.id === customer()">{{ option.name }}</option>
          }
        </select>
        <select aria-label="Engagement" [value]="model()" (change)="model.set($any($event.target).value)">
          <option value="">All</option>
          @for (option of models(); track option) {
            <option [value]="option" [selected]="option === model()">{{ modelLabel(option) }}</option>
          }
        </select>
        <select aria-label="Project manager" [value]="manager()" (change)="manager.set($any($event.target).value)">
          <option value="">All</option>
          @for (option of managers(); track option.id) {
            <option [value]="option.id" [selected]="option.id === manager()">{{ option.name }}</option>
          }
        </select>
        <select aria-label="Stage" [value]="stage()" (change)="stage.set($any($event.target).value)">
          <option value="">All</option>
          @for (option of stages; track option) {
            <option [value]="option" [selected]="option === stage()">{{ stageLabels[option] }}</option>
          }
        </select>
        <select aria-label="Health" [value]="health()" (change)="health.set($any($event.target).value)">
          <option value="">All</option>
          <option value="atrisk">Red or amber</option>
          <option value="Red">Red</option>
          <option value="Amber">Amber</option>
          <option value="Green">Green</option>
          <option value="NotAssessed">Not assessed</option>
        </select>
        @if (finance()) {
          <select aria-label="Margin" [value]="margin()" (change)="margin.set($any($event.target).value)">
            <option value="">All</option>
            <option value="high">40% and over</option>
            <option value="mid">20–40%</option>
            <option value="low">Under 20%</option>
            <option value="na">Not yet billed</option>
          </select>
        }
        <select aria-label="Status" [value]="status()" (change)="status.set($any($event.target).value)">
          <option value="open">Open</option>
          <option value="Active">Active</option>
          <option value="OnHold">On hold</option>
          <option value="Completed">Completed</option>
          <option value="Cancelled">Cancelled</option>
          <option value="all">All</option>
        </select>
        <label class="p-mine"><input type="checkbox" [checked]="onlyMine()" (change)="toggleMine()" /> Only mine</label>
        @if (filtered()) {
          <button type="button" class="btn btn--ghost btn--sm" (click)="clear()">Clear</button>
        }
        <span class="p-gap"></span>
        <div class="s-seg" role="group" aria-label="Group by">
          <button type="button" [attr.aria-pressed]="grouped()" (click)="grouped.set(true)">By customer</button>
          <button type="button" [attr.aria-pressed]="!grouped()" (click)="grouped.set(false)">List</button>
        </div>
        <button type="button" class="btn btn--sm" title="Download for Excel (CSV)" aria-label="Download for Excel" [disabled]="!shown().length" (click)="download()">
          <i class="pi pi-download" aria-hidden="true"></i>
        </button>
      </div>

      <div class="s-scroll">
        @if (error(); as e) {
          <p class="s-empty" role="alert">{{ e }}</p>
        } @else if (!loaded()) {
          <p class="s-empty">Loading…</p>
        } @else if (!shown().length) {
          <p class="s-empty">{{ onlyMine() && !filteredBesidesMine() ? 'You are not on any project yet.' : 'No projects match.' }}</p>
        } @else {
          <table class="s-table">
            <thead>
              <tr>
                <th scope="col" class="r" style="width: 3rem">#</th>
                <th scope="col" style="width: 24%"><button type="button" class="p-sort" (click)="sortBy('name')">Project {{ arrow('name') }}</button></th>
                @if (!grouped()) {
                  <th scope="col" class="h-lg" style="width: 14%">Customer</th>
                }
                <th scope="col" class="h-md" style="width: 12%">Manager</th>
                <th scope="col" style="width: 7.5rem">Health</th>
                <th scope="col" class="h-sm" style="width: 9.5rem"><button type="button" class="p-sort" (click)="sortBy('progress')">Progress {{ arrow('progress') }}</button></th>
                <th scope="col" style="width: 14%"><button type="button" class="p-sort" (click)="sortBy('end')">Duration {{ arrow('end') }}</button></th>
                <th scope="col" class="r h-md" style="width: 9%">Team{{ finance() ? ' · FTE' : '' }}</th>
                @if (finance()) {
                  <th scope="col" class="r" style="width: 6rem"><button type="button" class="p-sort" (click)="sortBy('margin')">Margin {{ arrow('margin') }}</button></th>
                }
              </tr>
            </thead>
            <tbody>
              @for (group of groups(); track group.key) {
                @if (grouped()) {
                  <tr class="p-cust">
                    <td [attr.colspan]="span()">
                      {{ group.label }}
                      <span>· {{ group.rows.length }} {{ group.rows.length === 1 ? 'project' : 'projects' }} · {{ group.people }} {{ group.people === 1 ? 'person' : 'people' }}{{ group.lateMilestones ? ' · ' + group.lateMilestones + ' milestones late' : '' }}</span>
                    </td>
                  </tr>
                }
                @for (row of group.rows; track row.id) {
                  <tr class="s-row" tabindex="0" (click)="open(row)" (keydown.enter)="open(row)">
                    <td class="r p-no">{{ numberOf(row) }}</td>
                    <td>
                      <span class="s-two s-strong" [title]="row.name">{{ row.name }}</span>
                      <span class="s-two">
                        @if (short(row.billingType); as chip) {
                          <span class="p-chip" [class.p-chip--tm]="row.billingType === 'TimeAndMaterial'" [class.p-chip--fp]="row.billingType !== 'TimeAndMaterial'">{{ chip }}</span>
                        }
                        {{ row.code }} · {{ stageLabel(row.stage) }}{{ row.status !== 'Active' ? ' · ' + statusLabel(row.status) : '' }}
                      </span>
                    </td>
                    @if (!grouped()) {
                      <td class="h-lg" [title]="row.customerName">{{ row.customerName }}</td>
                    }
                    <td class="h-md">{{ row.managerName ?? '—' }}</td>
                    <td><span [class]="'b-st b-st--' + healthOf(row).tone">{{ healthOf(row).label }}</span></td>
                    <td class="h-sm">
                      <div class="p-progress"><span><i [style.width.%]="row.progress"></i></span>{{ round(row.progress) }}%</div>
                      @if (row.lateMilestones) {
                        <span class="s-two b-late">{{ row.lateMilestones }} {{ row.lateMilestones === 1 ? 'milestone' : 'milestones' }} late</span>
                      }
                    </td>
                    <td>
                      <span class="s-two">{{ row.ongoing ? 'Since ' + day(row.startDate) : day(row.startDate) + ' – ' + day(row.endDate) }}</span>
                      <span class="s-two" [class.p-soon]="soon(row)" [class.b-late]="overdue(row)">{{ remaining(row) }}</span>
                    </td>
                    <td class="r num h-md">
                      <span class="s-two">{{ row.people }} {{ row.people === 1 ? 'person' : 'people' }}</span>
                      @if (row.allocatedFte !== undefined) {
                        <span class="s-two">{{ fte(row.allocatedFte) }} · {{ fte(row.billedFte ?? 0) }} FTE</span>
                      }
                    </td>
                    @if (finance()) {
                      <td class="r"><span [class]="'p-margin p-margin--' + band(row)">{{ row.margin === undefined ? 'NA' : round(row.margin) + '%' }}</span></td>
                    }
                  </tr>
                }
              }
            </tbody>
          </table>
        }
      </div>
      <div class="s-foot">
        <span>{{ shown().length }} of {{ rows().length }}</span>
        <span>{{ finance() ? 'FTE: allocated share · billed share. ' : '' }}Open a row for the project.</span>
      </div>
    </section>

    <gggs-project-form [(visible)]="formOpen" (saved)="created($event)" />
  `,
})
export class ProjectDashboardPage {
  private readonly projectsApi = inject(ProjectsApi);
  private readonly billingApi = inject(BillingApi);
  private readonly router = inject(Router);

  protected readonly stages = PROJECT_STAGES;
  protected readonly stageLabels = STAGE_LABELS;
  protected readonly day = day;
  protected readonly fte = fte;
  /** Staffing FTE and margin are project financials. */
  protected readonly finance = signal(inject(PermissionStore).has('project.financials.view'));
  private readonly today = isoToday();

  protected readonly rows = signal<readonly DashboardRow[]>([]);
  protected readonly loaded = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly formOpen = signal(false);
  protected readonly search = signal('');
  protected readonly customer = signal('');
  protected readonly model = signal('');
  protected readonly manager = signal('');
  protected readonly stage = signal<ProjectStage | ''>('');
  protected readonly health = signal<HealthFilter>('');
  protected readonly margin = signal<MarginFilter>('');
  protected readonly status = signal<StatusFilter>('open');
  protected readonly onlyMine = signal(false);
  protected readonly grouped = signal(true);
  protected readonly sortKey = signal<SortKey>('name');
  protected readonly sortDirection = signal<1 | -1>(1);
  private readonly mine = signal<ReadonlySet<string> | null>(null);

  protected readonly customers = computed(() => options(this.rows().map((row) => [row.customerKey, row.customerName])));
  protected readonly managers = computed(() => options(this.rows().filter((row) => row.managerId).map((row) => [row.managerId!, row.managerName ?? 'Someone'])));
  protected readonly models = computed(() => [...new Set(this.rows().map((row) => row.billingType))].sort());

  protected readonly shown = computed(() =>
    sortRows(
      filterRows(this.rows(), {
        search: this.search(),
        customer: this.customer(),
        model: this.model(),
        manager: this.manager(),
        stage: this.stage(),
        health: this.health(),
        margin: this.finance() ? this.margin() : '',
        status: this.status(),
        mine: this.onlyMine() ? (this.mine() ?? new Set<string>()) : null,
      }),
      this.sortKey(),
      this.sortDirection(),
    ),
  );
  protected readonly groups = computed<readonly CustomerGroup[]>(() =>
    this.grouped() ? groupByCustomer(this.shown()) : [{ key: 'all', label: '', rows: this.shown(), people: 0, lateMilestones: 0 }],
  );
  /** Row numbers follow the order on screen, groups included. */
  private readonly numbers = computed(() => new Map(this.groups().flatMap((group) => group.rows).map((row, index) => [row.id, index + 1])));
  protected readonly span = computed(() => 7 + (this.grouped() ? 0 : 1) + (this.finance() ? 1 : 0));

  protected readonly customerCount = computed(() => new Set(this.shown().map((row) => row.customerKey)).size);
  protected readonly red = computed(() => this.shown().filter((row) => row.health === 'Red').length);
  protected readonly amber = computed(() => this.shown().filter((row) => row.health === 'Amber').length);
  protected readonly lateMilestones = computed(() => this.shown().reduce((sum, row) => sum + row.lateMilestones, 0));
  protected readonly people = computed(() => this.shown().reduce((sum, row) => sum + row.people, 0));
  protected readonly allocated = computed(() => this.shown().reduce((sum, row) => sum + (row.allocatedFte ?? 0), 0));
  protected readonly billed = computed(() => this.shown().reduce((sum, row) => sum + (row.billedFte ?? 0), 0));
  protected readonly filteredBesidesMine = computed(
    () => !!(this.search() || this.customer() || this.model() || this.manager() || this.stage() || this.health() || this.margin()) || this.status() !== 'open',
  );
  protected readonly filtered = computed(() => this.filteredBesidesMine() || this.onlyMine());

  constructor() {
    void this.load();
  }

  protected sortBy(key: SortKey): void {
    if (this.sortKey() === key) {
      this.sortDirection.set(this.sortDirection() === 1 ? -1 : 1);
    } else {
      this.sortKey.set(key);
      this.sortDirection.set(key === 'name' || key === 'end' ? 1 : -1);
    }
  }

  protected arrow(key: SortKey): string {
    return this.sortKey() === key ? (this.sortDirection() === 1 ? '↑' : '↓') : '';
  }

  protected async toggleMine(): Promise<void> {
    this.onlyMine.set(!this.onlyMine());
    if (this.onlyMine() && !this.mine()) {
      try {
        const mine = await this.allProjects({ mine: true });
        this.mine.set(new Set(mine.map((project) => project.id)));
      } catch {
        this.mine.set(new Set());
      }
    }
  }

  protected clear(): void {
    this.search.set('');
    this.customer.set('');
    this.model.set('');
    this.manager.set('');
    this.stage.set('');
    this.health.set('');
    this.margin.set('');
    this.status.set('open');
    this.onlyMine.set(false);
  }

  protected download(): void {
    downloadCsv(`projects-${this.today}.csv`, csvRows(this.shown(), this.finance()));
  }

  protected open(row: DashboardRow): void {
    void this.router.navigate(['/projects', row.id]);
  }

  protected created(detail: ProjectDetail): void {
    void this.router.navigate(['/projects', detail.project.id]);
  }

  protected numberOf(row: DashboardRow): number {
    return this.numbers().get(row.id) ?? 0;
  }

  protected healthOf(row: DashboardRow): { label: string; tone: string } {
    return HEALTH[row.health] ?? HEALTH['NotAssessed'];
  }

  protected band(row: DashboardRow): string {
    return marginBand(row.margin);
  }

  protected short(billingType: string): string {
    return MODEL_SHORT[billingType] ?? '';
  }

  protected modelLabel(billingType: string): string {
    return MODEL_LABEL[billingType] ?? billingType.replace(/([a-z])([A-Z])/g, '$1 $2');
  }

  protected stageLabel(stage: ProjectStage): string {
    return STAGE_LABELS[stage] ?? stage;
  }

  protected statusLabel(status: string): string {
    return status === 'OnHold' ? 'On hold' : status;
  }

  protected remaining(row: DashboardRow): string {
    if (row.status === 'Completed' || row.status === 'Cancelled') {
      return row.status;
    }
    if (row.ongoing) {
      return 'Default project, ongoing';
    }
    const days = daysLeft(row.endDate, this.today);
    return days < 0 ? `${-days} ${days === -1 ? 'day' : 'days'} past end` : days === 0 ? 'Ends today' : days <= 45 ? `Ends in ${days} ${days === 1 ? 'day' : 'days'}` : `${days} days left`;
  }

  protected soon(row: DashboardRow): boolean {
    const days = daysLeft(row.endDate, this.today);
    return row.status !== 'Completed' && row.status !== 'Cancelled' && days >= 0 && days <= 45;
  }

  protected overdue(row: DashboardRow): boolean {
    return row.status !== 'Completed' && row.status !== 'Cancelled' && daysLeft(row.endDate, this.today) < 0;
  }

  protected round(value: number): number {
    return Math.round(value);
  }

  /** Every project in reach, page by page. */
  private async allProjects(query: { mine?: boolean } = {}): Promise<readonly ProjectItem[]> {
    const items: ProjectItem[] = [];
    for (let page = 1; page <= 25; page++) {
      const result = await this.projectsApi.list({ ...query, includeClosed: true, includeMyDefault: true, page, pageSize: PAGE });
      items.push(...result.items);
      if ((result.totalCount !== undefined && items.length >= result.totalCount) || result.items.length < PAGE) {
        break;
      }
    }
    return items;
  }

  private async load(): Promise<void> {
    this.error.set(null);
    try {
      // Financials and late milestones add to the list; without them it still shows.
      const [projects, finance, overdue] = await Promise.all([
        this.allProjects(),
        this.finance() ? this.billingApi.deliveryDashboard().then((data) => data.projects, () => null as readonly DeliveryProjectRow[] | null) : Promise.resolve(null),
        this.projectsApi.portfolioMilestones({ overdueOnly: true }).catch(() => [] as readonly Milestone[]),
      ]);
      this.rows.set(buildRows(projects, finance, overdue));
    } catch (error) {
      this.error.set(message(error, 'Projects could not be loaded.'));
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
