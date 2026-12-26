import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { SalesApi } from '@gggs/shared/delivery';
import type { BillingMilestoneItem, BillingMilestoneList, BillingState, EngagementModel } from '@gggs/shared/models';
import { MODEL_LABEL, compact, downloadCsv, dueRuleLabel, message, money, shortDate, today } from './sales-shared';

type View = 'open' | 'ready' | 'overdue' | 'upcoming' | 'invoiced' | 'paid' | 'all';
type Window = '' | 'month' | '90';

export const BILLING_LABEL: Readonly<Record<BillingState, string>> = {
  Overdue: 'Overdue',
  ReadyToBill: 'Ready to bill',
  Upcoming: 'Upcoming',
  Invoiced: 'Invoiced',
  Paid: 'Paid',
  NotApproved: 'Not approved',
};

const VIEWS: readonly { readonly value: View; readonly label: string; readonly test: (row: BillingMilestoneItem) => boolean }[] = [
  { value: 'open', label: 'Open', test: (row) => row.billing === 'Overdue' || row.billing === 'ReadyToBill' || row.billing === 'Upcoming' || row.billing === 'NotApproved' },
  { value: 'ready', label: 'Ready to bill', test: (row) => row.billing === 'ReadyToBill' },
  { value: 'overdue', label: 'Overdue', test: (row) => row.billing === 'Overdue' },
  { value: 'upcoming', label: 'Upcoming', test: (row) => row.billing === 'Upcoming' || row.billing === 'NotApproved' },
  { value: 'invoiced', label: 'Invoiced', test: (row) => row.billing === 'Invoiced' },
  { value: 'paid', label: 'Paid', test: (row) => row.billing === 'Paid' },
  { value: 'all', label: 'All', test: () => true },
];

/** The last day of the month a date falls in, and the date a number of days later, as ISO strings. */
export function monthEnd(iso: string): string {
  const [year = 1970, month = 1] = iso.split('-').map(Number);
  const last = new Date(year, month, 0).getDate();
  return `${year}-${String(month).padStart(2, '0')}-${String(last).padStart(2, '0')}`;
}

export function addDays(iso: string, days: number): string {
  const [year = 1970, month = 1, day = 1] = iso.split('-').map(Number);
  const date = new Date(year, month - 1, day + days);
  return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
}

/**
 * Sales › Billing milestones: every customer's billing milestones from approved bookings — what is overdue,
 * ready to invoice, coming up, invoiced and paid — with totals, filters and a link to raise the invoice.
 */
@Component({
  selector: 'gggs-billing-milestones-page',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./sales-3d.css', './sales-list.css', './sales-form.css'],
  styles: `
    .s-pill--crit::before { background: var(--s-crit); box-shadow: 0 0 6px var(--s-crit); }
    .s-pill--ready::before { background: var(--gggs-color-primary); box-shadow: 0 0 6px var(--gggs-color-primary); }
    button.s-pill { cursor: pointer; font: inherit; font-size: 0.8125rem; }
    button.s-pill[aria-pressed='true'] { box-shadow: var(--s-press); background: var(--gggs-color-surface-sunken); border-color: var(--gggs-color-text); }
    .bm-check { display: inline-flex; align-items: center; gap: 0.4rem; font-size: 0.8125rem; color: var(--gggs-color-text-subtle); white-space: nowrap; }
    .bm-st { display: inline-flex; align-items: center; gap: 0.35rem; padding: 0.1rem 0.55rem; border-radius: 999px; font-size: 0.75rem; font-weight: 600; white-space: nowrap; }
    .bm-st::before { content: ''; width: 0.45rem; height: 0.45rem; border-radius: 50%; background: currentColor; }
    .bm-st--Overdue { background: var(--gggs-color-danger-subtle); color: var(--gggs-color-danger); }
    .bm-st--ReadyToBill { background: var(--gggs-color-primary-subtle); color: var(--gggs-color-primary); }
    .bm-st--Upcoming { background: var(--gggs-color-surface-sunken); color: var(--gggs-color-text-subtle); }
    .bm-st--Invoiced { background: var(--gggs-color-info-subtle); color: var(--gggs-color-info); }
    .bm-st--Paid { background: var(--gggs-color-success-subtle); color: var(--gggs-color-success); }
    .bm-st--NotApproved { background: var(--gggs-color-warning-subtle); color: var(--gggs-color-warning); }
    .bm-late { color: var(--gggs-color-danger); font-weight: 600; }
    .bm-est { font-size: 0.7rem; font-weight: 600; color: var(--gggs-color-text-muted); margin-inline-start: 0.25rem; }
  `,
  template: `
    <div class="s-head">
      <h1>Billing milestones</h1>
      <div class="s-pills" aria-live="polite">
        <button type="button" class="s-pill s-pill--crit" [attr.aria-pressed]="view() === 'overdue' && !window()" (click)="pick('overdue', '')"><b>{{ sum(totals().overdue) }}</b> overdue ({{ totals().overdue.length }})</button>
        <button type="button" class="s-pill s-pill--ready" [attr.aria-pressed]="view() === 'ready' && !window()" (click)="pick('ready', '')"><b>{{ sum(totals().ready) }}</b> ready to bill ({{ totals().ready.length }})</button>
        <button type="button" class="s-pill s-pill--warn" [attr.aria-pressed]="view() === 'upcoming' && window() === 'month'" (click)="pick('upcoming', 'month')"><b>{{ sum(totals().month) }}</b> due by month end ({{ totals().month.length }})</button>
        <button type="button" class="s-pill" [attr.aria-pressed]="view() === 'upcoming' && window() === '90'" (click)="pick('upcoming', '90')"><b>{{ sum(totals().next90) }}</b> upcoming · 90 days ({{ totals().next90.length }})</button>
        <button type="button" class="s-pill s-pill--info" [attr.aria-pressed]="view() === 'invoiced' && !window()" (click)="pick('invoiced', '')"><b>{{ sum(totals().invoiced) }}</b> invoiced, unpaid ({{ totals().invoiced.length }})</button>
      </div>
      <div class="s-end">
        <div class="s-seg" role="group" aria-label="Show values in">
          <button type="button" [attr.aria-pressed]="currency() === 'USD'" (click)="currency.set('USD')">USD</button>
          <button type="button" [attr.aria-pressed]="currency() === 'INR'" (click)="currency.set('INR')">INR</button>
        </div>
      </div>
    </div>

    <section class="s-card s-fill">
      <div class="s-bar">
        <label class="s-search"><i class="pi pi-search" aria-hidden="true"></i><input type="search" [value]="search()" (input)="search.set($any($event.target).value)" placeholder="Search milestone, customer, project or booking" aria-label="Search milestones" /></label>
        <select [value]="customer()" (change)="customer.set($any($event.target).value)" aria-label="Customer">
          <option value="">All customers</option>
          @for (name of customers(); track name) {
            <option [value]="name" [selected]="name === customer()">{{ name }}</option>
          }
        </select>
        <select [value]="model()" (change)="model.set($any($event.target).value)" aria-label="Engagement model">
          <option value="">All models</option>
          <option value="FixedPrice">Fixed price</option>
          <option value="TimeAndMaterial">Time &amp; material</option>
        </select>
        <select [value]="window()" (change)="window.set($any($event.target).value)" aria-label="Due">
          <option value="">All dates</option>
          <option value="month">Due by end of this month</option>
          <option value="90">Due in the next 90 days</option>
        </select>
        <label class="bm-check"><input type="checkbox" [checked]="pending()" (change)="pending.set($any($event.target).checked)" /> Include bookings awaiting approval</label>
        <button class="btn" type="button" title="Export to Excel (CSV)" aria-label="Export" [disabled]="!rows().length" (click)="export()"><i class="pi pi-download" aria-hidden="true"></i></button>
      </div>

      <div class="s-chips">
        <div class="s-pills" role="group" aria-label="Views">
          @for (option of views; track option.value) {
            <button type="button" class="s-view" [attr.aria-pressed]="view() === option.value" (click)="view.set(option.value)">{{ option.label }} · {{ counts()[option.value] }}</button>
          }
        </div>
      </div>

      <div class="s-scroll">
        <table class="s-table">
          <colgroup>
            <col style="width: 23%" /><col style="width: 20%" /><col style="width: 12%" /><col style="width: 11%" /><col style="width: 12%" />
            <col class="h-md" style="width: 12%" /><col style="width: 10%" />
          </colgroup>
          <thead>
            <tr>
              <th>Milestone · booking</th><th>Customer · project</th><th>Due</th><th class="r">Value</th><th>Billing</th><th class="h-md">Delivery</th><th><span class="sr-only">Action</span></th>
            </tr>
          </thead>
          <tbody>
            @if (loading() && !data()) {
              <tr><td colspan="7" class="s-empty">Loading milestones…</td></tr>
            } @else if (error()) {
              <tr><td colspan="7" class="s-empty s-error">{{ error() }}</td></tr>
            } @else {
              @for (row of rows(); track $index) {
                <tr>
                  <td [title]="row.name">
                    <span class="s-two s-strong">{{ row.name }}</span>
                    <span class="s-two"><a [routerLink]="['/sales/bookings', row.bookingId]">{{ row.reference }}</a> · {{ modelLabel[row.model] }}{{ row.sharePercent !== null ? ' · ' + row.sharePercent + '%' : '' }}</span>
                  </td>
                  <td [title]="row.customerName + ' · ' + row.projectTitle"><span class="s-two">{{ row.customerName }}</span><span class="s-two">{{ row.projectTitle }}</span></td>
                  <td>
                    <span class="s-two" [class.bm-late]="row.billing === 'Overdue'">{{ date(row.dueDate) }}</span>
                    <span class="s-two">{{ rule(row) }}</span>
                  </td>
                  <td class="r num">
                    <span class="s-two s-strong">{{ shown(row) }}@if (row.estimated) {<span class="bm-est" title="Time &amp; material bills as per actual: an even share of the booked value">est.</span>}</span>
                    <span class="s-two">{{ own(row) }}</span>
                  </td>
                  <td>
                    <span [class]="'bm-st bm-st--' + row.billing">{{ billingLabel[row.billing] }}</span>
                    <span class="s-two">{{ billingNote(row) }}</span>
                  </td>
                  <td class="h-md"><span class="s-two">{{ delivery(row) }}</span><span class="s-two">{{ deliveryNote(row) }}</span></td>
                  <td class="r">
                    @if (row.billing === 'NotApproved') {
                      <a class="btn btn--sm" [routerLink]="['/sales/bookings', row.bookingId]">Open booking</a>
                    } @else if (canInvoice && row.projectId) {
                      @if (row.billing === 'Overdue' || row.billing === 'ReadyToBill') {
                        <a class="btn btn--sm btn--primary" [routerLink]="['/projects', row.projectId]" [queryParams]="{ tab: 'financials' }">Raise invoice</a>
                      } @else if (row.billing === 'Invoiced' || row.billing === 'Paid') {
                        <a class="btn btn--sm" [routerLink]="['/projects', row.projectId]" [queryParams]="{ tab: 'financials' }">View invoice</a>
                      }
                    }
                  </td>
                </tr>
              } @empty {
                <tr><td colspan="7" class="s-empty">No milestones match these filters.</td></tr>
              }
            }
          </tbody>
        </table>
      </div>
      <div class="s-foot">
        <span>{{ rows().length }} {{ rows().length === 1 ? 'milestone' : 'milestones' }} · {{ sum(rows()) }}</span>
        <span>· Values in {{ currency() }}, converted at the booking month's rate</span>
        <span>· Ready to bill: delivered (and accepted where needed) or the billing date reached, not invoiced yet</span>
      </div>
    </section>
  `,
})
export class BillingMilestonesPage {
  private readonly api = inject(SalesApi);
  private readonly permissions = inject(PermissionStore);

  protected readonly views = VIEWS;
  protected readonly modelLabel = MODEL_LABEL;
  protected readonly billingLabel = BILLING_LABEL;
  /** Raising and viewing invoices happens on the project's Financials tab. */
  protected readonly canInvoice = this.permissions.has('project.financials.view');

  protected readonly data = signal<BillingMilestoneList | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);

  protected readonly currency = signal<'USD' | 'INR'>('USD');
  protected readonly view = signal<View>('open');
  protected readonly window = signal<Window>('');
  protected readonly search = signal('');
  protected readonly customer = signal('');
  protected readonly model = signal<EngagementModel | ''>('');
  protected readonly pending = signal(false);

  private readonly today = computed(() => this.data()?.today ?? today());

  protected readonly customers = computed(() =>
    [...new Set((this.data()?.items ?? []).filter((row) => this.pending() || row.billing !== 'NotApproved').map((row) => row.customerName))].sort((a, b) => a.localeCompare(b)),
  );

  /** Every filter except the view and the due window: what the totals and view counts are taken over. */
  private readonly base = computed(() => {
    const term = this.search().trim().toLowerCase();
    return (this.data()?.items ?? []).filter(
      (row) =>
        (this.pending() || row.billing !== 'NotApproved') &&
        (!this.customer() || row.customerName === this.customer()) &&
        (!this.model() || row.model === this.model()) &&
        (!term || `${row.name} ${row.customerName} ${row.projectTitle} ${row.reference}`.toLowerCase().includes(term)),
    );
  });

  /** The due window narrows only what is still to come; late and ready milestones always show. */
  private inWindow(row: BillingMilestoneItem): boolean {
    const window = this.window();
    if (!window || (row.billing !== 'Upcoming' && row.billing !== 'NotApproved')) {
      return true;
    }

    return row.dueDate <= (window === 'month' ? monthEnd(this.today()) : addDays(this.today(), 90));
  }

  protected readonly totals = computed(() => {
    const rows = this.base();
    const upcoming = rows.filter((row) => row.billing === 'Upcoming');
    return {
      overdue: rows.filter((row) => row.billing === 'Overdue'),
      ready: rows.filter((row) => row.billing === 'ReadyToBill'),
      month: upcoming.filter((row) => row.dueDate <= monthEnd(this.today())),
      next90: upcoming.filter((row) => row.dueDate <= addDays(this.today(), 90)),
      invoiced: rows.filter((row) => row.billing === 'Invoiced'),
    };
  });

  protected readonly counts = computed(() => {
    const rows = this.base().filter((row) => this.inWindow(row));
    return Object.fromEntries(VIEWS.map((option) => [option.value, rows.filter(option.test).length])) as Record<View, number>;
  });

  protected readonly rows = computed(() => {
    const test = (VIEWS.find((option) => option.value === this.view()) ?? VIEWS[0]).test;
    const late = (row: BillingMilestoneItem): number => (row.billing === 'Overdue' ? 0 : row.billing === 'ReadyToBill' ? 1 : 2);
    return this.base()
      .filter((row) => test(row) && this.inWindow(row))
      .sort((a, b) => late(a) - late(b) || a.dueDate.localeCompare(b.dueDate) || a.reference.localeCompare(b.reference));
  });

  constructor() {
    void this.load();
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(null);
    try {
      this.data.set(await this.api.milestones());
    } catch (error) {
      this.error.set(message(error, 'The billing milestones could not be loaded.'));
    } finally {
      this.loading.set(false);
    }
  }

  protected pick(view: View, window: Window): void {
    this.view.set(view);
    this.window.set(window);
  }

  private valueOf(row: BillingMilestoneItem): number | null {
    if (row.currency === this.currency()) {
      return row.amount;
    }

    return this.currency() === 'USD' ? row.amountUsd : row.amountInr;
  }

  protected sum(rows: readonly BillingMilestoneItem[]): string {
    return compact(
      rows.reduce((total, row) => total + (this.valueOf(row) ?? 0), 0),
      this.currency(),
    );
  }

  protected shown(row: BillingMilestoneItem): string {
    const value = this.valueOf(row);
    return value === null ? money(row.amount, row.currency) : money(value, this.currency());
  }

  protected own(row: BillingMilestoneItem): string {
    return row.currency !== this.currency() && this.valueOf(row) !== null ? money(row.amount, row.currency) : '';
  }

  protected date(iso: string | null): string {
    return shortDate(iso);
  }

  protected rule(row: BillingMilestoneItem): string {
    return row.model === 'TimeAndMaterial' ? 'Billing period end' : dueRuleLabel(row.dueRule);
  }

  protected billingNote(row: BillingMilestoneItem): string {
    switch (row.billing) {
      case 'Overdue': {
        const days = Math.round((Date.parse(this.today()) - Date.parse(row.dueDate)) / 86_400_000);
        return `${days} ${days === 1 ? 'day' : 'days'} late`;
      }
      case 'Invoiced':
        return [row.invoiceNumber, row.invoiceDate ? `sent ${shortDate(row.invoiceDate)}` : null].filter(Boolean).join(' · ');
      case 'Paid':
        return [row.invoiceNumber, row.paidOn ? `paid ${shortDate(row.paidOn)}` : null].filter(Boolean).join(' · ');
      case 'NotApproved':
        return 'Booking awaiting approval';
      default:
        return '';
    }
  }

  protected delivery(row: BillingMilestoneItem): string {
    switch (row.delivery) {
      case null:
        return '—';
      case 'InProgress':
        return 'In progress';
      default:
        return row.delivery;
    }
  }

  protected deliveryNote(row: BillingMilestoneItem): string {
    if (row.delivery !== 'Achieved') {
      return '';
    }

    const achieved = row.achievedOn ? shortDate(row.achievedOn) : '';
    if (!row.requiresAcceptance) {
      return achieved;
    }

    return row.acceptedOn ? `${achieved} · accepted` : `${achieved} · awaiting acceptance`;
  }

  protected export(): void {
    const header = ['Milestone', 'Booking', 'Model', 'Customer', 'Project', 'Due date', 'Billing', 'Currency', 'Amount', 'Estimated', 'USD', 'INR', 'Delivery', 'Invoice', 'Invoice date', 'Paid on'];
    const rows = this.rows().map((row) => [
      row.name,
      row.reference,
      MODEL_LABEL[row.model],
      row.customerName,
      row.projectTitle,
      row.dueDate,
      BILLING_LABEL[row.billing],
      row.currency,
      row.amount,
      row.estimated ? 'Yes' : 'No',
      row.amountUsd,
      row.amountInr,
      this.delivery(row),
      row.invoiceNumber,
      row.invoiceDate,
      row.paidOn,
    ]);
    downloadCsv(`billing-milestones-${today()}.csv`, [header, ...rows]);
  }
}
