import { FormControl } from '@angular/forms';
import { describe, expect, it } from 'vitest';
import type { BookingAttachment, BookingDetail, FormFieldItem } from '@gggs/shared/models';
import { bookingForm, bookingProblems, contactGroup, milestoneGroup, patchForm, rateGroup, sectionsDone, toInput } from './booking-form';
import { categoryOf, compact, fiscalLabel, monthsBetween, shareTotal } from './sales-shared';

const asked = (keys: string[]) => (key: string) => keys.includes(key);
const file = (purpose: 'Contract' | 'Delivery', documentTypeCode: string | null = null): BookingAttachment => ({
  id: crypto.randomUUID(), purpose, documentTypeCode, fileName: 'x.pdf', contentType: 'application/pdf', sizeBytes: 10, uploadedByName: null, uploadedOn: '2026-11-23',
});

function complete() {
  const form = bookingForm();
  form.patchValue({
    contractCompanyId: 'co-1',
    customer: { name: 'Seaboard Foods', website: 'seaboard.example', geographyCode: 'USA', domainCode: 'MANUFACTURING', address: '9000 W 67th', city: 'Shawnee', countryCode: 'US' },
    projectTitle: 'Support AS 400 ERP',
    startDate: '2026-11-01',
    endDate: '2027-10-31',
    departmentId: 'dep-1',
    offeringCodes: ['INDUSTRY_RETAIL'],
    bookedValue: 680000,
    budgetedHours: 5760,
  });
  form.controls.contacts.at(0).patchValue({ name: 'Doug Engleman', jobTitle: 'Director', email: 'doug@seaboard.example' });
  form.controls.milestones.clear();
  form.controls.milestones.push(milestoneGroup({ description: 'Year 1', sharePercent: 40, dueRule: 'Immediate' }));
  form.controls.milestones.push(milestoneGroup({ description: 'Year 2', sharePercent: 60, dueRule: 'SpecificDate', dueDate: '2027-11-01' }));
  return form;
}

describe('booking form', () => {
  const context = { asked: asked(['customer.website', 'project.offering', 'project.location', 'billing.hours', 'documents.delivery']), customFields: [] as FormFieldItem[], attachments: [file('Contract', 'MSA'), file('Delivery')] };

  it('has nothing missing when complete', () => {
    expect(bookingProblems(complete().getRawValue(), context)).toEqual([]);
  });

  it('needs shares that add up to 100% and an MSA for a new customer', () => {
    const form = complete();
    form.controls.milestones.at(1).patchValue({ sharePercent: 50 });
    const problems = bookingProblems(form.getRawValue(), { ...context, attachments: [file('Contract', 'SOW'), file('Delivery')] });
    expect(problems).toContain('Make the milestone shares add up to 100%');
    expect(problems).toContain('Attach the MSA (required for a new customer)');
  });

  it('asks for required custom fields and a delivery contact', () => {
    const form = complete();
    form.controls.contacts.at(0).patchValue({ relationshipCode: 'ACCOUNTING_SPOC' });
    const field = { key: 'custom.1', label: 'Campaign', required: true, visible: true, isRemoved: false } as FormFieldItem;
    const problems = bookingProblems(form.getRawValue(), { ...context, customFields: [field] });
    expect(problems).toEqual(['Add a delivery contact with an email', 'Fill in Campaign']);
    expect(sectionsDone(form.getRawValue(), problems).customer).toBe(false);
  });

  it('needs the party the contract is signed with', () => {
    const form = complete();
    form.patchValue({ contractCompanyId: '' });
    expect(bookingProblems(form.getRawValue(), context)).toEqual(['Choose which of our companies signed the contract']);
    form.patchValue({ signedWith: 'partner' });
    expect(bookingProblems(form.getRawValue(), context)).toEqual(['Choose the partner the contract is signed with']);
  });

  it('values a T&M booking from its rate card and sends no shares', () => {
    const form = complete();
    form.patchValue({ model: 'TimeAndMaterial' });
    form.controls.rates.clear();
    form.controls.rates.push(rateGroup({ role: 'Developer', unit: 'PerMonth', rate: 8000, contractUnits: 3 }));
    form.controls.milestones.clear();
    form.controls.milestones.push(milestoneGroup({ description: 'Nov 01, 2026 - Nov 30, 2026', dueRule: 'MilestoneCompletion', dueDate: '2026-11-30' }));
    const input = toInput(form.getRawValue());
    expect(input.bookedValue).toBe(24000);
    expect(input.billingPeriod).toBe('Monthly');
    expect(input.milestones[0]?.sharePercent).toBeNull();
    expect(bookingProblems(form.getRawValue(), context)).toEqual([]);
  });

  it('sends an existing customer by id only, and drops blank rows', () => {
    const form = complete();
    form.patchValue({ customerMode: 'existing', existingClientId: 'c-1', projectMode: 'existing', existingProjectId: 'p-1' });
    form.controls.contacts.push(contactGroup());
    const input = toInput(form.getRawValue());
    expect(input.customer).toBeNull();
    expect(input.existingClientId).toBe('c-1');
    expect(input.existingProjectId).toBe('p-1');
    expect(input.projectTitle).toBeNull();
    expect(input.contacts).toHaveLength(1);
  });

  it('fills back from a saved booking', () => {
    const form = bookingForm();
    // The custom-field controls can exist before the booking loads; they are filled too.
    form.controls.custom.addControl('custom.9', new FormControl('', { nonNullable: true }));
    form.controls.custom.addControl('custom.10', new FormControl('stale', { nonNullable: true }));
    patchForm(form, {
      bookingDate: '2026-11-21', typeCode: 'NEW_ORDER', ownerEmployeeId: 'e-1', supportingOwnerEmployeeId: null, partnerId: 'pt-1', contractCompanyId: null,
      existingClientId: null, customer: { name: 'Seaboard', code: null, website: null, geographyCode: null, domainCode: null, subDomainCode: null, leadSourceCode: null, leadProcessingCode: null, address: null, city: null, stateCode: null, postalCode: null, countryCode: null, phone: null, newsletterOptOut: true },
      contacts: [], existingProjectId: null, projectTitle: 'New project', startDate: null, endDate: null, poNumber: null, poDate: null, departmentId: null, model: 'FixedPrice',
      deliveryLocationCode: null, offeringCodes: [], currency: 'INR', paymentTermDays: 45, bookedValue: 0, budgetedHours: null, billingPeriod: null, milestones: [], rates: [],
      notesToDelivery: null, notesToAccounts: null, customValues: { 'custom.9': 'Event' },
    } as unknown as BookingDetail);
    const value = form.getRawValue();
    expect(value.signedWith).toBe('partner');
    expect(value.projectTitle).toBe('');
    expect(value.customer.newsletterOptOut).toBe('yes');
    expect(value.custom['custom.9']).toBe('Event');
    expect(value.custom['custom.10']).toBe('');
    expect(value.milestones).toHaveLength(1);
  });
});

describe('sales helpers', () => {
  it('works out the April financial year and quarter', () => {
    expect(fiscalLabel('2026-11-23')).toBe('2026-27 · Q3');
    expect(fiscalLabel('2027-02-01')).toBe('2026-27 · Q4');
    expect(fiscalLabel('2026-04-01')).toBe('2026-27 · Q1');
  });

  it('derives the category and the other sums', () => {
    expect(categoryOf(false, false)).toBe('NN');
    expect(categoryOf(true, false)).toBe('EN');
    expect(categoryOf(true, true)).toBe('EE');
    expect(monthsBetween('2026-11-01', '2029-10-31')).toBe(36);
    expect(shareTotal([{ sharePercent: 5.88 }, { sharePercent: 47.06 }, { sharePercent: 47.06 }])).toBe(100);
    expect(compact(1_240_000, 'USD')).toBe('$1.24M');
    expect(compact(2_450_000, 'INR')).toBe('₹24.50L');
  });
});
