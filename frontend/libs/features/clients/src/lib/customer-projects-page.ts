import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { ClientsApi, ProjectsApi, addDaysIso, isoToday } from '@gggs/shared/delivery';
import { MasterDataApi } from '@gggs/shared/master-data';
import type { ClientItem, LookupValue, ProjectItem, ProjectStatus } from '@gggs/shared/models';
import { BILLING_MODEL_LABELS, LOOKUP_LISTS } from '@gggs/shared/models';
import { Skeleton } from '@gggs/shared/ui';
import { initials, message } from './customer-shared';
import { ProjectPanel } from './project-panel';

const STATUS_LABEL: Readonly<Record<ProjectStatus, string>> = { Active: 'Active', OnHold: 'On hold', Completed: 'Completed', Cancelled: 'Cancelled' };
type Quick = '' | 'ending' | 'late';
type SortKey = 'name' | 'customer' | 'division' | 'category' | 'pricing' | 'end' | 'manager' | 'status';
const DENSITY_KEY = 'gggs.customer-projects.density';

/** Customers' projects: what each is, how it is classified and priced, and who delivers it. */
@Component({
  selector: 'gggs-customer-projects-page',
  imports: [RouterLink, Skeleton, ProjectPanel],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./customers.css', './dense-list.css'],
  template: `
    <div class="dl-head">
      <h1>Projects</h1>
      <div class="dl-pills" role="group" aria-label="Summary">
        <button type="button" class="dl-pill dl-pill--ok" [attr.aria-pressed]="!quick()" (click)="setQuick('')"><b>{{ stats().active }}</b> active</button>
        <button type="button" class="dl-pill" disabled><b>{{ stats().customers }}</b> customers</button>
        <button type="button" class="dl-pill" [class.dl-pill--warn]="stats().ending > 0" [attr.aria-pressed]="quick() === 'ending'" (click)="setQuick('ending')"><b>{{ stats().ending }}</b> ending in 30 days</button>
        <button type="button" class="dl-pill" [class.dl-pill--crit]="stats().late > 0" [attr.aria-pressed]="quick() === 'late'" (click)="setQuick('late')"><b>{{ stats().late }}</b> past end date</button>
      </div>
      @if (canBook) {
        <a class="btn btn--primary dl-add" routerLink="/sales/bookings/new" title="Customer projects are created when a sales booking is approved"><i class="pi pi-plus" aria-hidden="true"></i> Add booking</a>
      }
    </div>

    <section class="dl-card" aria-label="Projects">
      <div class="dl-bar">
        <label class="dl-search"><i class="pi pi-search" aria-hidden="true"></i><input type="search" placeholder="Search project, code or customer" aria-label="Search projects" [value]="search()" (input)="search.set($any($event.target).value)" /></label>
        <select aria-label="Customer" [value]="customer()" (change)="customer.set($any($event.target).value)">
          <option value="">All</option>
          @for (option of customers(); track option.id) {
            <option [value]="option.id" [selected]="option.id === customer()">{{ option.name }}</option>
          }
        </select>
        <select aria-label="Category" [value]="category()" (change)="category.set($any($event.target).value)">
          <option value="">All</option>
          @for (option of categories(); track option.code) {
            <option [value]="option.code" [selected]="option.code === category()">{{ option.label }}</option>
          }
        </select>
        <select aria-label="Delivery manager" [value]="manager()" (change)="manager.set($any($event.target).value)">
          <option value="">All</option>
          @for (option of managers(); track option.id) {
            <option [value]="option.id" [selected]="option.id === manager()">{{ option.name }}</option>
          }
        </select>
        <select aria-label="Status" [value]="status()" (change)="status.set($any($event.target).value)">
          <option value="">All</option>
          <option value="Active">Active</option>
          <option value="OnHold">On hold</option>
          <option value="Completed">Completed</option>
          <option value="Cancelled">Cancelled</option>
        </select>
        <span class="dl-sep" aria-hidden="true"></span>
        <div class="dl-seg" role="group" aria-label="Row density">
          <button type="button" [attr.aria-pressed]="!compact()" (click)="setDensity(false)">Comfortable</button>
          <button type="button" [attr.aria-pressed]="compact()" (click)="setDensity(true)">Compact</button>
        </div>
        <button type="button" class="dl-icon" title="Export to Excel (CSV)" aria-label="Export" (click)="exportCsv()"><i class="pi pi-download" aria-hidden="true"></i></button>
      </div>

      @if (chips().length) {
        <div class="dl-chips">
          @for (chip of chips(); track chip.key) {
            <span class="dl-chip">{{ chip.label }}<button type="button" [attr.aria-label]="'Remove ' + chip.label" (click)="clear(chip.key)">×</button></span>
          }
          <button type="button" class="dl-clear" (click)="clear('all')">Clear all</button>
        </div>
      }

      <div class="dl-scroll">
        @if (loaded()) {
          <table class="dl-table" [class.dl-compact]="compact()">
            <colgroup>
              <col style="width: 19%" /><col style="width: 13%" /><col class="c-div" style="width: 12%" /><col class="c-off" style="width: 11%" /><col class="c-cat" style="width: 9%" />
              <col class="c-pri" style="width: 8%" /><col style="width: 15%" /><col class="c-dm" style="width: 11%" /><col style="width: 7%" /><col style="width: 3.5rem" />
            </colgroup>
            <thead>
              <tr>
                <th [attr.aria-sort]="ariaSort('name')"><button type="button" (click)="sortBy('name')">Project {{ arrow('name') }}</button></th>
                <th [attr.aria-sort]="ariaSort('customer')"><button type="button" (click)="sortBy('customer')">Customer {{ arrow('customer') }}</button></th>
                <th class="c-div" [attr.aria-sort]="ariaSort('division')"><button type="button" (click)="sortBy('division')">Division · department {{ arrow('division') }}</button></th>
                <th class="c-off">Offering</th>
                <th class="c-cat" [attr.aria-sort]="ariaSort('category')"><button type="button" (click)="sortBy('category')">Category {{ arrow('category') }}</button></th>
                <th class="c-pri" [attr.aria-sort]="ariaSort('pricing')"><button type="button" (click)="sortBy('pricing')">Pricing {{ arrow('pricing') }}</button></th>
                <th [attr.aria-sort]="ariaSort('end')"><button type="button" (click)="sortBy('end')">Timeline {{ arrow('end') }}</button></th>
                <th class="c-dm" [attr.aria-sort]="ariaSort('manager')"><button type="button" (click)="sortBy('manager')">Delivery manager {{ arrow('manager') }}</button></th>
                <th [attr.aria-sort]="ariaSort('status')"><button type="button" (click)="sortBy('status')">Status {{ arrow('status') }}</button></th>
                <th><span class="sr-only">Actions</span></th>
              </tr>
            </thead>
            <tbody>
              @for (project of shown(); track project.id) {
                <tr (click)="edit(project)">
                  <td [title]="project.name"><div class="dl-row"><a class="dl-name" [routerLink]="['/projects', project.id]" (click)="$event.stopPropagation()">{{ project.name }}</a><span class="dl-muted">{{ project.code }}</span></div></td>
                  <td [title]="project.clientName ?? ''">{{ project.clientName ?? '—' }}</td>
                  <td class="c-div" [title]="unit(project)">{{ project.businessUnitName ?? '—' }}@if (project.departmentName) {<span class="dl-muted"> · {{ project.departmentName }}</span>}</td>
                  <td class="c-off" [title]="offeringText(project)">
                    @if (project.offeringCodes?.length) {
                      <div class="dl-row"><span class="dl-tag">{{ short(label(offerings(), project.offeringCodes![0])) }}</span>@if (project.offeringCodes!.length > 1) {<span class="dl-muted">+{{ project.offeringCodes!.length - 1 }}</span>}</div>
                    } @else {
                      <span class="dl-muted">—</span>
                    }
                  </td>
                  <td class="c-cat" [title]="label(categories(), project.category)">{{ label(categories(), project.category) }}</td>
                  <td class="c-pri dl-muted">{{ pricing[project.billingType] }}</td>
                  <td>
                    <div class="dl-time">
                      <span>{{ day(project.startDate) }} → {{ day(project.endDate) }}
                        @if (isLate(project)) {<span class="dl-late"> {{ -daysLeft(project) }}d late</span>} @else if (isEnding(project)) {<span class="dl-soon"> {{ daysLeft(project) }}d left</span>}
                      </span>
                      <div class="dl-track" [class.dl-track--crit]="isLate(project)" [class.dl-track--warn]="isEnding(project)"><i [style.width.%]="elapsed(project)"></i></div>
                    </div>
                  </td>
                  <td class="c-dm">
                    @if (project.deliveryManagerName) {
                      <span class="cu-people"><span class="cu-av">{{ initials(project.deliveryManagerName) }}</span><span style="overflow: hidden; text-overflow: ellipsis">{{ project.deliveryManagerName }}</span></span>
                    } @else {
                      <span class="dl-muted">—</span>
                    }
                  </td>
                  <td><span class="cu-dot" [class.cu-dot--ok]="project.status === 'Active'" [class.cu-dot--warn]="project.status === 'OnHold'">{{ statusLabel[project.status] }}</span></td>
                  <td>
                    <span class="dl-acts">
                      @if (canManage) {
                        <button type="button" [attr.aria-label]="'Edit ' + project.name" (click)="$event.stopPropagation(); edit(project)"><i class="pi pi-pencil" aria-hidden="true"></i></button>
                      }
                      <button type="button" [attr.aria-label]="'Open ' + project.name" (click)="$event.stopPropagation(); open(project)"><i class="pi pi-external-link" aria-hidden="true"></i></button>
                    </span>
                  </td>
                </tr>
              } @empty {
                <tr><td colspan="10" class="dl-empty">No projects match these filters.</td></tr>
              }
            </tbody>
          </table>
        } @else {
          <div style="padding: 1rem"><gggs-skeleton [lines]="8" /></div>
        }
      </div>
      <div class="dl-foot">
        <span>{{ shown().length }} of {{ customerProjects().length }} projects</span>
        <span>Click a row to edit; click the name to open the project.</span>
      </div>
    </section>
    @if (error()) {
      <p class="alert alert--danger" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i><span>{{ error() }}</span></p>
    }

    <gggs-project-panel [(visible)]="panelOpen" [project]="editing()" [customers]="pickable()" (saved)="load()" />
  `,
})
export class CustomerProjectsPage {
  private readonly api = inject(ProjectsApi);
  private readonly clients = inject(ClientsApi);
  private readonly masterData = inject(MasterDataApi);
  private readonly router = inject(Router);

  private readonly permissions = inject(PermissionStore);
  protected readonly canManage = this.permissions.has('project.project.manage') || this.permissions.has('project.project.create');
  /** Customer projects come from approved sales bookings, so the screen offers a booking instead of a blank project. */
  protected readonly canBook = this.permissions.has('sales.booking.create');
  protected readonly initials = initials;
  protected readonly pricing = BILLING_MODEL_LABELS;
  protected readonly statusLabel = STATUS_LABEL;
  protected readonly projects = signal<readonly ProjectItem[]>([]);
  protected readonly customers = signal<readonly ClientItem[]>([]);
  protected readonly categories = signal<readonly LookupValue[]>([]);
  protected readonly offerings = signal<readonly LookupValue[]>([]);
  protected readonly loaded = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly search = signal('');
  protected readonly customer = signal('');
  protected readonly category = signal('');
  protected readonly manager = signal('');
  protected readonly status = signal<ProjectStatus | ''>('Active');
  protected readonly quick = signal<Quick>('');
  protected readonly sortKey = signal<SortKey>('end');
  protected readonly sortDir = signal<1 | -1>(1);
  protected readonly compact = signal(readDensity());
  protected readonly panelOpen = signal(false);
  protected readonly editing = signal<ProjectItem | null>(null);
  private readonly today = isoToday();
  private readonly in30 = addDaysIso(this.today, 30);

  /** Only projects with a customer belong here; internal work lives in the Projects module. */
  protected readonly customerProjects = computed(() => this.projects().filter((project) => !!project.clientId));
  protected readonly pickable = computed(() => this.customers().filter((row) => row.status !== 'Inactive' || row.id === this.editing()?.clientId));
  protected readonly managers = computed(() => {
    const seen = new Map<string, string>();
    for (const project of this.customerProjects()) {
      if (project.deliveryManagerEmployeeId && project.deliveryManagerName) {
        seen.set(project.deliveryManagerEmployeeId, project.deliveryManagerName);
      }
    }

    return [...seen].map(([id, name]) => ({ id, name })).sort((a, b) => a.name.localeCompare(b.name));
  });

  protected readonly shown = computed(() => {
    const term = this.search().trim().toLowerCase();
    const quick = this.quick();
    const rows = this.customerProjects().filter(
      (project) =>
        (!term || `${project.name} ${project.code} ${project.clientName ?? ''}`.toLowerCase().includes(term)) &&
        (!this.customer() || project.clientId === this.customer()) &&
        (!this.category() || project.category === this.category()) &&
        (!this.manager() || project.deliveryManagerEmployeeId === this.manager()) &&
        (!this.status() || project.status === this.status()) &&
        (quick !== 'ending' || this.isEnding(project)) &&
        (quick !== 'late' || this.isLate(project)),
    );
    const key = this.sortKey();
    const dir = this.sortDir();
    return [...rows].sort((a, b) => sortValue(a, key).localeCompare(sortValue(b, key)) * dir);
  });

  protected readonly stats = computed(() => {
    const active = this.customerProjects().filter((project) => project.status === 'Active');
    return {
      active: active.length,
      customers: new Set(active.map((project) => project.clientId)).size,
      ending: active.filter((project) => this.isEnding(project)).length,
      late: active.filter((project) => this.isLate(project)).length,
    };
  });

  protected readonly chips = computed(() => {
    const chips: { key: string; label: string }[] = [];
    const customer = this.customers().find((row) => row.id === this.customer());
    if (customer) {
      chips.push({ key: 'customer', label: customer.name });
    }

    if (this.category()) {
      chips.push({ key: 'category', label: this.label(this.categories(), this.category()) });
    }

    const manager = this.managers().find((row) => row.id === this.manager());
    if (manager) {
      chips.push({ key: 'manager', label: manager.name });
    }

    // Active is where the screen starts, so it is not called out as a filter.
    if (this.status() !== 'Active') {
      chips.push({ key: 'status', label: this.status() ? STATUS_LABEL[this.status() as ProjectStatus] : 'Any status' });
    }

    if (this.quick()) {
      chips.push({ key: 'quick', label: this.quick() === 'ending' ? 'Ending in 30 days' : 'Past end date' });
    }

    return chips;
  });

  constructor() {
    void this.load();
    const settle = <T>(promise: Promise<T>, apply: (value: T) => void) => void promise.then(apply, () => undefined);
    settle(this.clients.list({ pageSize: 200, sort: 'name' }), (page) => this.customers.set(page.items));
    settle(this.masterData.values(LOOKUP_LISTS.projectCategory), (rows) => this.categories.set(rows));
    settle(this.masterData.values(LOOKUP_LISTS.projectOffering), (rows) => this.offerings.set(rows));
  }

  protected label(values: readonly LookupValue[], code: string | null | undefined): string {
    return code ? (values.find((value) => value.code === code)?.label ?? code) : '—';
  }

  /** "Industry - Retail" reads as "Retail" in the narrow column; the full name is in the tooltip. */
  protected short(text: string): string {
    return text.replace(/^.*? - /, '');
  }

  protected offeringText(project: ProjectItem): string {
    return (project.offeringCodes ?? []).map((code) => this.label(this.offerings(), code)).join(', ');
  }

  protected unit(project: ProjectItem): string {
    return [project.businessUnitName, project.departmentName].filter(Boolean).join(' · ');
  }

  protected day(iso: string): string {
    const [year, month, date] = iso.split('-').map(Number);
    return new Date(year!, month! - 1, date!).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: '2-digit' });
  }

  protected daysLeft(project: ProjectItem): number {
    return Math.round((Date.parse(project.endDate) - Date.parse(this.today)) / 86_400_000);
  }

  protected isLate(project: ProjectItem): boolean {
    return project.status === 'Active' && project.endDate < this.today;
  }

  protected isEnding(project: ProjectItem): boolean {
    return project.status === 'Active' && project.endDate >= this.today && project.endDate <= this.in30;
  }

  protected elapsed(project: ProjectItem): number {
    const start = Date.parse(project.startDate);
    const total = Date.parse(project.endDate) - start;
    return total <= 0 ? 100 : Math.max(0, Math.min(100, Math.round(((Date.parse(this.today) - start) / total) * 100)));
  }

  protected setQuick(quick: Quick): void {
    this.quick.set(this.quick() === quick ? '' : quick);
    if (quick) {
      this.status.set('Active');
    }
  }

  protected clear(key: string): void {
    const all = key === 'all';
    if (all || key === 'customer') this.customer.set('');
    if (all || key === 'category') this.category.set('');
    if (all || key === 'manager') this.manager.set('');
    if (all || key === 'status') this.status.set('Active');
    if (all || key === 'quick') this.quick.set('');
  }

  protected sortBy(key: SortKey): void {
    this.sortDir.set(this.sortKey() === key ? (this.sortDir() === 1 ? -1 : 1) : 1);
    this.sortKey.set(key);
  }

  protected arrow(key: SortKey): string {
    return this.sortKey() === key ? (this.sortDir() === 1 ? '↑' : '↓') : '';
  }

  protected ariaSort(key: SortKey): string | null {
    return this.sortKey() === key ? (this.sortDir() === 1 ? 'ascending' : 'descending') : null;
  }

  protected setDensity(compact: boolean): void {
    this.compact.set(compact);
    try {
      localStorage.setItem(DENSITY_KEY, compact ? 'compact' : 'comfortable');
    } catch {
      // Remembering the choice is a convenience; private windows may refuse it.
    }
  }

  protected edit(project: ProjectItem | null): void {
    if (!this.canManage) {
      if (project) {
        this.open(project);
      }

      return;
    }

    this.editing.set(project);
    this.panelOpen.set(true);
  }

  protected open(project: ProjectItem): void {
    void this.router.navigate(['/projects', project.id]);
  }

  /** The rows on screen, as a CSV that Excel opens. */
  protected exportCsv(): void {
    const cell = (value: string | number | null | undefined) => `"${String(value ?? '').replace(/"/g, '""')}"`;
    const header = ['Project', 'Code', 'Customer', 'Division', 'Department', 'Offering', 'Category', 'Pricing', 'Start', 'End', 'Delivery manager', 'Status'];
    const lines = this.shown().map((project) =>
      [
        project.name, project.code, project.clientName, project.businessUnitName, project.departmentName, this.offeringText(project),
        this.label(this.categories(), project.category), this.pricing[project.billingType], project.startDate, project.endDate,
        project.deliveryManagerName, STATUS_LABEL[project.status],
      ].map(cell).join(','),
    );
    const blob = new Blob(['﻿' + [header.map(cell).join(','), ...lines].join('\r\n')], { type: 'text/csv;charset=utf-8' });
    const link = document.createElement('a');
    link.href = URL.createObjectURL(blob);
    link.download = 'customer-projects.csv';
    link.click();
    URL.revokeObjectURL(link.href);
  }

  protected async load(): Promise<void> {
    try {
      this.projects.set((await this.api.list({ includeClosed: true, pageSize: 200, sort: 'name' })).items);
    } catch (error) {
      this.error.set(message(error, 'Projects could not be loaded.'));
    } finally {
      this.loaded.set(true);
    }
  }
}

function readDensity(): boolean {
  try {
    return localStorage.getItem(DENSITY_KEY) !== 'comfortable';
  } catch {
    return true;
  }
}

function sortValue(project: ProjectItem, key: SortKey): string {
  switch (key) {
    case 'name':
      return project.name.toLowerCase();
    case 'customer':
      return (project.clientName ?? '').toLowerCase();
    case 'division':
      return `${project.businessUnitName ?? ''} ${project.departmentName ?? ''}`.toLowerCase();
    case 'category':
      return project.category ?? '';
    case 'pricing':
      return project.billingType;
    case 'end':
      return project.endDate;
    case 'manager':
      return (project.deliveryManagerName ?? '').toLowerCase();
    case 'status':
      return project.status;
  }
}
