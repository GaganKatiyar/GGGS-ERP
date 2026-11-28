import { ApiError } from '@gggs/core/http';
import type { BookingCategory, BookingMilestone, BookingStatus, EngagementModel, MilestoneDueRule } from '@gggs/shared/models';

/** The API's message when there is one, otherwise the fallback. */
export function message(error: unknown, fallback: string): string {
  return error instanceof ApiError ? error.message : fallback;
}

export const STATUS_LABEL: Readonly<Record<BookingStatus, string>> = {
  Draft: 'Draft',
  Submitted: 'Pending approval',
  Returned: 'Returned',
  Approved: 'Approved',
  Rejected: 'Rejected',
};

export const CATEGORY_TEXT: Readonly<Record<BookingCategory, string>> = {
  NN: 'New customer, new project',
  EN: 'Existing customer, new project',
  EE: 'Existing customer and project',
};

export const MODEL_LABEL: Readonly<Record<EngagementModel, string>> = {
  FixedPrice: 'Fixed price',
  TimeAndMaterial: 'Time & material',
};

export const DUE_RULES: readonly { readonly value: MilestoneDueRule; readonly label: string }[] = [
  { value: 'Immediate', label: 'Immediate' },
  { value: 'MilestoneStart', label: 'Milestone start' },
  { value: 'MilestoneCompletion', label: 'Milestone completion' },
  { value: 'SpecificDate', label: 'Specific date' },
];

export function dueRuleLabel(rule: MilestoneDueRule): string {
  return DUE_RULES.find((item) => item.value === rule)?.label ?? rule;
}

/** "2026-11-23" as "23 Nov 2026". */
export function shortDate(iso: string | null | undefined): string {
  if (!iso) {
    return '—';
  }

  const [year = 1970, month = 1, day = 1] = iso.slice(0, 10).split('-').map(Number);
  return new Date(year, month - 1, day).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
}

/** Today in the browser's calendar, as the API's date strings are. */
export function today(): string {
  const now = new Date();
  return `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}-${String(now.getDate()).padStart(2, '0')}`;
}

/** The financial year (April to March) and quarter of a date: "2026-27 · Q3". */
export function fiscalLabel(iso: string | null | undefined): string {
  if (!iso) {
    return '—';
  }

  const [year = 1970, month = 1] = iso.split('-').map(Number);
  const start = month >= 4 ? year : year - 1;
  const quarter = Math.floor(((month + 8) % 12) / 3) + 1;
  return `${start}-${String(start + 1).slice(2)} · Q${quarter}`;
}

/** The April-start year a date falls in. */
export function fiscalYearOf(iso: string): number {
  const [year = 1970, month = 1] = iso.split('-').map(Number);
  return month >= 4 ? year : year - 1;
}

/** Whole months from start to end, counting a part month. */
export function monthsBetween(start: string | null, end: string | null): number {
  if (!start || !end || end < start) {
    return 0;
  }

  const [sy = 0, sm = 1, sd = 1] = start.split('-').map(Number);
  const [ey = 0, em = 1, ed = 1] = end.split('-').map(Number);
  return Math.max(0, (ey - sy) * 12 + em - sm + (ed >= sd ? 1 : 0));
}

export function categoryOf(existingCustomer: boolean, existingProject: boolean): BookingCategory {
  return !existingCustomer ? 'NN' : existingProject ? 'EE' : 'EN';
}

/** An amount in its own currency: "$680,000" or "₹18,50,000". */
export function money(value: number | null | undefined, currency: string): string {
  const amount = value ?? 0;
  const locale = currency === 'INR' ? 'en-IN' : 'en-US';
  try {
    return amount.toLocaleString(locale, { style: 'currency', currency, maximumFractionDigits: 0 });
  } catch {
    return `${currency} ${amount.toLocaleString(locale, { maximumFractionDigits: 0 })}`;
  }
}

/** A compact amount for totals and tables: "$1.24M", "$42.0K", "₹24.50L", "₹1.20Cr". */
export function compact(value: number | null | undefined, currency: string): string {
  if (value === null || value === undefined) {
    return '—';
  }

  if (currency === 'INR') {
    if (Math.abs(value) >= 1e7) {
      return `₹${(value / 1e7).toFixed(2)}Cr`;
    }

    return Math.abs(value) >= 1e5 ? `₹${(value / 1e5).toFixed(2)}L` : `₹${Math.round(value).toLocaleString('en-IN')}`;
  }

  const sign = currency === 'USD' ? '$' : `${currency} `;
  if (Math.abs(value) >= 1e6) {
    return `${sign}${(value / 1e6).toFixed(2)}M`;
  }

  return Math.abs(value) >= 1e3 ? `${sign}${(value / 1e3).toFixed(1)}K` : `${sign}${Math.round(value)}`;
}

export function initials(name: string | null | undefined): string {
  return (name ?? '')
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((part) => part[0])
    .join('')
    .toUpperCase();
}

/** Sum of the fixed-price shares, rounded to cents of a percent. */
export function shareTotal(milestones: readonly Pick<BookingMilestone, 'sharePercent'>[]): number {
  return Math.round(milestones.reduce((sum, milestone) => sum + (milestone.sharePercent ?? 0), 0) * 100) / 100;
}

/** Days from an ISO date (or timestamp) to today. */
export function daysSince(iso: string | null | undefined): number {
  if (!iso) {
    return 0;
  }

  const then = new Date(iso.length === 10 ? `${iso}T00:00:00` : iso);
  return Math.max(0, Math.floor((Date.now() - then.getTime()) / 86_400_000));
}

/** Saves rows as a CSV file. */
export function downloadCsv(fileName: string, rows: readonly (readonly (string | number | null)[])[]): void {
  const cell = (value: string | number | null): string => {
    const text = value === null ? '' : `${value}`;
    return /[",\n]/.test(text) ? `"${text.replace(/"/g, '""')}"` : text;
  };
  saveBlob(fileName, new Blob([rows.map((row) => row.map(cell).join(',')).join('\n')], { type: 'text/csv' }));
}

export function saveBlob(fileName: string, blob: Blob): void {
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = fileName;
  anchor.click();
  URL.revokeObjectURL(url);
}

/** "1.2 MB" style sizes. */
export function fileSize(bytes: number): string {
  if (bytes >= 1_048_576) {
    return `${(bytes / 1_048_576).toFixed(1)} MB`;
  }

  return bytes >= 1024 ? `${Math.round(bytes / 1024)} KB` : `${bytes} B`;
}
