import { ApiError } from '@gggs/core/http';
import type { BillingRequestStatus, BillingTriggerState, InvoiceStatus } from '@gggs/shared/models';
import { formatMoney } from '@gggs/shared/money';

/** What each billing state reads as, the same on every screen. */
export const STATE_LABEL: Record<BillingTriggerState, string> = {
  NotDue: 'Not due yet',
  Ready: 'Ready to raise',
  PendingApproval: 'Waiting for approval',
  Returned: 'Returned to PM',
  Approved: 'Approved · to invoice',
  Invoiced: 'Invoice drafted',
  Sent: 'Sent',
  Paid: 'Paid',
};

/** The status mark's tone: b-st--ok, b-st--warn, ... */
export const STATE_TONE: Record<BillingTriggerState, string> = {
  NotDue: 'idle',
  Ready: 'ready',
  PendingApproval: 'wait',
  Returned: 'crit',
  Approved: 'ok',
  Invoiced: 'draft',
  Sent: 'info',
  Paid: 'paid',
};

export const REQUEST_LABEL: Record<BillingRequestStatus, string> = {
  PendingApproval: 'Waiting for approval',
  Approved: 'Approved · to invoice',
  Returned: 'Returned to PM',
  Rejected: 'Rejected',
  Invoiced: 'Invoiced',
};

export const INVOICE_LABEL: Record<InvoiceStatus, string> = {
  Draft: 'Draft',
  PendingApproval: 'Awaiting approval',
  Sent: 'Sent',
  Paid: 'Paid',
  Cancelled: 'Cancelled',
};

export const MODEL_LABEL: Record<string, string> = {
  FixedPrice: 'Fixed price',
  Milestone: 'Milestone',
  TimeAndMaterial: 'Time & material',
};

export const isTimeBased = (billingType: string) => billingType === 'TimeAndMaterial';

export const money = (amount: number | null | undefined, currency: string, digits = 0) => formatMoney(amount, currency, digits);

export const message = (error: unknown, fallback: string) => (error instanceof ApiError ? error.message : fallback);

const dates = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
const shortDates = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short' });

/** "31 Oct 2026" from an ISO date, read as a calendar day (no time zone shift). */
export function day(iso: string | null | undefined): string {
  if (!iso) {
    return '—';
  }
  const [year, month, date] = iso.slice(0, 10).split('-').map(Number);
  return dates.format(new Date(year, month - 1, date));
}

/** "1 Oct – 31 Oct 2026". */
export function period(from: string | null | undefined, to: string | null | undefined): string {
  if (!from || !to) {
    return day(to ?? from);
  }
  const [year, month, date] = from.slice(0, 10).split('-').map(Number);
  return `${shortDates.format(new Date(year, month - 1, date))} – ${day(to)}`;
}

export const hours = (value: number | null | undefined) => (value === null || value === undefined ? '—' : `${Number(value.toFixed(2))} h`);
