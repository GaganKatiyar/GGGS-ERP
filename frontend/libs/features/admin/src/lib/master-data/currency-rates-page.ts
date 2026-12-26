import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { ApiError } from '@gggs/core/http';
import { PermissionStore } from '@gggs/core/permissions';
import { MasterDataApi } from '@gggs/shared/master-data';
import type { CurrencyRateItem, LookupValue } from '@gggs/shared/models';
import { LOOKUP_LISTS } from '@gggs/shared/models';
import { PageHeader, Skeleton } from '@gggs/shared/ui';

interface MonthRow {
  readonly month: string;
  readonly label: string;
  readonly saved: CurrencyRateItem | null;
  /** The rate a conversion would use when this month has none: the latest earlier month's. */
  readonly carried: CurrencyRateItem | null;
}

/** First day of the month, as the API stores it. */
function monthIso(year: number, monthIndex: number): string {
  return `${year}-${String(monthIndex + 1).padStart(2, '0')}-01`;
}

/** The financial year (April to March) today falls in, by its starting year. */
function currentFinancialYear(): number {
  const today = new Date();
  return today.getMonth() >= 3 ? today.getFullYear() : today.getFullYear() - 1;
}

/** Monthly exchange rates, which sales totals and booking reconciliation convert with. */
@Component({
  selector: 'gggs-currency-rates-page',
  imports: [PageHeader, Skeleton],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    :host { display: grid; gap: var(--gggs-space-4, 1.25rem); }
    .cr-bar { display: flex; flex-wrap: wrap; gap: var(--gggs-space-2); align-items: flex-end; }
    .cr-bar .field { width: auto; }
    .cr-arrow { align-self: center; color: var(--gggs-color-text-muted); padding-block-start: 1.2rem; }
    .cr-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 13rem), 1fr)); gap: var(--gggs-space-3); }
    .cr-month { display: grid; gap: 0.35rem; padding: 0.85rem 1rem; border: 1px solid var(--gggs-color-border); border-radius: var(--gggs-radius-lg, 0.75rem); background: var(--gggs-color-surface-raised); box-shadow: 0 8px 20px -16px rgb(16 24 40 / 30%); }
    .cr-month--missing { border-style: dashed; }
    .cr-month__h { display: flex; justify-content: space-between; align-items: baseline; gap: 0.5rem; }
    .cr-month__h b { font-weight: 600; }
    .cr-month input { width: 100%; font-variant-numeric: tabular-nums; text-align: end; }
    .cr-note { font-size: 0.75rem; color: var(--gggs-color-text-muted); min-height: 1.1em; }
    .cr-note--ok { color: var(--gggs-color-success-text, #15803d); }
    .cr-note--warn { color: var(--gggs-color-warning-text, #b45309); }
    .cr-sub { font-size: 0.8125rem; color: var(--gggs-color-text-muted); }
  `,
  template: `
    <gggs-page-header title="Currency rates" subtitle="One rate per month. Conversions use the month's rate, or the latest earlier month when a month has none." />

    <section class="panel stack">
      <div class="cr-bar">
        <label class="field">
          <span class="field__label">Financial year</span>
          <select [value]="year()" (change)="setYear(+$any($event.target).value)">
            @for (option of years; track option) {
              <option [value]="option" [selected]="option === year()">{{ option }}-{{ (option + 1) % 100 }}</option>
            }
          </select>
        </label>
        <label class="field">
          <span class="field__label">From</span>
          <select [value]="from()" (change)="from.set($any($event.target).value)">
            @for (currency of currencies(); track currency.code) {
              <option [value]="currency.code" [selected]="currency.code === from()">{{ currency.code }}</option>
            }
          </select>
        </label>
        <span class="cr-arrow" aria-hidden="true">→</span>
        <label class="field">
          <span class="field__label">To</span>
          <select [value]="to()" (change)="to.set($any($event.target).value)">
            @for (currency of currencies(); track currency.code) {
              <option [value]="currency.code" [selected]="currency.code === to()">{{ currency.code }}</option>
            }
          </select>
        </label>
        @if (canManage) {
          <button type="button" class="btn" [disabled]="busy() || !lastRate()" (click)="fillMissing()" title="Give every empty month the latest rate entered">Fill empty months</button>
        }
      </div>
      <p class="cr-sub">1 {{ from() }} = rate × {{ to() }}. A {{ to() }} → {{ from() }} conversion uses 1 ÷ rate, so enter each pair once.</p>

      @if (loaded()) {
        <div class="cr-grid">
          @for (row of rows(); track row.month) {
            <div class="cr-month" [class.cr-month--missing]="!row.saved">
              <div class="cr-month__h"><b>{{ row.label }}</b>@if (row.saved && canManage) {<button type="button" class="btn btn--link btn--sm" (click)="remove(row)">Clear</button>}</div>
              <input
                type="number"
                min="0"
                step="0.0001"
                [attr.aria-label]="row.label + ' rate'"
                [value]="row.saved?.rate ?? ''"
                [placeholder]="row.carried ? row.carried.rate + ' (carried)' : 'No rate'"
                [disabled]="!canManage || busy()"
                (change)="save(row, $any($event.target).value)"
              />
              <span class="cr-note" [class.cr-note--ok]="!!row.saved" [class.cr-note--warn]="!row.saved && !row.carried">
                {{ row.saved ? 'Saved' : row.carried ? 'Uses ' + monthName(row.carried.month) + ' rate' : 'No rate yet: conversions are skipped' }}
              </span>
            </div>
          }
        </div>
      } @else {
        <gggs-skeleton [lines]="4" />
      }
      @if (error()) {
        <p class="alert alert--danger" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i><span>{{ error() }}</span></p>
      }
    </section>
  `,
})
export class CurrencyRatesPage {
  private readonly api = inject(MasterDataApi);

  protected readonly canManage = inject(PermissionStore).has('master-data.lookup.manage');
  protected readonly years = Array.from({ length: 6 }, (_, index) => currentFinancialYear() - 3 + index);
  protected readonly year = signal(currentFinancialYear());
  protected readonly from = signal('USD');
  protected readonly to = signal('INR');
  protected readonly currencies = signal<readonly LookupValue[]>([]);
  /** This year's rates plus the previous year's, so April can carry March's rate. */
  private readonly rates = signal<readonly CurrencyRateItem[]>([]);
  protected readonly loaded = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  private readonly pair = computed(() => this.rates().filter((rate) => rate.fromCurrency === this.from() && rate.toCurrency === this.to()));

  protected readonly rows = computed<MonthRow[]>(() => {
    const start = this.year();
    const pair = [...this.pair()].sort((a, b) => a.month.localeCompare(b.month));
    return Array.from({ length: 12 }, (_, index) => {
      const date = new Date(start, 3 + index, 1);
      const month = monthIso(date.getFullYear(), date.getMonth());
      const saved = pair.find((rate) => rate.month === month) ?? null;
      const carried = saved ? null : ([...pair].reverse().find((rate) => rate.month < month) ?? null);
      return { month, label: date.toLocaleDateString('en-GB', { month: 'long', year: 'numeric' }), saved, carried };
    });
  });

  protected readonly lastRate = computed(() => [...this.pair()].sort((a, b) => b.month.localeCompare(a.month))[0] ?? null);

  constructor() {
    void this.api.values(LOOKUP_LISTS.currency).then((rows) => this.currencies.set(rows), () => undefined);
    void this.load();
  }

  protected monthName(iso: string): string {
    const [year, month] = iso.split('-').map(Number);
    return new Date(year!, month! - 1, 1).toLocaleDateString('en-GB', { month: 'short', year: 'numeric' });
  }

  protected setYear(year: number): void {
    this.year.set(year);
    void this.load();
  }

  protected async save(row: MonthRow, value: string): Promise<void> {
    const rate = Number(value);
    if (!value || !(rate > 0)) {
      return;
    }

    await this.run(async () => {
      const saved = await this.api.saveCurrencyRate({ month: row.month, fromCurrency: this.from(), toCurrency: this.to(), rate });
      this.rates.update((rates) => [...rates.filter((one) => one.id !== saved.id), saved]);
    }, 'The rate could not be saved.');
  }

  protected async remove(row: MonthRow): Promise<void> {
    const saved = row.saved;
    if (!saved) {
      return;
    }

    await this.run(async () => {
      await this.api.removeCurrencyRate(saved.id);
      this.rates.update((rates) => rates.filter((one) => one.id !== saved.id));
    }, 'The rate could not be cleared.');
  }

  protected async fillMissing(): Promise<void> {
    const last = this.lastRate();
    if (!last) {
      return;
    }

    await this.run(async () => {
      for (const row of this.rows().filter((one) => !one.saved)) {
        const saved = await this.api.saveCurrencyRate({ month: row.month, fromCurrency: this.from(), toCurrency: this.to(), rate: (row.carried ?? last).rate });
        this.rates.update((rates) => [...rates, saved]);
      }
    }, 'Some months could not be filled.');
  }

  private async run(action: () => Promise<void>, fallback: string): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await action();
    } catch (error) {
      this.error.set(error instanceof ApiError ? error.message : fallback);
    } finally {
      this.busy.set(false);
    }
  }

  private async load(): Promise<void> {
    this.loaded.set(false);
    try {
      const [previous, current] = await Promise.all([this.api.currencyRates(this.year() - 1), this.api.currencyRates(this.year())]);
      this.rates.set([...previous, ...current]);
    } catch (error) {
      this.error.set(error instanceof ApiError ? error.message : 'The rates could not be loaded.');
    } finally {
      this.loaded.set(true);
    }
  }
}
