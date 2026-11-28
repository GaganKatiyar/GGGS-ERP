import type { CurrencyRateItem, InvoiceListItem } from '@gggs/shared/models';
import { describe, expect, it } from 'vitest';
import { type InboxFilter, RateBook, filterInbox, fiscalYearOf, inboxStatus, outstandingOf, pastDueDays, receivedOf, totalOf } from './invoice-inbox';

const item = (changes: Partial<InvoiceListItem>): InvoiceListItem => ({
  id: 'i',
  number: 'AST/2611/0001',
  projectId: 'p1',
  projectCode: 'AST_DPS',
  projectName: 'Data platform support',
  customerName: 'Aster Retail Inc.',
  currency: 'USD',
  invoiceDate: '2026-11-02',
  dueDate: '2026-11-17',
  amount: 1000,
  taxAmount: 0,
  status: 'Sent',
  isOverdue: false,
  ...changes,
});

const rate = (fromCurrency: string, month: string, value: number): CurrencyRateItem => ({ id: fromCurrency + month, month, fromCurrency, toCurrency: 'INR', rate: value });
const all: InboxFilter = { mode: 'month', fiscalYear: 2026, month: 0, from: '', to: '', department: '', company: '', customer: '', project: '', status: '', type: '', search: '' };

describe('invoice inbox', () => {
  it('reads the status with generated, overdue and paid', () => {
    expect(inboxStatus(item({ status: 'Draft' }))).toBe('Created');
    expect(inboxStatus(item({ status: 'Draft', issuedOn: '2026-11-02' }))).toBe('Generated');
    expect(inboxStatus(item({ isOverdue: true }))).toBe('Past due');
    expect(inboxStatus(item({ status: 'Paid' }))).toBe('Received');
    expect(inboxStatus(item({ receivedAmount: 400 }))).toBe('Partial received');
    expect(inboxStatus(item({ isDisputed: true, isOverdue: true }))).toBe('Disputed');
    expect(inboxStatus(item({ status: 'Paid', receivedAmount: 990, writtenOffAmount: 10 }))).toBe('Received with write-off');
    expect(inboxStatus(item({ status: 'Paid', receivedAmount: 0, writtenOffAmount: 1000 }))).toBe('Write-off');
    expect(inboxStatus(item({ status: 'Paid', receivedAmount: 1100, outstanding: -100 }))).toBe('Excess received');
  });

  it('works out totals, received and days past due', () => {
    const paid = item({ status: 'Paid', amount: 1000, taxAmount: 180, creditedAmount: 80 });
    expect(totalOf(paid)).toBe(1100);
    expect(receivedOf(paid)).toBe(1100);
    expect(receivedOf(item({}))).toBe(0);
    expect(receivedOf(item({ receivedAmount: 400 }))).toBe(400);
    expect(outstandingOf(item({ receivedAmount: 400, outstanding: 600 }))).toBe(600);
    expect(outstandingOf(item({ status: 'Draft' }))).toBe(0);
    expect(pastDueDays(item({ isOverdue: true, dueDate: '2026-11-17' }), '2026-11-27')).toBe(10);
  });

  it('places dates in the April-to-March financial year', () => {
    expect(fiscalYearOf('2026-04-01')).toBe(2026);
    expect(fiscalYearOf('2027-03-31')).toBe(2026);
  });

  it('converts with the month rate, falling back to the latest earlier month', () => {
    const book = new RateBook([rate('USD', '2026-10-01', 95.5), rate('CAD', '2026-10-01', 68)]);
    expect(book.convert(100, 'USD', '2026-11-02')).toEqual({ usd: 100, inr: 9550 });
    expect(book.convert(9550, 'INR', '2026-10-15')).toEqual({ usd: 100, inr: 9550 });
    expect(book.convert(100, 'CAD', '2026-10-15').usd).toBeCloseTo(71.2, 1);
    expect(book.convert(100, 'USD', '2026-09-30').inr).toBeNull();
  });

  it('filters by month, status, type and search', () => {
    const items = [item({ id: 'a' }), item({ id: 'b', invoiceDate: '2026-10-31', status: 'Paid' }), item({ id: 'c', throughPartner: true, customerName: 'Northwind Retail' })];
    expect(filterInbox(items, { ...all, month: 11 }).map((row) => row.id)).toEqual(['a', 'c']);
    expect(filterInbox(items, { ...all, status: 'Received' }).map((row) => row.id)).toEqual(['b']);
    expect(filterInbox(items, { ...all, type: 'Partner' }).map((row) => row.id)).toEqual(['c']);
    expect(filterInbox(items, { ...all, search: 'northwind' }).map((row) => row.id)).toEqual(['c']);
    expect(filterInbox(items, { ...all, mode: 'period', from: '2026-10-01', to: '2026-10-31' }).map((row) => row.id)).toEqual(['b']);
  });
});
