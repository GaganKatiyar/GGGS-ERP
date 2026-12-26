import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { ClientsApi, ProjectsApi } from '@gggs/shared/delivery';
import { MasterDataApi } from '@gggs/shared/master-data';
import type { BillingCompanyItem, ClientItem, ClientStatus, CustomerBilling, LookupValue, PagedResult, PartnerItem } from '@gggs/shared/models';
import { LOOKUP_LISTS } from '@gggs/shared/models';
import { Skeleton } from '@gggs/shared/ui';
import { CustomerPanel } from './customer-panel';
import { initials, message, shortDate } from './customer-shared';

type SortKey = 'name' | 'status';
const DENSITY_KEY = 'gggs.customers.density';

/** Customers: who we deliver for, how they are billed, and who looks after them. */
@Component({
  selector: 'gggs-clients-page',
  imports: [RouterLink, Skeleton, CustomerPanel],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./customers.css', './dense-list.css'],
  template: `
    <div class="dl-head">
      <h1>Customers</h1>
      <div class="dl-pills" role="group" aria-label="Summary">
        <button type="button" class="dl-pill dl-pill--ok" [attr.aria-pressed]="!noContact() && status() === 'Active' && !billing()" (click)="showActive()"><b>{{ stats().active }}</b> active</button>
        <button type="button" class="dl-pill" [attr.aria-pressed]="billing() === 'Partner'" (click)="toggleB2b()"><b>{{ stats().b2b }}</b> billed through a partner</button>
        <button type="button" class="dl-pill" disabled><b>{{ stats().geographies }}</b> geographies</button>
        <button type="button" class="dl-pill" [class.dl-pill--warn]="stats().noContact > 0" [attr.aria-pressed]="noContact()" (click)="toggleNoContact()"><b>{{ stats().noContact }}</b> without a delivery contact</button>
      </div>
      <a class="btn dl-add" routerLink="partners"><i class="pi pi-link" aria-hidden="true"></i> Partners</a>
      @if (canManage) {
        <button type="button" class="btn btn--primary" (click)="edit(null)"><i class="pi pi-plus" aria-hidden="true"></i> Add customer</button>
      }
    </div>

    <section class="dl-card" aria-label="Customers">
      <div class="dl-bar">
        <label class="dl-search"><i class="pi pi-search" aria-hidden="true"></i><input type="search" placeholder="Search name, code or city" aria-label="Search customers" [value]="search()" (input)="onSearch($any($event.target).value)" /></label>
        <select aria-label="Geography" [value]="geography()" (change)="set(geography, $any($event.target).value)">
          <option value="">All</option>
          @for (option of geographies(); track option.code) {
            <option [value]="option.code" [selected]="option.code === geography()">{{ option.label }}</option>
          }
        </select>
        <select aria-label="Domain" [value]="domain()" (change)="set(domain, $any($event.target).value)">
          <option value="">All</option>
          @for (option of domains(); track option.code) {
            <option [value]="option.code" [selected]="option.code === domain()">{{ option.label }}</option>
          }
        </select>
        <select aria-label="Type" [value]="billing()" (change)="set(billing, $any($event.target).value)">
          <option value="">Direct or B2B</option>
          <option value="Direct">Direct</option>
          <option value="Partner">B2B</option>
        </select>
        <select aria-label="Status" [value]="status()" (change)="set(status, $any($event.target).value)">
          <option value="">All</option>
          <option value="Prospect">Prospect</option>
          <option value="Active">Active</option>
          <option value="Inactive">Inactive</option>
        </select>
        <button type="button" class="btn btn--sm" [attr.aria-expanded]="moreOpen()" (click)="moreOpen.set(!moreOpen())"><i class="pi pi-sliders-h" aria-hidden="true"></i> More</button>
        <span class="dl-sep" aria-hidden="true"></span>
        <div class="dl-seg" role="group" aria-label="Row density">
          <button type="button" [attr.aria-pressed]="!compact()" (click)="setDensity(false)">Comfortable</button>
          <button type="button" [attr.aria-pressed]="compact()" (click)="setDensity(true)">Compact</button>
        </div>
        <button type="button" class="dl-icon" title="Export to Excel (CSV)" aria-label="Export" [disabled]="exporting()" (click)="exportCsv()"><i class="pi pi-download" aria-hidden="true"></i></button>
        @if (moreOpen()) {
          <div class="dl-more">
            <select aria-label="Billing company" [value]="company()" (change)="set(company, $any($event.target).value)">
              <option value="">All</option>
              @for (option of companies(); track option.id) {
                <option [value]="option.id" [selected]="option.id === company()">{{ option.name }}</option>
              }
            </select>
            <select aria-label="Partner" [value]="partner()" (change)="set(partner, $any($event.target).value)">
              <option value="">All</option>
              @for (option of partners(); track option.id) {
                <option [value]="option.id" [selected]="option.id === partner()">{{ option.name }}</option>
              }
            </select>
          </div>
        }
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
        @if (result() || noContact()) {
          <table class="dl-table" [class.dl-compact]="compact()">
            <colgroup>
              <col style="width: 21%" /><col class="c-pri" style="width: 9%" /><col class="c-off" style="width: 14%" /><col style="width: 18%" />
              <col class="c-dm" style="width: 12%" /><col class="c-div" style="width: 10%" /><col style="width: 8%" /><col style="width: 10%" /><col style="width: 3.5rem" />
            </colgroup>
            <thead>
              <tr>
                <th [attr.aria-sort]="ariaSort('name')"><button type="button" (click)="sortBy('name')">Customer {{ arrow('name') }}</button></th>
                <th class="c-pri">Since</th>
                <th class="c-off">Geography</th>
                <th>Billing</th>
                <th class="c-dm">Account manager</th>
                <th class="c-div">Domain</th>
                <th class="dl-num">Projects</th>
                <th [attr.aria-sort]="ariaSort('status')"><button type="button" (click)="sortBy('status')">Status {{ arrow('status') }}</button></th>
                <th><span class="sr-only">Actions</span></th>
              </tr>
            </thead>
            <tbody>
              @for (row of rows(); track row.id) {
                <tr (click)="edit(row.id)">
                  <td [title]="row.name"><div class="dl-row"><a class="dl-name" [routerLink]="['/clients', row.id]" (click)="$event.stopPropagation()">{{ row.name }}</a><span class="dl-muted">{{ row.code }}</span></div></td>
                  <td class="c-pri dl-muted">{{ since(row.customerSince) }}</td>
                  <td class="c-off" [title]="place(row)">{{ row.geographyName ?? '—' }}@if (place(row)) {<span class="dl-muted"> · {{ place(row) }}</span>}</td>
                  <td [title]="terms(row)">
                    @if (row.billing === 'Partner') {
                      <span class="cu-chip cu-chip--acc">B2B</span> {{ row.partnerName }}
                    } @else {
                      <span class="cu-chip">Direct</span>
                    }
                    <span class="dl-muted"> {{ terms(row) }}</span>
                  </td>
                  <td class="c-dm">
                    @if (row.accountManagerName) {
                      <span class="cu-people"><span class="cu-av">{{ initials(row.accountManagerName) }}</span><span style="overflow: hidden; text-overflow: ellipsis">{{ row.accountManagerName }}</span></span>
                    } @else {
                      <span class="dl-muted">—</span>
                    }
                  </td>
                  <td class="c-div" [title]="domainText(row)">{{ row.industryName ?? '—' }}@if (row.subDomainName) {<span class="dl-muted"> · {{ row.subDomainName }}</span>}</td>
                  <td class="dl-num">{{ projects().get(row.id) ?? 0 }}</td>
                  <td>
                    <span class="cu-dot" [class.cu-dot--ok]="row.status === 'Active'" [class.cu-dot--info]="row.status === 'Prospect'">{{ row.status }}</span>
                    @if (row.status === 'Active' && !row.hasDeliveryContact) {
                      <i class="pi pi-exclamation-triangle cu-warn" style="margin-inline-start: 0.35rem; font-size: 0.75rem" title="No delivery contact" aria-label="No delivery contact"></i>
                    }
                  </td>
                  <td>
                    <span class="dl-acts">
                      @if (canManage) {
                        <button type="button" [attr.aria-label]="'Edit ' + row.name" (click)="$event.stopPropagation(); edit(row.id)"><i class="pi pi-pencil" aria-hidden="true"></i></button>
                      }
                      <button type="button" [attr.aria-label]="'Open ' + row.name" (click)="$event.stopPropagation(); open(row.id)"><i class="pi pi-external-link" aria-hidden="true"></i></button>
                    </span>
                  </td>
                </tr>
              } @empty {
                <tr><td colspan="9" class="dl-empty">No customers match these filters.</td></tr>
              }
            </tbody>
          </table>
        } @else {
          <div style="padding: 1rem"><gggs-skeleton [lines]="8" /></div>
        }
      </div>
      <div class="dl-foot">
        <span>{{ range() }}</span>
        @if (!noContact()) {
          <div class="dl-pager">
            <button type="button" aria-label="Previous page" [disabled]="page() <= 1 || loading()" (click)="goTo(page() - 1)">‹</button>
            <span>Page {{ page() }} of {{ pages() }}</span>
            <button type="button" aria-label="Next page" [disabled]="page() >= pages() || loading()" (click)="goTo(page() + 1)">›</button>
            <select aria-label="Rows per page" [value]="pageSize()" (change)="setPageSize(+$any($event.target).value)">
              <option value="25">25</option>
              <option value="50">50</option>
              <option value="100">100</option>
            </select>
          </div>
        }
        <span>Click a row to edit; click the name to open the customer.</span>
      </div>
    </section>
    @if (error()) {
      <p class="alert alert--danger" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i><span>{{ error() }}</span></p>
    }

    <gggs-customer-panel [(visible)]="panelOpen" [customerId]="editing()" (saved)="saved()" />
  `,
})
export class ClientsPage {
  private readonly api = inject(ClientsApi);
  private readonly projectsApi = inject(ProjectsApi);
  private readonly masterData = inject(MasterDataApi);
  private readonly router = inject(Router);

  protected readonly canManage = inject(PermissionStore).has('client.client.manage');
  protected readonly initials = initials;
  protected readonly since = shortDate;

  protected readonly result = signal<PagedResult<ClientItem> | null>(null);
  protected readonly loading = signal(false);
  protected readonly exporting = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly search = signal('');
  protected readonly geography = signal('');
  protected readonly domain = signal('');
  protected readonly billing = signal<CustomerBilling | ''>('');
  protected readonly company = signal('');
  protected readonly partner = signal('');
  protected readonly status = signal<ClientStatus | ''>('Active');
  protected readonly noContact = signal(false);
  protected readonly moreOpen = signal(false);
  protected readonly page = signal(1);
  protected readonly pageSize = signal(25);
  protected readonly sortKey = signal<SortKey>('name');
  protected readonly sortDir = signal<1 | -1>(1);
  protected readonly compact = signal(readDensity());
  protected readonly geographies = signal<readonly LookupValue[]>([]);
  protected readonly domains = signal<readonly LookupValue[]>([]);
  protected readonly companies = signal<readonly BillingCompanyItem[]>([]);
  protected readonly partners = signal<readonly PartnerItem[]>([]);
  protected readonly projects = signal<ReadonlyMap<string, number>>(new Map());
  protected readonly panelOpen = signal(false);
  protected readonly editing = signal<string | null>(null);
  /** Every active customer (up to 200): the numbers across the top, and the "without a delivery contact" view. */
  private readonly active = signal<readonly ClientItem[]>([]);
  private searchTimer: ReturnType<typeof setTimeout> | undefined;

  protected readonly stats = computed(() => {
    const rows = this.active();
    return {
      active: rows.length,
      b2b: rows.filter((row) => row.billing === 'Partner').length,
      geographies: new Set(rows.map((row) => row.geographyCode).filter(Boolean)).size,
      noContact: rows.filter((row) => !row.hasDeliveryContact).length,
    };
  });

  /** The server's page, or - for "without a delivery contact", which the server cannot filter - the active customers that lack one. */
  protected readonly rows = computed<readonly ClientItem[]>(() =>
    this.noContact() ? this.active().filter((row) => !row.hasDeliveryContact) : (this.result()?.items ?? []),
  );

  protected readonly pages = computed(() => {
    const result = this.result();
    return Math.max(1, result?.totalPages ?? Math.ceil((result?.totalCount ?? 0) / this.pageSize()));
  });

  protected readonly range = computed(() => {
    if (this.noContact()) {
      return `${this.rows().length} active customers without a delivery contact`;
    }

    const total = this.result()?.totalCount ?? this.rows().length;
    if (total === 0) {
      return 'No customers';
    }

    const first = (this.page() - 1) * this.pageSize() + 1;
    return `${first}–${first + this.rows().length - 1} of ${total} customers`;
  });

  protected readonly chips = computed(() => {
    const chips: { key: string; label: string }[] = [];
    const find = <T extends { code?: string; id?: string }>(list: readonly T[], value: string, key: 'code' | 'id') => list.find((row) => row[key] === value);
    if (this.geography()) chips.push({ key: 'geography', label: (find(this.geographies(), this.geography(), 'code') as LookupValue | undefined)?.label ?? this.geography() });
    if (this.domain()) chips.push({ key: 'domain', label: (find(this.domains(), this.domain(), 'code') as LookupValue | undefined)?.label ?? this.domain() });
    if (this.billing()) chips.push({ key: 'billing', label: this.billing() === 'Partner' ? 'B2B' : 'Direct' });
    if (this.company()) chips.push({ key: 'company', label: this.companies().find((row) => row.id === this.company())?.name ?? 'Billing company' });
    if (this.partner()) chips.push({ key: 'partner', label: this.partners().find((row) => row.id === this.partner())?.name ?? 'Partner' });
    // Active is where the screen starts, so it is not called out as a filter.
    if (this.status() !== 'Active') chips.push({ key: 'status', label: this.status() || 'Any status' });
    if (this.noContact()) chips.push({ key: 'noContact', label: 'Without a delivery contact' });
    return chips;
  });

  constructor() {
    const partner = inject(ActivatedRoute).snapshot.queryParamMap.get('partner');
    if (partner) {
      this.partner.set(partner);
      this.billing.set('Partner');
      this.status.set('');
      this.moreOpen.set(true);
    }

    void this.load();
    void this.loadSide();
  }

  protected place(row: ClientItem): string {
    return [row.city, row.countryCode].filter(Boolean).join(', ');
  }

  protected terms(row: ClientItem): string {
    return [row.billingCompanyName, row.currency, row.paymentTermDays !== undefined ? `${row.paymentTermDays} days` : null].filter(Boolean).join(' · ');
  }

  protected domainText(row: ClientItem): string {
    return [row.industryName, row.subDomainName].filter(Boolean).join(' · ');
  }

  protected onSearch(value: string): void {
    this.search.set(value);
    clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => this.reload(), 300);
  }

  protected set<T>(target: { set(value: T): void }, value: T): void {
    target.set(value);
    this.noContact.set(false);
    this.reload();
  }

  protected showActive(): void {
    this.clear('all');
  }

  protected toggleB2b(): void {
    this.set(this.billing, this.billing() === 'Partner' ? '' : 'Partner');
  }

  protected toggleNoContact(): void {
    this.noContact.set(!this.noContact());
  }

  protected clear(key: string): void {
    const all = key === 'all';
    if (all || key === 'geography') this.geography.set('');
    if (all || key === 'domain') this.domain.set('');
    if (all || key === 'billing') this.billing.set('');
    if (all || key === 'company') this.company.set('');
    if (all || key === 'partner') this.partner.set('');
    if (all || key === 'status') this.status.set('Active');
    if (all || key === 'noContact') this.noContact.set(false);
    this.reload();
  }

  protected sortBy(key: SortKey): void {
    this.sortDir.set(this.sortKey() === key ? (this.sortDir() === 1 ? -1 : 1) : 1);
    this.sortKey.set(key);
    this.reload();
  }

  protected arrow(key: SortKey): string {
    return this.sortKey() === key ? (this.sortDir() === 1 ? '↑' : '↓') : '';
  }

  protected ariaSort(key: SortKey): string | null {
    return this.sortKey() === key ? (this.sortDir() === 1 ? 'ascending' : 'descending') : null;
  }

  protected goTo(page: number): void {
    this.page.set(page);
    void this.load();
  }

  protected setPageSize(size: number): void {
    this.pageSize.set(size);
    this.reload();
  }

  protected setDensity(compact: boolean): void {
    this.compact.set(compact);
    try {
      localStorage.setItem(DENSITY_KEY, compact ? 'compact' : 'comfortable');
    } catch {
      // Remembering the choice is a convenience; private windows may refuse it.
    }
  }

  protected edit(id: string | null): void {
    if (!this.canManage) {
      if (id) {
        this.open(id);
      }

      return;
    }

    this.editing.set(id);
    this.panelOpen.set(true);
  }

  protected open(id: string): void {
    void this.router.navigate(['/clients', id]);
  }

  protected saved(): void {
    void this.load();
    void this.loadSide();
  }

  /** Every customer matching the filters (up to 200), as a CSV that Excel opens. */
  protected async exportCsv(): Promise<void> {
    this.exporting.set(true);
    try {
      const rows = this.noContact() ? this.rows() : (await this.api.list({ ...this.query(), page: 1, pageSize: 200 })).items;
      const cell = (value: string | number | null | undefined) => `"${String(value ?? '').replace(/"/g, '""')}"`;
      const header = ['Customer', 'Code', 'Since', 'Geography', 'City', 'Country', 'Billing', 'Partner', 'Billing company', 'Currency', 'Payment terms (days)', 'Account manager', 'Domain', 'Sub domain', 'Status'];
      const lines = rows.map((row) =>
        [
          row.name, row.code, row.customerSince, row.geographyName, row.city, row.countryCode, row.billing === 'Partner' ? 'B2B' : 'Direct', row.partnerName,
          row.billingCompanyName, row.currency, row.paymentTermDays, row.accountManagerName, row.industryName, row.subDomainName, row.status,
        ].map(cell).join(','),
      );
      const blob = new Blob(['﻿' + [header.map(cell).join(','), ...lines].join('\r\n')], { type: 'text/csv;charset=utf-8' });
      const link = document.createElement('a');
      link.href = URL.createObjectURL(blob);
      link.download = 'customers.csv';
      link.click();
      URL.revokeObjectURL(link.href);
    } catch (error) {
      this.error.set(message(error, 'The export could not be made.'));
    } finally {
      this.exporting.set(false);
    }
  }

  private query() {
    return {
      search: this.search(),
      status: this.status(),
      industryCode: this.domain() || undefined,
      geographyCode: this.geography() || undefined,
      billing: this.billing(),
      billingCompanyId: this.company() || undefined,
      partnerId: this.partner() || undefined,
      sort: `${this.sortDir() === -1 ? '-' : ''}${this.sortKey()}`,
    };
  }

  private reload(): void {
    this.page.set(1);
    void this.load();
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(null);
    try {
      this.result.set(await this.api.list({ ...this.query(), page: this.page(), pageSize: this.pageSize() }));
    } catch (error) {
      this.error.set(message(error, 'Customers could not be loaded.'));
    } finally {
      this.loading.set(false);
    }
  }

  /** The numbers across the top, the filter options and open projects per customer. */
  private async loadSide(): Promise<void> {
    const settle = <T>(promise: Promise<T>, apply: (value: T) => void) => promise.then(apply, () => undefined);
    await Promise.all([
      settle(this.api.list({ status: 'Active', pageSize: 200 }), (page) => this.active.set(page.items)),
      settle(this.masterData.values(LOOKUP_LISTS.customerGeography), (rows) => this.geographies.set(rows)),
      settle(this.masterData.values(LOOKUP_LISTS.customerDomain), (rows) => this.domains.set(rows)),
      settle(this.api.billingCompanies(), (rows) => this.companies.set(rows)),
      settle(this.api.partners(), (rows) => this.partners.set(rows)),
      settle(this.projectsApi.list({ pageSize: 200 }), (page) => {
        const counts = new Map<string, number>();
        for (const project of page.items) {
          if (project.clientId) {
            counts.set(project.clientId, (counts.get(project.clientId) ?? 0) + 1);
          }
        }

        this.projects.set(counts);
      }),
    ]);
  }
}

function readDensity(): boolean {
  try {
    return localStorage.getItem(DENSITY_KEY) !== 'comfortable';
  } catch {
    return true;
  }
}
