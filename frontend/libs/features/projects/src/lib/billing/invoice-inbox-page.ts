import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { isoToday } from '@gggs/shared/delivery';
import { downloadCsv } from '@gggs/shared/insight';
import { MasterDataApi } from '@gggs/shared/master-data';
import type { CurrencyRateItem, InvoiceListItem } from '@gggs/shared/models';
import { BillingApi } from '@gggs/shared/money';
import { day, message, money } from './billing-shared';
import { INBOX_STATUSES, type InboxFilter, type InboxStatus, RateBook, filterInbox, fiscalYearOf, inboxStatus, outstandingOf, pastDueDays, receivedOf, totalOf } from './invoice-inbox';

const MONTHS = ['April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December', 'January', 'February', 'March'];
const MONTH_NUMBERS = [4, 5, 6, 7, 8, 9, 10, 11, 12, 1, 2, 3];
const STATUS_TONE: Record<InboxStatus, string> = {
  Created: 'draft',
  Generated: 'info',
  'Waiting approval': 'wait',
  Sent: 'info',
  'Partial received': 'ready',
  'Past due': 'crit',
  Disputed: 'wait',
  Received: 'paid',
  'Received with write-off': 'paid',
  'Write-off': 'crit',
  'Excess received': 'ok',
  Cancelled: 'idle',
};

/**
 * Invoice Inbox: the master list of every project invoice - created, generated, sent, past due, paid, cancelled - with
 * the amounts in their own currency, USD and INR, filtered by period, department, company, customer, project, status and type.
 */
@Component({
  selector: 'gggs-invoice-inbox-page',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./billing-3d.css', './billing-list.css', './billing-form.css'],
  styles: `
    .x-filters { display: grid; grid-template-columns: repeat(auto-fill, minmax(10.5rem, 1fr)); gap: 0.6rem; padding: 0.75rem; border-block-end: 1px solid var(--gggs-color-border); align-items: end; }
    .x-filters select, .x-filters input { height: 2rem; font-size: 0.8125rem; width: 100%; box-sizing: border-box; }
    .x-kpis { display: grid; grid-template-columns: repeat(auto-fit, minmax(10rem, 1fr)); gap: 0; border-block-end: 1px solid var(--gggs-color-border); }
    .x-kpis div { padding: 0.55rem 0.9rem; border-inline-end: 1px solid var(--gggs-color-border); }
    .x-kpis div:last-child { border-inline-end: 0; }
    .x-kpis span { display: block; font-size: 0.72rem; color: var(--gggs-color-text-muted); }
    .x-kpis b { font-size: 1.05rem; font-variant-numeric: tabular-nums; }
    .x-legend { display: inline-flex; gap: 0.9rem; flex-wrap: wrap; font-size: 0.75rem; color: var(--gggs-color-text-subtle); }
    .x-legend i { display: inline-block; width: 0.7rem; height: 0.7rem; border-radius: 0.2rem; margin-inline-end: 0.3rem; vertical-align: -1px; }
    .x-credit td { background: #fff7f1; }
    .x-late td { background: #fffaf0; }
    .x-dispute td { background: #f8f4fe; }
    .x-no { color: var(--gggs-color-text-muted); font-variant-numeric: tabular-nums; }
    .s-table .b-st { font-size: 0.7rem; padding: 0.05rem 0.45rem; }
  `,
  template: `
    <div class="s-head">
      <h1>Invoice Inbox</h1>
      <div class="s-pills">
        <span class="s-pill"><b>{{ shown().length }}</b> invoices</span>
        <span class="s-pill s-pill--warn"><b>{{ countOf('Created') + countOf('Generated') }}</b> not sent</span>
        <span class="s-pill" [class.s-pill--warn]="countOf('Past due') > 0"><b>{{ countOf('Past due') }}</b> past due</span>
        <span class="s-pill" [class.s-pill--warn]="countOf('Disputed') > 0"><b>{{ countOf('Disputed') }}</b> disputed</span>
        <span class="s-pill s-pill--ok"><b>{{ countOf('Received') + countOf('Received with write-off') + countOf('Excess received') }}</b> received</span>
      </div>
      <a class="btn btn--sm" routerLink="/invoicing/queue"><i class="pi pi-file-edit" aria-hidden="true"></i> Billing queue</a>
    </div>

    <section class="s-card s-fill">
      <div class="x-filters">
        <div class="s-f">
          <span>Filter on</span>
          <div class="s-seg" role="group" aria-label="Filter on">
            <button type="button" [attr.aria-pressed]="mode() === 'month'" (click)="mode.set('month')">Month &amp; year</button>
            <button type="button" [attr.aria-pressed]="mode() === 'period'" (click)="mode.set('period')">Period</button>
          </div>
        </div>
        @if (mode() === 'month') {
          <label class="s-f"><span>Financial year</span>
            <select [value]="fiscalYear()" (change)="fiscalYear.set(+$any($event.target).value)">
              @for (year of years(); track year) {
                <option [value]="year" [selected]="year === fiscalYear()">{{ year }}-{{ (year + 1) % 100 }}</option>
              }
            </select>
          </label>
          <label class="s-f"><span>Month</span>
            <select [value]="month()" (change)="month.set(+$any($event.target).value)">
              <option [value]="0" [selected]="0 === month()">All months</option>
              @for (name of months; track name; let index = $index) {
                <option [value]="monthNumbers[index]" [selected]="monthNumbers[index] === month()">{{ name }}</option>
              }
            </select>
          </label>
        } @else {
          <label class="s-f"><span>From</span><input type="date" [value]="from()" (change)="from.set($any($event.target).value)" /></label>
          <label class="s-f"><span>To</span><input type="date" [value]="to()" (change)="to.set($any($event.target).value)" /></label>
        }
        <label class="s-f"><span>Department</span>
          <select [value]="department()" (change)="department.set($any($event.target).value)">
            <option value="">All</option>
            @for (option of departments(); track option) {
              <option [value]="option" [selected]="option === department()">{{ option }}</option>
            }
          </select>
        </label>
        <label class="s-f"><span>Company</span>
          <select [value]="company()" (change)="company.set($any($event.target).value)">
            <option value="">All</option>
            @for (option of companies(); track option) {
              <option [value]="option" [selected]="option === company()">{{ option }}</option>
            }
          </select>
        </label>
        <label class="s-f"><span>Customer / partner</span>
          <select [value]="customer()" (change)="customer.set($any($event.target).value)">
            <option value="">All</option>
            @for (option of customers(); track option) {
              <option [value]="option" [selected]="option === customer()">{{ option }}</option>
            }
          </select>
        </label>
        <label class="s-f"><span>Project</span>
          <select [value]="project()" (change)="project.set($any($event.target).value)">
            <option value="">All</option>
            @for (option of projects(); track option.id) {
              <option [value]="option.id" [selected]="option.id === project()">{{ option.name }}</option>
            }
          </select>
        </label>
        <label class="s-f"><span>Status</span>
          <select [value]="status()" (change)="status.set($any($event.target).value)">
            <option value="">All</option>
            @for (option of statuses; track option) {
              <option [value]="option" [selected]="option === status()">{{ option }}</option>
            }
          </select>
        </label>
        <label class="s-f"><span>Invoice type</span>
          <select [value]="type()" (change)="type.set($any($event.target).value)">
            <option value="">Direct customer, partner</option>
            <option value="Direct">Direct customer</option>
            <option value="Partner">Partner</option>
          </select>
        </label>
        <label class="s-f"><span>Search</span><input type="search" placeholder="Invoice no., customer, project" [value]="search()" (input)="search.set($any($event.target).value)" /></label>
      </div>

      <div class="x-kpis">
        <div><span>Invoiced · USD</span><b>{{ usd(totals().invoicedUsd) }}</b></div>
        <div><span>Invoiced · INR</span><b>{{ inr(totals().invoicedInr) }}</b></div>
        <div><span>Received · USD</span><b>{{ usd(totals().receivedUsd) }}</b></div>
        <div><span>Outstanding · USD</span><b>{{ usd(totals().outstandingUsd) }}</b></div>
      </div>

      <div class="s-bar">
        <span class="x-legend">
          <span><i style="background: #fde4d4"></i>Credit note</span>
          <span><i style="background: #fdf1dc"></i>Past due</span>
          <span><i style="background: #ece4fb"></i>Disputed</span>
        </span>
        @if (missingRates()) {
          <span class="small b-late">Some months have no currency rate; add them under Finance › Currency rates.</span>
        }
        <span style="flex: 1"></span>
        @if (filtered()) {
          <button type="button" class="btn btn--ghost btn--sm" (click)="clear()">Clear</button>
        }
        <button type="button" class="btn btn--sm" [disabled]="!shown().length" (click)="export()"><i class="pi pi-download" aria-hidden="true"></i> Excel</button>
      </div>

      <div class="s-scroll" style="overflow-x: auto">
        @if (error(); as e) {
          <p class="s-empty" role="alert">{{ e }}</p>
        } @else if (!loaded()) {
          <p class="s-empty">Loading…</p>
        } @else if (!shown().length) {
          <p class="s-empty">No invoices match these filters.</p>
        } @else {
          <table class="s-table" style="min-width: 70rem">
            <thead>
              <tr>
                <th scope="col" class="r" style="width: 2.75rem">#</th>
                <th scope="col" style="width: 15%">Customer</th>
                <th scope="col" style="width: 17%">Project · department</th>
                <th scope="col" style="width: 15%">Invoice no. · date · due</th>
                <th scope="col" style="width: 11%">Sent</th>
                <th scope="col" class="r" style="width: 7%">Past due</th>
                <th scope="col" class="r" style="width: 13%">Invoice amount</th>
                <th scope="col" class="r" style="width: 11%">Received</th>
                <th scope="col" class="r" style="width: 10%">Outstanding</th>
                <th scope="col" style="width: 9rem">Status</th>
              </tr>
            </thead>
            <tbody>
              @for (row of rows(); track row.item.id; let index = $index) {
                <tr class="s-row" tabindex="0" [class.x-credit]="row.credited" [class.x-late]="row.late > 0" [class.x-dispute]="row.status === 'Disputed'" (click)="open(row.item)" (keydown.enter)="open(row.item)">
                  <td class="r x-no">{{ index + 1 }}</td>
                  <td><span class="s-two s-strong">{{ row.item.customerName ?? 'Internal' }}</span><span class="s-two">{{ row.item.throughPartner ? 'Through partner' : 'Direct customer' }}</span></td>
                  <td><span class="s-two" [title]="row.item.projectName">{{ row.item.projectName }}</span><span class="s-two">{{ row.item.departmentName ?? row.item.projectCode }}</span></td>
                  <td><span class="s-two s-strong">{{ row.item.number }}</span><span class="s-two">{{ day(row.item.invoiceDate) }} · due {{ day(row.item.dueDate) }}</span></td>
                  <td><span class="s-two">{{ row.item.sentOn ? day(row.item.sentOn) : 'Not sent' }}</span><span class="s-two" [title]="row.item.sentTo ?? ''">{{ row.item.sentTo ?? '' }}</span></td>
                  <td class="r num" [class.b-late]="row.late > 0">{{ row.late ? row.late + ' days' : '' }}</td>
                  <td class="r num"><span class="s-two s-strong">{{ money(row.total, row.item.currency, 2) }}</span><span class="s-two">{{ row.converted }}</span></td>
                  <td class="r num"><span class="s-two">{{ row.received ? money(row.received, row.item.currency, 2) : '—' }}</span><span class="s-two">{{ row.item.writtenOffAmount ? money(row.item.writtenOffAmount, row.item.currency, 2) + ' written off' : row.item.paidOn ? 'on ' + day(row.item.paidOn) : '' }}</span></td>
                  <td class="r num" [class.b-late]="row.late > 0"><b>{{ row.outstanding ? money(row.outstanding, row.item.currency, 2) : '—' }}</b></td>
                  <td><span [class]="'b-st b-st--' + tone[row.status]">{{ row.status }}</span>@if (row.credited) {<span class="s-two">credit note</span>}</td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
      <div class="s-foot">
        <span>{{ shown().length }} of {{ items().length }}</span>
        <span>Amounts include tax, less credit notes. Received counts TDS and bank charges. USD and INR use each month's currency rate. Open an invoice to record payments, write off a balance or handle a dispute.</span>
      </div>
    </section>
  `,
})
export class InvoiceInboxPage {
  private readonly billing = inject(BillingApi);
  private readonly masterData = inject(MasterDataApi);
  private readonly router = inject(Router);

  protected readonly day = day;
  protected readonly money = money;
  protected readonly months = MONTHS;
  protected readonly monthNumbers = MONTH_NUMBERS;
  protected readonly statuses = INBOX_STATUSES;
  protected readonly tone = STATUS_TONE;
  private readonly today = isoToday();

  protected readonly items = signal<readonly InvoiceListItem[]>([]);
  private readonly rates = signal<readonly CurrencyRateItem[]>([]);
  protected readonly loaded = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly mode = signal<'month' | 'period'>('month');
  protected readonly fiscalYear = signal(fiscalYearOf(this.today));
  protected readonly month = signal(0);
  protected readonly from = signal('');
  protected readonly to = signal('');
  protected readonly department = signal('');
  protected readonly company = signal('');
  protected readonly customer = signal('');
  protected readonly project = signal('');
  protected readonly status = signal<InboxStatus | ''>('');
  protected readonly type = signal<'' | 'Direct' | 'Partner'>('');
  protected readonly search = signal('');

  private readonly book = computed(() => new RateBook(this.rates()));
  protected readonly years = computed(() => [...new Set([fiscalYearOf(this.today), ...this.items().map((item) => fiscalYearOf(item.invoiceDate))])].sort((a, b) => b - a));
  protected readonly departments = computed(() => distinct(this.items().map((item) => item.departmentName)));
  protected readonly companies = computed(() => distinct(this.items().map((item) => item.companyName)));
  protected readonly customers = computed(() => distinct(this.items().map((item) => item.customerName)));
  protected readonly projects = computed(() => {
    const seen = new Map<string, string>();
    this.items().forEach((item) => seen.set(item.projectId, item.projectName));
    return [...seen].map(([id, name]) => ({ id, name })).sort((first, second) => first.name.localeCompare(second.name));
  });

  private readonly filter = computed<InboxFilter>(() => ({
    mode: this.mode(),
    fiscalYear: this.fiscalYear(),
    month: this.month(),
    from: this.from(),
    to: this.to(),
    department: this.department(),
    company: this.company(),
    customer: this.customer(),
    project: this.project(),
    status: this.status(),
    type: this.type(),
    search: this.search(),
  }));
  protected readonly shown = computed(() => filterInbox(this.items(), this.filter()));
  protected readonly rows = computed(() =>
    this.shown().map((item) => {
      const total = totalOf(item);
      const value = this.book().convert(total, item.currency, item.invoiceDate);
      return {
        item,
        status: inboxStatus(item),
        total,
        received: receivedOf(item),
        outstanding: outstandingOf(item),
        late: pastDueDays(item, this.today),
        credited: (item.creditedAmount ?? 0) > 0,
        converted: item.currency === 'USD' ? (value.inr !== null ? this.inr(value.inr) : 'no rate') : value.usd !== null ? this.usd(value.usd) : 'no rate',
      };
    }),
  );
  protected readonly totals = computed(() => {
    let invoicedUsd = 0;
    let invoicedInr = 0;
    let receivedUsd = 0;
    let outstandingUsd = 0;
    for (const item of this.shown()) {
      if (item.status === 'Cancelled') {
        continue;
      }
      const total = this.book().convert(totalOf(item), item.currency, item.invoiceDate);
      const received = this.book().convert(receivedOf(item), item.currency, item.invoiceDate);
      invoicedUsd += total.usd ?? 0;
      invoicedInr += total.inr ?? 0;
      receivedUsd += received.usd ?? 0;
      outstandingUsd += this.book().convert(outstandingOf(item), item.currency, item.invoiceDate).usd ?? 0;
    }
    return { invoicedUsd, invoicedInr, receivedUsd, outstandingUsd };
  });
  protected readonly missingRates = computed(() => this.rows().some((row) => row.converted === 'no rate'));
  protected readonly filtered = computed(
    () => !!(this.department() || this.company() || this.customer() || this.project() || this.status() || this.type() || this.search() || this.month() || this.mode() === 'period'),
  );

  constructor() {
    void this.load();
  }

  protected countOf(status: InboxStatus): number {
    return this.rows().filter((row) => row.status === status).length;
  }

  protected usd(value: number): string {
    return money(value, 'USD', 2);
  }

  protected inr(value: number): string {
    return money(value, 'INR', 2);
  }

  protected clear(): void {
    this.mode.set('month');
    this.month.set(0);
    this.department.set('');
    this.company.set('');
    this.customer.set('');
    this.project.set('');
    this.status.set('');
    this.type.set('');
    this.search.set('');
  }

  protected open(item: InvoiceListItem): void {
    const draft = item.status === 'Draft' && !item.issuedOn && item.requestId;
    void this.router.navigate(draft ? ['/invoicing/invoices', item.id, 'edit'] : ['/invoicing/invoices', item.id]);
  }

  protected export(): void {
    const header = ['Invoice no.', 'Invoice date', 'Due date', 'Customer', 'Type', 'Project', 'Department', 'Company', 'Currency', 'Before tax', 'Tax', 'Credited', 'Invoice amount', 'USD', 'INR', 'Received', 'Written off', 'Outstanding', 'Sent on', 'Paid on', 'Status'];
    const rows = this.rows().map((row) => {
      const value = this.book().convert(row.total, row.item.currency, row.item.invoiceDate);
      return [
        row.item.number,
        row.item.invoiceDate,
        row.item.dueDate ?? '',
        row.item.customerName ?? '',
        row.item.throughPartner ? 'Partner' : 'Direct',
        row.item.projectName,
        row.item.departmentName ?? '',
        row.item.companyName ?? '',
        row.item.currency,
        row.item.amount,
        row.item.taxAmount,
        row.item.creditedAmount ?? 0,
        row.total,
        value.usd === null ? '' : Math.round(value.usd * 100) / 100,
        value.inr === null ? '' : Math.round(value.inr * 100) / 100,
        row.received,
        row.item.writtenOffAmount ?? 0,
        row.outstanding,
        row.item.sentOn ?? '',
        row.item.paidOn ?? '',
        row.status,
      ];
    });
    downloadCsv(`invoice-inbox-${this.today}.csv`, [header, ...rows]);
  }

  private async load(): Promise<void> {
    try {
      const items = await this.billing.invoices();
      this.items.set(items);
      const years = [...new Set(items.map((item) => fiscalYearOf(item.invoiceDate)).concat(fiscalYearOf(this.today)))];
      const rates = await Promise.all(years.map((year) => this.masterData.currencyRates(year).catch(() => [] as readonly CurrencyRateItem[])));
      this.rates.set(rates.flat());
    } catch (error) {
      this.error.set(message(error, 'Invoices could not be loaded.'));
    } finally {
      this.loaded.set(true);
    }
  }
}

function distinct(values: readonly (string | undefined)[]): readonly string[] {
  return [...new Set(values.filter((value): value is string => !!value))].sort((first, second) => first.localeCompare(second));
}
