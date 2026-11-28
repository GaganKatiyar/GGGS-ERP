import type { CurrencyRateItem, InvoiceListItem } from '@gggs/shared/models';

/** What the inbox calls an invoice's state: the stored status read with generated, overdue and credited. */
export type InboxStatus =
  | 'Created'
  | 'Generated'
  | 'Waiting approval'
  | 'Sent'
  | 'Partial received'
  | 'Past due'
  | 'Disputed'
  | 'Received'
  | 'Received with write-off'
  | 'Write-off'
  | 'Excess received'
  | 'Cancelled';

export const INBOX_STATUSES: readonly InboxStatus[] = [
  'Created',
  'Generated',
  'Waiting approval',
  'Sent',
  'Partial received',
  'Past due',
  'Disputed',
  'Received',
  'Received with write-off',
  'Write-off',
  'Excess received',
  'Cancelled',
];

export interface InboxFilter {
  readonly mode: 'month' | 'period';
  /** Financial year by its first calendar year: 2026 is April 2026 to March 2027. */
  readonly fiscalYear: number;
  /** 1–12, or 0 for the whole year. */
  readonly month: number;
  readonly from: string;
  readonly to: string;
  readonly department: string;
  readonly company: string;
  readonly customer: string;
  readonly project: string;
  readonly status: InboxStatus | '';
  readonly type: '' | 'Direct' | 'Partner';
  readonly search: string;
}

export interface Converted {
  readonly usd: number | null;
  readonly inr: number | null;
}

export function inboxStatus(item: InvoiceListItem): InboxStatus {
  switch (item.status) {
    case 'Draft':
      return item.issuedOn ? 'Generated' : 'Created';
    case 'PendingApproval':
      return 'Waiting approval';
    case 'Sent':
      return item.isDisputed ? 'Disputed' : item.isOverdue ? 'Past due' : (item.receivedAmount ?? 0) > 0 ? 'Partial received' : 'Sent';
    case 'Paid':
      if ((item.writtenOffAmount ?? 0) > 0) {
        return (item.receivedAmount ?? 0) > 0 ? 'Received with write-off' : 'Write-off';
      }
      return (item.outstanding ?? 0) < 0 ? 'Excess received' : 'Received';
    default:
      return 'Cancelled';
  }
}

export function fiscalYearOf(iso: string): number {
  const [year, month] = iso.slice(0, 7).split('-').map(Number);
  return month >= 4 ? year : year - 1;
}

/** Invoice total with tax, less credit notes. */
export function totalOf(item: InvoiceListItem): number {
  return Math.round((item.amount + item.taxAmount - (item.creditedAmount ?? 0)) * 100) / 100;
}

/** Settled by payments; an older invoice marked paid without payments counts in full. */
export function receivedOf(item: InvoiceListItem): number {
  return item.receivedAmount ?? (item.status === 'Paid' ? totalOf(item) : 0);
}

/** Still to collect, never below zero. */
export function outstandingOf(item: InvoiceListItem): number {
  if (item.status === 'Cancelled' || item.status === 'Draft' || item.status === 'PendingApproval') {
    return 0;
  }
  return Math.max(0, item.outstanding ?? totalOf(item) - receivedOf(item) - (item.writtenOffAmount ?? 0));
}

export function pastDueDays(item: InvoiceListItem, today: string): number {
  if (!item.isOverdue || !item.dueDate) {
    return 0;
  }
  const at = (iso: string) => {
    const [year, month, day] = iso.slice(0, 10).split('-').map(Number);
    return Date.UTC(year, month - 1, day);
  };
  return Math.max(0, Math.round((at(today) - at(item.dueDate)) / 86_400_000));
}

/** Rates to INR by currency and month, each month falling back to the latest earlier one. */
export class RateBook {
  private readonly byCurrency = new Map<string, { month: string; rate: number }[]>();

  constructor(rates: readonly CurrencyRateItem[]) {
    for (const rate of rates) {
      if (rate.toCurrency !== 'INR') {
        continue;
      }
      const list = this.byCurrency.get(rate.fromCurrency) ?? [];
      list.push({ month: rate.month.slice(0, 7), rate: rate.rate });
      this.byCurrency.set(rate.fromCurrency, list);
    }
    this.byCurrency.forEach((list) => list.sort((first, second) => first.month.localeCompare(second.month)));
  }

  toInr(currency: string, onIso: string): number | null {
    if (currency === 'INR') {
      return 1;
    }
    const month = onIso.slice(0, 7);
    const list = this.byCurrency.get(currency) ?? [];
    let found: number | null = null;
    for (const entry of list) {
      if (entry.month <= month) {
        found = entry.rate;
      }
    }
    return found;
  }

  convert(amount: number, currency: string, onIso: string): Converted {
    const toInr = this.toInr(currency, onIso);
    const usdToInr = this.toInr('USD', onIso);
    const inr = toInr === null ? null : amount * toInr;
    return { inr, usd: currency === 'USD' ? amount : inr !== null && usdToInr ? inr / usdToInr : null };
  }
}

export function filterInbox(items: readonly InvoiceListItem[], filter: InboxFilter): readonly InvoiceListItem[] {
  const term = filter.search.trim().toLowerCase();
  return items.filter((item) => {
    const inPeriod =
      filter.mode === 'month'
        ? fiscalYearOf(item.invoiceDate) === filter.fiscalYear && (!filter.month || Number(item.invoiceDate.slice(5, 7)) === filter.month)
        : (!filter.from || item.invoiceDate >= filter.from) && (!filter.to || item.invoiceDate <= filter.to);
    return (
      inPeriod &&
      (!filter.department || item.departmentName === filter.department) &&
      (!filter.company || item.companyName === filter.company) &&
      (!filter.customer || item.customerName === filter.customer) &&
      (!filter.project || item.projectId === filter.project) &&
      (!filter.status || inboxStatus(item) === filter.status) &&
      (!filter.type || (filter.type === 'Partner') === !!item.throughPartner) &&
      (!term || `${item.number} ${item.customerName ?? ''} ${item.projectCode} ${item.projectName} ${item.title ?? ''}`.toLowerCase().includes(term))
    );
  });
}
