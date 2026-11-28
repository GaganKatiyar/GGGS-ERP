import { describe, expect, it } from 'vitest';
import { addDays, amountInWords, daysBetween, longDate, paperDate, plainAmount, totalsOf } from './invoice-paper-data';

describe('invoice paper', () => {
  it('spells amounts the way the invoice prints them', () => {
    expect(amountInWords(5000, 'USD')).toBe('US Dollars Five Thousand only');
    expect(amountInWords(18400, 'USD')).toBe('US Dollars Eighteen Thousand Four Hundred only');
    expect(amountInWords(2120, 'CAD')).toBe('Canadian Dollars Two Thousand One Hundred Twenty only');
    expect(amountInWords(946832, 'INR')).toBe('Indian Rupees Nine Lakh Forty Six Thousand Eight Hundred Thirty Two only');
    expect(amountInWords(12345678.5, 'INR')).toBe('Indian Rupees One Crore Twenty Three Lakh Forty Five Thousand Six Hundred Seventy Eight and Paise Fifty only');
  });

  it('formats amounts and dates', () => {
    expect(plainAmount(802400, 'INR')).toBe('8,02,400.00');
    expect(plainAmount(18400, 'USD')).toBe('18,400.00');
    expect(paperDate('2026-10-30')).toBe('30-Oct-2026');
    expect(longDate('2026-11-14')).toBe('November 14, 2026');
    expect(daysBetween('2026-10-30', '2026-11-14')).toBe(15);
    expect(addDays('2026-11-27', 30)).toBe('2026-12-27');
  });

  it('adds tax by mode', () => {
    const lines = [
      { description: 'Developer', quantity: 70, unit: 'Man Hours', rate: 2800 },
      { description: 'Travel', quantity: 1, unit: 'Fixed', rate: 4400 },
    ];
    expect(totalsOf({ lines, taxMode: 'None' })).toEqual({ subtotal: 200400, taxes: [], total: 200400 });
    expect(totalsOf({ lines, taxMode: 'Igst' }).total).toBe(236472);
    const split = totalsOf({ lines, taxMode: 'CgstSgst' });
    expect(split.taxes.map((tax) => tax.amount)).toEqual([18036, 18036]);
    expect(totalsOf({ lines, taxMode: 'None', taxAmount: 500 }).total).toBe(200900);
  });
});
