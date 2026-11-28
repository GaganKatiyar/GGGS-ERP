import type { InvoiceDocument, InvoiceTaxMode } from '@gggs/shared/models';

/** Everything the printed invoice shows. Built from a saved invoice, or live from the editor. */
export interface InvoicePaperData {
  readonly heading: string;
  readonly number: string;
  readonly invoiceDate: string;
  readonly dueDate?: string;
  readonly currency: string;
  readonly from?: { readonly name: string; readonly lines: readonly string[]; readonly gstin?: string; readonly pan?: string };
  readonly to: { readonly name: string; readonly lines: readonly string[]; readonly attention?: string; readonly taxId?: string; readonly forCustomer?: string };
  readonly poNumber?: string;
  readonly poDate?: string;
  readonly title?: string;
  readonly period?: string;
  readonly lines: readonly { readonly description: string; readonly quantity: number; readonly unit?: string | null; readonly rate: number }[];
  readonly taxMode: InvoiceTaxMode;
  /** Tax already worked out (an older invoice with a tax rate of its own); otherwise from the tax mode. */
  readonly taxAmount?: number;
  readonly paymentInstructions?: string;
  readonly notes?: string;
}

export interface PaperTotals {
  readonly subtotal: number;
  readonly taxes: readonly { readonly label: string; readonly amount: number }[];
  readonly total: number;
}

const ONES = ['', 'One', 'Two', 'Three', 'Four', 'Five', 'Six', 'Seven', 'Eight', 'Nine', 'Ten', 'Eleven', 'Twelve', 'Thirteen', 'Fourteen', 'Fifteen', 'Sixteen', 'Seventeen', 'Eighteen', 'Nineteen'];
const TENS = ['', '', 'Twenty', 'Thirty', 'Forty', 'Fifty', 'Sixty', 'Seventy', 'Eighty', 'Ninety'];
const CURRENCY_WORDS: Record<string, readonly [string, string]> = {
  USD: ['US Dollars', 'Cents'],
  INR: ['Indian Rupees', 'Paise'],
  CAD: ['Canadian Dollars', 'Cents'],
  AUD: ['Australian Dollars', 'Cents'],
  GBP: ['Pounds Sterling', 'Pence'],
  EUR: ['Euros', 'Cents'],
  AED: ['UAE Dirhams', 'Fils'],
  SGD: ['Singapore Dollars', 'Cents'],
};
const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
export const TAX_RATE = 0.18;

function hundreds(value: number): string {
  let rest = value;
  const parts: string[] = [];
  if (rest >= 100) {
    parts.push(`${ONES[Math.floor(rest / 100)]} Hundred`);
    rest %= 100;
  }
  if (rest >= 20) {
    parts.push(TENS[Math.floor(rest / 10)] + (rest % 10 ? ` ${ONES[rest % 10]}` : ''));
  } else if (rest > 0) {
    parts.push(ONES[rest]);
  }
  return parts.join(' ');
}

function spell(value: number, scale: readonly (readonly [number, string])[]): string {
  if (value === 0) {
    return 'Zero';
  }
  let rest = value;
  const parts: string[] = [];
  for (const [size, name] of scale) {
    if (rest >= size) {
      parts.push(`${spell(Math.floor(rest / size), scale)} ${name}`);
      rest %= size;
    }
  }
  if (rest) {
    parts.push(hundreds(rest));
  }
  return parts.join(' ');
}

/** "US Dollars Five Thousand only"; rupees count in lakh and crore. */
export function amountInWords(amount: number, currency: string): string {
  const [name, minor] = CURRENCY_WORDS[currency] ?? [currency, 'Cents'];
  const scale: readonly (readonly [number, string])[] =
    currency === 'INR'
      ? [
          [1e7, 'Crore'],
          [1e5, 'Lakh'],
          [1e3, 'Thousand'],
        ]
      : [
          [1e9, 'Billion'],
          [1e6, 'Million'],
          [1e3, 'Thousand'],
        ];
  const absolute = Math.round(Math.abs(amount) * 100);
  const whole = Math.floor(absolute / 100);
  const cents = absolute % 100;
  return `${name} ${spell(whole, scale)}${cents ? ` and ${minor} ${spell(cents, scale)}` : ''} only`;
}

/** 5,000.00 (or 5,00,000.00 for rupees). */
export function plainAmount(amount: number, currency: string): string {
  return amount.toLocaleString(currency === 'INR' ? 'en-IN' : 'en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
}

/** 30-Oct-2026 */
export function paperDate(iso: string | null | undefined): string {
  if (!iso) {
    return '-';
  }
  const [year, month, day] = iso.slice(0, 10).split('-').map(Number);
  return `${String(day).padStart(2, '0')}-${MONTHS[month - 1].slice(0, 3)}-${year}`;
}

/** November 14, 2026 */
export function longDate(iso: string | null | undefined): string {
  if (!iso) {
    return '-';
  }
  const [year, month, day] = iso.slice(0, 10).split('-').map(Number);
  return `${MONTHS[month - 1]} ${String(day).padStart(2, '0')}, ${year}`;
}

export function daysBetween(fromIso: string, toIso: string): number {
  const at = (iso: string) => {
    const [year, month, day] = iso.slice(0, 10).split('-').map(Number);
    return Date.UTC(year, month - 1, day);
  };
  return Math.round((at(toIso) - at(fromIso)) / 86_400_000);
}

export function addDays(iso: string, days: number): string {
  const [year, month, day] = iso.slice(0, 10).split('-').map(Number);
  return new Date(Date.UTC(year, month - 1, day + days)).toISOString().slice(0, 10);
}

export const lineAmount = (line: { quantity: number; rate: number }): number => Math.round((Number(line.quantity) || 0) * (Number(line.rate) || 0) * 100) / 100;

export function totalsOf(paper: Pick<InvoicePaperData, 'lines' | 'taxMode' | 'taxAmount'>): PaperTotals {
  const subtotal = Math.round(paper.lines.reduce((sum, line) => sum + lineAmount(line), 0) * 100) / 100;
  const tax = Math.round(subtotal * TAX_RATE * 100) / 100;
  const taxes =
    paper.taxMode === 'Igst'
      ? [{ label: 'IGST @ 18%', amount: tax }]
      : paper.taxMode === 'CgstSgst'
        ? [
            { label: 'CGST @ 9%', amount: Math.round((tax / 2) * 100) / 100 },
            { label: 'SGST @ 9%', amount: tax - Math.round((tax / 2) * 100) / 100 },
          ]
        : paper.taxAmount
          ? [{ label: 'Tax', amount: paper.taxAmount }]
          : [];
  return { subtotal, taxes, total: Math.round((subtotal + taxes.reduce((sum, item) => sum + item.amount, 0)) * 100) / 100 };
}

/** A saved invoice as it prints. */
export function paperFromDocument(doc: InvoiceDocument): InvoicePaperData {
  const primary = doc.contacts.find((contact) => contact.isPrimary) ?? doc.contacts[0];
  return {
    heading: 'INVOICE',
    number: doc.invoice.number,
    invoiceDate: doc.invoice.invoiceDate,
    dueDate: doc.invoice.dueDate,
    currency: doc.currency,
    from: doc.from ? { name: doc.from.legalName || doc.from.name, lines: doc.from.addressLines, gstin: doc.from.taxId, pan: doc.from.pan } : undefined,
    to: { name: doc.to.name, lines: doc.to.addressLines, attention: primary?.name, taxId: doc.to.taxId, forCustomer: doc.billedThroughPartner ? doc.customerName : undefined },
    poNumber: doc.poNumber,
    poDate: doc.poDate,
    title: doc.title,
    period: doc.invoice.periodFrom ? `${longPeriodDate(doc.invoice.periodFrom)} - ${longPeriodDate(doc.invoice.periodTo ?? doc.invoice.periodFrom)}` : undefined,
    lines: (doc.invoice.lines ?? []).map((line) => ({ description: line.description, quantity: line.quantity, unit: line.unit, rate: line.rate })),
    taxMode: doc.taxMode ?? 'None',
    taxAmount: doc.taxMode && doc.taxMode !== 'None' ? undefined : doc.invoice.taxAmount,
    paymentInstructions: doc.paymentInstructions,
    notes: doc.invoice.notes,
  };
}

/** Oct 16, 2026 */
export function longPeriodDate(iso: string): string {
  const [year, month, day] = iso.slice(0, 10).split('-').map(Number);
  return `${MONTHS[month - 1].slice(0, 3)} ${String(day).padStart(2, '0')}, ${year}`;
}
