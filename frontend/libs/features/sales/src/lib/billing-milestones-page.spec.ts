import { describe, expect, it } from 'vitest';
import { BILLING_LABEL, addDays, monthEnd } from './billing-milestones-page';

describe('billing milestones', () => {
  it('works out the month end and the 90-day window', () => {
    expect(monthEnd('2026-11-24')).toBe('2026-11-30');
    expect(monthEnd('2027-02-03')).toBe('2027-02-28');
    expect(addDays('2026-11-24', 90)).toBe('2027-02-22');
  });

  it('names every billing state', () => {
    expect(BILLING_LABEL.ReadyToBill).toBe('Ready to bill');
    expect(BILLING_LABEL.NotApproved).toBe('Not approved');
  });
});
