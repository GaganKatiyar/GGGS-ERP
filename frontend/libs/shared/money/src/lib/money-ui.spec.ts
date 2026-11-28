import { describe, expect, it } from 'vitest';
import { pairLines, slipAmount } from './money-ui';

describe('slipAmount', () => {
  it('prints lakh grouping with two decimals and no currency sign', () => {
    expect(slipAmount(133240)).toBe('1,33,240.00');
    expect(slipAmount(35)).toBe('35.00');
  });

  it('leaves missing amounts blank, and zero blank only when asked', () => {
    expect(slipAmount(null)).toBe('');
    expect(slipAmount(undefined)).toBe('');
    expect(slipAmount(0)).toBe('0.00');
    expect(slipAmount(0, true)).toBe('');
  });
});

describe('pairLines', () => {
  const line = (code: string) => ({ code, name: code, amount: 1 });

  it('runs to the longer list, leaving the shorter side empty', () => {
    const rows = pairLines([line('BASIC'), line('HRA'), line('SPECIAL')], [line('PF')]);
    expect(rows.length).toBe(3);
    expect(rows[0].deduction?.code).toBe('PF');
    expect(rows[2].earning?.code).toBe('SPECIAL');
    expect(rows[2].deduction).toBeUndefined();
  });
});
