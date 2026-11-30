import { TestBed } from '@angular/core/testing';
import type { TenantContext } from '@gggs/shared/models';
import { afterEach, describe, expect, it } from 'vitest';
import { TenantStore } from './tenant.store';

const base: TenantContext = {
  id: 't1',
  code: 'demo001',
  name: 'Demo Technologies Pvt. Ltd.',
  countryCode: 'IN',
  defaultCurrency: 'INR',
  defaultTimeZone: 'Asia/Kolkata',
};

describe('TenantStore', () => {
  afterEach(() => document.documentElement.style.removeProperty('--gggs-color-primary'));

  it('exposes the name, logo and demo flag of the organisation it is given', () => {
    const store = TestBed.inject(TenantStore);
    store.setTenant({ ...base, branding: { logoUrl: '/demo/logo.svg' }, demo: { label: 'DEMO ENVIRONMENT', message: 'Sample data only.' } });

    expect(store.name()).toBe('Demo Technologies Pvt. Ltd.');
    expect(store.logoUrl()).toBe('/demo/logo.svg');
    expect(store.demo()).toEqual({ label: 'DEMO ENVIRONMENT', message: 'Sample data only.' });
  });

  it('shows no demo banner or logo for an ordinary organisation', () => {
    const store = TestBed.inject(TenantStore);
    store.setTenant(base);

    expect(store.demo()).toBeNull();
    expect(store.logoUrl()).toBeNull();
  });

  it('applies a readable brand colour and removes it again on clear', () => {
    const store = TestBed.inject(TenantStore);
    store.setTenant({ ...base, branding: { primaryColor: '#0f4c81' } });
    expect(document.documentElement.style.getPropertyValue('--gggs-color-primary')).toBe('#0f4c81');

    store.clear();
    expect(store.name()).toBe('');
    expect(document.documentElement.style.getPropertyValue('--gggs-color-primary')).toBe('');
  });

  it('keeps the default colour when the brand colour would make white text unreadable', () => {
    const store = TestBed.inject(TenantStore);
    store.setTenant({ ...base, branding: { primaryColor: '#ffef9f' } });
    expect(document.documentElement.style.getPropertyValue('--gggs-color-primary')).toBe('');
  });
});
