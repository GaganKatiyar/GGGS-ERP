import { describe, expect, it } from 'vitest';
import { csvCell } from './csv';

describe('csvCell', () => {
  it('quotes every value, doubling the quotes inside it', () => {
    expect(csvCell('Acme, "West"')).toBe('"Acme, ""West"""');
    expect(csvCell(null)).toBe('""');
    expect(csvCell(12)).toBe('"12"');
  });

  it('stops typed text from running as a formula', () => {
    for (const text of ['=HYPERLINK("http://x")', '+cmd', '-2+3', '@SUM(A1)', '\t=1', '\r=1']) {
      expect(csvCell(text).startsWith(`"'`), text).toBe(true);
    }
  });

  it('leaves numbers as numbers, below zero too', () => {
    expect(csvCell(-5)).toBe('"-5"');
    expect(csvCell('-1,250.50')).toBe('"-1,250.50"');
    expect(csvCell('-12%')).toBe('"-12%"');
    expect(csvCell('-')).toBe('"-"');
  });
});
