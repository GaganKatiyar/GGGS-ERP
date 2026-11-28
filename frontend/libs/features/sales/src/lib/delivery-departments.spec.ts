import { describe, expect, it } from 'vitest';
import { isDeliveryUnit } from './delivery-departments';

describe('delivery departments', () => {
  it('recognises the delivery business unit by its code or name', () => {
    expect(isDeliveryUnit({ code: 'DEL', name: 'Delivery' })).toBe(true);
    expect(isDeliveryUnit({ code: 'BU-07', name: 'Global Delivery' })).toBe(true);
    expect(isDeliveryUnit({ code: 'CORP', name: 'Corporate functions' })).toBe(false);
  });
});
