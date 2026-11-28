import { ChangeDetectionStrategy, Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { SalesApi } from '@gggs/shared/delivery';
import { EmployeeSelect } from '@gggs/shared/employee-reference';
import { LookupSelect } from '@gggs/shared/master-data';
import type { BookingList, BookingListItem, BookingPartnerOption, BookingQuery, BookingStatus, EngagementModel } from '@gggs/shared/models';
import { LOOKUP_LISTS } from '@gggs/shared/models';
import { OrgSelect } from '@gggs/shared/org-reference';
import { ConfirmationService } from 'primeng/api';
import { debounceTime } from 'rxjs';
import { CATEGORY_TEXT, MODEL_LABEL, STATUS_LABEL, compact, downloadCsv, fiscalYearOf, initials, message, money, shortDate, today } from './sales-shared';
import { confirmBookingDelete } from './confirm-delete';
import { DeliveryDepartments } from './delivery-departments';

type Currency = 'USD' | 'INR';
type SavedView = '' | 'mine' | 'pending' | 'in-hand';

const VIEW_KEY = 'gggs.sales.booked.view';

function emptyFilters() {
  return {
    search: '',
    status: '' as BookingStatus | '',
    model: '' as EngagementModel | '',
    fiscalYear: '',
    quarter: '',
    category: '',
    typeCode: null as string | null,
    departmentId: null as string | null,
    partnerId: '',
    ownerEmployeeId: null as string | null,
    customer: '',
    from: '',
    to: '',
    minUsd: '',
  };
}

type Filters = ReturnType<typeof emptyFilters>;

const ADVANCED: readonly (keyof Filters)[] = ['quarter', 'category', 'typeCode', 'departmentId', 'partnerId', 'ownerEmployeeId', 'customer', 'from', 'to', 'minUsd'];
const CHIP_NAMES: Partial<Record<keyof Filters, string>> = {
  quarter: 'Quarter', category: 'Category', typeCode: 'Type', departmentId: 'Department', partnerId: 'Partner', ownerEmployeeId: 'Owner',
  customer: 'Customer', from: 'From', to: 'To', minUsd: 'Min $',
};

/** Every booking with what it is worth, what is invoiced and what is still in hand; filters and views to slice them. */
@Component({
  selector: 'gggs-booked-sales-page',
  imports: [ReactiveFormsModule, RouterLink, LookupSelect, OrgSelect, EmployeeSelect],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./sales-3d.css', './sales-list.css', './sales-form.css'],
  template: `
    <div class="s-head">
      <h1>Booked sales</h1>
      <div class="s-pills" aria-live="polite">
        <span class="s-pill s-pill--ok"><b>{{ total('booked') }}</b> booked</span>
        <span class="s-pill s-pill--info"><b>{{ total('invoiced') }}</b> invoiced</span>
        <span class="s-pill s-pill--warn"><b>{{ total('inHand') }}</b> business in hand</span>
        <span class="s-pill"><b>{{ data()?.usd?.pending ?? 0 }}</b> pending approval</span>
      </div>
      <div class="s-end">
        <div class="s-seg" role="group" aria-label="Show values in">
          <button type="button" [attr.aria-pressed]="currency() === 'USD'" (click)="currency.set('USD')">USD</button>
          <button type="button" [attr.aria-pressed]="currency() === 'INR'" (click)="currency.set('INR')">INR</button>
        </div>
        @if (canCreate) {
          <a class="btn btn--primary" routerLink="/sales/bookings/new"><i class="pi pi-plus" aria-hidden="true"></i> Add booking</a>
        }
      </div>
    </div>

    <section class="s-card s-fill" [formGroup]="filters">
      <div class="s-bar">
        <label class="s-search"><i class="pi pi-search" aria-hidden="true"></i><input type="search" formControlName="search" placeholder="Search reference, customer or project" aria-label="Search bookings" /></label>
        <select formControlName="status" aria-label="Booking status">
          <option value="">All statuses</option>
          @for (status of statuses; track status) {
            <option [value]="status">{{ statusLabel[status] }}</option>
          }
        </select>
        <select formControlName="model" aria-label="Engagement model">
          <option value="">All models</option>
          <option value="FixedPrice">Fixed price</option>
          <option value="TimeAndMaterial">Time &amp; material</option>
        </select>
        <select formControlName="fiscalYear" aria-label="Financial year">
          <option value="">All years</option>
          @for (year of years; track year) {
            <option [value]="year">FY {{ year }}-{{ (year + 1) % 100 }}</option>
          }
        </select>
        <button class="btn" type="button" [attr.aria-expanded]="advanced()" (click)="advanced.set(!advanced())">
          <i class="pi pi-filter" aria-hidden="true"></i> Advanced filters{{ advancedCount() ? ' (' + advancedCount() + ')' : '' }}
        </button>
        <button class="btn" type="button" title="Export to Excel (CSV)" aria-label="Export" [disabled]="!rows().length" (click)="export()"><i class="pi pi-download" aria-hidden="true"></i></button>
      </div>

      @if (advanced()) {
        <div class="s-adv">
          <label class="s-f"><span>Quarter</span>
            <select formControlName="quarter"><option value="">All</option><option value="1">Q1 (Apr–Jun)</option><option value="2">Q2 (Jul–Sep)</option><option value="3">Q3 (Oct–Dec)</option><option value="4">Q4 (Jan–Mar)</option></select>
          </label>
          <label class="s-f"><span>Booking category</span>
            <select formControlName="category"><option value="">All</option>
              @for (code of categories; track code) {
                <option [value]="code">{{ code }} – {{ categoryText[code] }}</option>
              }
            </select>
          </label>
          <div class="s-f"><span>Booking type</span><gggs-lookup-select [list]="lists.bookingType" formControlName="typeCode" placeholder="All" ariaLabel="Booking type" /></div>
          <div class="s-f"><span>Department</span><gggs-org-select kind="departments" [topLevelOnly]="true" [where]="deliveryOnly()" formControlName="departmentId" placeholder="All" ariaLabel="Department" /></div>
          <label class="s-f"><span>Partner</span>
            <select formControlName="partnerId"><option value="">All</option>
              @for (partner of partners(); track partner.id) {
                <option [value]="partner.id">{{ partner.name }}</option>
              }
            </select>
          </label>
          <div class="s-f"><span>Account owner</span><gggs-employee-select formControlName="ownerEmployeeId" ariaLabel="Account owner" /></div>
          <label class="s-f"><span>Customer</span><input type="text" formControlName="customer" placeholder="Name contains…" /></label>
          <label class="s-f"><span>Booked from</span><input type="date" formControlName="from" /></label>
          <label class="s-f"><span>Booked to</span><input type="date" formControlName="to" /></label>
          <label class="s-f"><span>Booked value at least (USD)</span><input type="number" min="0" formControlName="minUsd" /></label>
          <div class="s-acts">
            <button class="btn btn--link" type="button" (click)="reset()">Reset</button>
            <button class="btn" type="button" (click)="saveMyView()">{{ viewSaved() ? 'Saved' : 'Save as my view' }}</button>
          </div>
        </div>
      }

      <div class="s-chips">
        <div class="s-pills" role="group" aria-label="Saved views">
          @for (option of views; track option.value) {
            <button type="button" class="s-view" [attr.aria-pressed]="view() === option.value" (click)="view.set(option.value)">{{ option.label }}</button>
          }
        </div>
        @for (chip of chips(); track chip.key) {
          <span class="s-chip">{{ chip.label }}<button type="button" [attr.aria-label]="'Remove ' + chip.label" (click)="unset(chip.key)">×</button></span>
        }
      </div>

      <div class="s-scroll">
        <table class="s-table">
          <colgroup>
            <col style="width: 15%" /><col style="width: 21%" /><col class="h-lg" style="width: 11%" /><col style="width: 13%" /><col class="h-md" style="width: 5%" />
            <col class="h-xl" style="width: 11%" /><col style="width: 9%" /><col class="h-sm" style="width: 9%" /><col style="width: 9%" />
            @if (deleteColumn()) {
              <col style="width: 3rem" />
            }
          </colgroup>
          <thead>
            <tr>
              <th>Booking</th><th>Customer · project</th><th class="h-lg">Department · model</th><th>Status</th><th class="h-md" title="Booking category">Cat.</th>
              <th class="h-xl">Account owner</th><th class="r">Booked</th><th class="r h-sm">Invoiced</th><th class="r">In hand</th>
              @if (deleteColumn()) {
                <th><span class="sr-only">Delete</span></th>
              }
            </tr>
          </thead>
          <tbody>
            @if (loading() && !rows().length) {
              <tr><td [attr.colspan]="deleteColumn() ? 10 : 9" class="s-empty">Loading bookings…</td></tr>
            } @else if (error()) {
              <tr><td [attr.colspan]="deleteColumn() ? 10 : 9" class="s-empty s-error">{{ error() }}</td></tr>
            } @else {
              @for (row of rows(); track row.id) {
                <tr class="s-row" tabindex="0" (click)="open(row)" (keydown.enter)="open(row)">
                  <td><span class="s-two num s-strong">{{ row.reference }}</span><span class="s-two">{{ date(row.bookingDate) }} · {{ row.typeLabel ?? row.typeCode }}</span></td>
                  <td [title]="row.customerName + ' · ' + row.projectTitle"><span class="s-two">{{ row.customerName }}</span><span class="s-two">{{ row.projectTitle }}</span></td>
                  <td class="h-lg"><span class="s-two">{{ row.departmentName ?? '—' }}</span><span class="s-two">{{ modelLabel[row.model] }}</span></td>
                  <td>
                    <span class="s-st" [class]="'s-st s-st--' + row.status">{{ statusLabel[row.status] }}</span>
                  </td>
                  <td class="h-md"><span class="s-cat" [class]="'s-cat s-cat--' + row.category" [title]="categoryText[row.category]">{{ row.category }}</span></td>
                  <td class="h-xl">
                    <span class="s-two"><span class="s-av" aria-hidden="true">{{ initials(row.ownerName) }}</span>{{ row.ownerName ?? '—' }}</span>
                    @if (row.partnerName) {
                      <span class="s-two">via {{ row.partnerName }}</span>
                    }
                  </td>
                  <td class="r num">
                    <span class="s-two">{{ shown(row, 'booked') }}</span>
                    <span class="s-two">{{ row.currency !== currency() ? own(row.bookedValue, row.currency) : '' }}</span>
                  </td>
                  <td class="r num h-sm">
                    {{ shown(row, 'invoiced') }}
                    <div class="s-meter" aria-hidden="true"><i [style.width.%]="invoicedPercent(row)"></i></div>
                  </td>
                  <td class="r num s-strong">{{ row.status === 'Approved' ? shown(row, 'inHand') : '—' }}</td>
                  @if (deleteColumn()) {
                    <td class="r">
                      @if (row.canDelete) {
                        <button class="s-del" type="button" [disabled]="deleting() === row.id" [attr.aria-label]="'Delete booking ' + row.reference" title="Delete booking" (click)="remove(row, $event)" (keydown.enter)="$event.stopPropagation()"><i class="pi pi-trash" aria-hidden="true"></i></button>
                      }
                    </td>
                  }
                </tr>
              } @empty {
                <tr><td [attr.colspan]="deleteColumn() ? 10 : 9" class="s-empty">No bookings match these filters.</td></tr>
              }
            }
          </tbody>
        </table>
      </div>
      <div class="s-foot">
        <span>{{ rows().length }} {{ rows().length === 1 ? 'booking' : 'bookings' }}</span>
        <span>· Values in {{ currency() }}, converted at the booking month's rate</span>
        @if (data()?.missingRates) {
          <span class="s-pill s-pill--warn"><b>{{ data()?.missingRates }}</b> without an exchange rate — <a routerLink="/finance/currency-rates">add rates</a></span>
        }
      </div>
    </section>
  `,
})
export class BookedSalesPage {
  private readonly api = inject(SalesApi);
  private readonly deliveryDepartments = inject(DeliveryDepartments);
  /** Bookings name a delivery department; the dropdowns offer only those. */
  protected readonly deliveryOnly = this.deliveryDepartments.filter;
  private readonly router = inject(Router);
  private readonly permissions = inject(PermissionStore);
  private readonly confirmation = inject(ConfirmationService);

  protected readonly lists = LOOKUP_LISTS;
  protected readonly statusLabel = STATUS_LABEL;
  protected readonly categoryText = CATEGORY_TEXT;
  protected readonly modelLabel = MODEL_LABEL;
  protected readonly statuses = Object.keys(STATUS_LABEL) as BookingStatus[];
  protected readonly categories = ['NN', 'EN', 'EE'] as const;
  protected readonly years = [0, 1, 2, 3].map((back) => fiscalYearOf(today()) - back);
  protected readonly views: readonly { value: SavedView; label: string }[] = [
    { value: '', label: 'All bookings' },
    { value: 'mine', label: 'My bookings' },
    { value: 'pending', label: 'Pending approval' },
    { value: 'in-hand', label: 'Business in hand' },
  ];
  protected readonly canCreate = this.permissions.has('sales.booking.create');
  /** Drafts can be deleted by a tenant administrator or their own sales owner; the server marks which rows. */
  protected readonly deleteColumn = computed(() => this.rows().some((row) => row.canDelete));
  protected readonly deleting = signal<string | null>(null);
  protected readonly initials = initials;
  protected readonly date = shortDate;

  protected readonly filters = new FormGroup({
    search: new FormControl('', { nonNullable: true }),
    status: new FormControl<BookingStatus | ''>('', { nonNullable: true }),
    model: new FormControl<EngagementModel | ''>('', { nonNullable: true }),
    fiscalYear: new FormControl('', { nonNullable: true }),
    quarter: new FormControl('', { nonNullable: true }),
    category: new FormControl('', { nonNullable: true }),
    typeCode: new FormControl<string | null>(null),
    departmentId: new FormControl<string | null>(null),
    partnerId: new FormControl('', { nonNullable: true }),
    ownerEmployeeId: new FormControl<string | null>(null),
    customer: new FormControl('', { nonNullable: true }),
    from: new FormControl('', { nonNullable: true }),
    to: new FormControl('', { nonNullable: true }),
    minUsd: new FormControl('', { nonNullable: true }),
  });

  protected readonly currency = signal<Currency>('USD');
  protected readonly view = signal<SavedView>('');
  protected readonly advanced = signal(false);
  protected readonly viewSaved = signal(false);
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly data = signal<BookingList | null>(null);
  protected readonly partners = signal<readonly BookingPartnerOption[]>([]);
  protected readonly rows = computed(() => this.data()?.items ?? []);

  private readonly values = toSignal(this.filters.valueChanges.pipe(debounceTime(250)), { initialValue: this.restoreSavedView() });

  protected readonly advancedCount = computed(() => {
    const values = this.values() as Filters;
    return ADVANCED.filter((key) => !!values[key]).length;
  });

  protected readonly chips = computed(() => {
    const values = this.values() as Filters;
    const partnerName = (id: string) => this.partners().find((partner) => partner.id === id)?.name ?? 'Partner';
    return ADVANCED.filter((key) => !!values[key]).map((key) => {
      const raw = String(values[key]);
      const shown = key === 'partnerId' ? partnerName(raw) : key === 'departmentId' || key === 'ownerEmployeeId' ? 'chosen' : key === 'quarter' ? `Q${raw}` : raw;
      return { key, label: `${CHIP_NAMES[key]}: ${shown}` };
    });
  });

  private requestId = 0;

  constructor() {
    void this.api.partners().then((rows) => this.partners.set(rows)).catch(() => undefined);

    // Reload when the (debounced) filters or the saved view change.
    effect(() => {
      const query = this.query(this.values() as Filters, this.view());
      untracked(() => void this.load(query));
    });
  }

  /** Applies the filters the user last saved (before the first load) and returns the starting values. */
  private restoreSavedView(): Filters {
    try {
      const saved = localStorage.getItem(VIEW_KEY);
      if (saved) {
        this.filters.patchValue(JSON.parse(saved) as Partial<Filters>, { emitEvent: false });
      }
    } catch {
      // A blocked or corrupt saved view just means starting from the defaults.
    }

    return this.filters.getRawValue();
  }

  private query(values: Filters, view: SavedView): BookingQuery {
    return {
      search: values.search.trim(),
      status: values.status,
      model: values.model,
      fiscalYear: values.fiscalYear ? Number(values.fiscalYear) : null,
      quarter: values.quarter ? Number(values.quarter) : null,
      category: values.category as BookingQuery['category'],
      typeCode: values.typeCode ?? '',
      departmentId: values.departmentId ?? '',
      partnerId: values.partnerId,
      ownerEmployeeId: values.ownerEmployeeId ?? '',
      customer: values.customer.trim(),
      from: values.from,
      to: values.to,
      minUsd: values.minUsd ? Number(values.minUsd) : null,
      view,
    };
  }

  private async load(query: BookingQuery): Promise<void> {
    const id = ++this.requestId;
    this.loading.set(true);
    this.error.set(null);
    try {
      const result = await this.api.list(query);
      if (id === this.requestId) {
        this.data.set(result);
      }
    } catch (error) {
      if (id === this.requestId) {
        this.error.set(message(error, 'The bookings could not be loaded.'));
      }
    } finally {
      if (id === this.requestId) {
        this.loading.set(false);
      }
    }
  }

  protected total(kind: 'booked' | 'invoiced' | 'inHand'): string {
    const totals = this.currency() === 'USD' ? this.data()?.usd : this.data()?.inr;
    return compact(totals?.[kind] ?? 0, this.currency());
  }

  protected shown(row: BookingListItem, kind: 'booked' | 'invoiced' | 'inHand'): string {
    const usd = this.currency() === 'USD';
    if (row.currency === this.currency()) {
      const value = kind === 'booked' ? row.bookedValue : kind === 'invoiced' ? row.invoiced : row.inHand;
      return compact(value, row.currency);
    }

    const booked = usd ? row.bookedUsd : row.bookedInr;
    const invoiced = usd ? row.invoicedUsd : row.invoicedInr;
    if (booked === null) {
      // No rate for the booking's month yet: show its own currency rather than a wrong number.
      const value = kind === 'booked' ? row.bookedValue : kind === 'invoiced' ? row.invoiced : row.inHand;
      return compact(value, row.currency);
    }

    const value = kind === 'booked' ? booked : kind === 'invoiced' ? (invoiced ?? 0) : booked - (invoiced ?? 0);
    return compact(value, this.currency());
  }

  protected own(value: number, currency: string): string {
    return money(value, currency);
  }

  protected invoicedPercent(row: BookingListItem): number {
    return row.bookedValue ? Math.min(100, Math.round((row.invoiced / row.bookedValue) * 100)) : 0;
  }

  /** Delete from the list (tenant administrators): confirm, delete, then reload with the same filters. */
  protected async remove(row: BookingListItem, event: Event): Promise<void> {
    event.stopPropagation();
    if (!(await confirmBookingDelete(this.confirmation, row))) {
      return;
    }

    this.deleting.set(row.id);
    try {
      await this.api.remove(row.id);
      await this.load(this.query(this.filters.getRawValue() as Filters, this.view()));
    } catch (error) {
      this.error.set(message(error, 'The booking could not be deleted.'));
    } finally {
      this.deleting.set(null);
    }
  }

  protected open(row: BookingListItem): void {
    void this.router.navigate(['/sales/bookings', row.id]);
  }

  protected unset(key: keyof Filters): void {
    this.filters.controls[key].setValue(emptyFilters()[key] as never);
  }

  protected reset(): void {
    this.filters.reset(emptyFilters());
    this.view.set('');
  }

  protected saveMyView(): void {
    try {
      localStorage.setItem(VIEW_KEY, JSON.stringify(this.filters.getRawValue()));
      this.viewSaved.set(true);
      setTimeout(() => this.viewSaved.set(false), 2000);
    } catch {
      // Storage blocked: the filters still apply for this visit.
    }
  }

  protected export(): void {
    const header = ['Reference', 'Booking date', 'Type', 'Category', 'Status', 'Customer', 'Project', 'Department', 'Model', 'Account owner', 'Partner', 'Currency', 'Booked', 'Invoiced', 'In hand', 'Booked USD', 'Booked INR'];
    const rows = this.rows().map((row) => [
      row.reference, row.bookingDate, row.typeLabel ?? row.typeCode, row.category, STATUS_LABEL[row.status], row.customerName, row.projectTitle, row.departmentName,
      MODEL_LABEL[row.model], row.ownerName, row.partnerName, row.currency, row.bookedValue, row.invoiced, row.inHand, row.bookedUsd, row.bookedInr,
    ]);
    downloadCsv(`booked-sales-${today()}.csv`, [header, ...rows]);
  }
}
