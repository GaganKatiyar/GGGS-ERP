import { FormArray, FormControl, FormGroup } from '@angular/forms';
import type {
  BillingPeriod,
  BillingUnit,
  BookingAttachment,
  BookingContact,
  BookingDetail,
  BookingInput,
  BookingMilestone,
  BookingRate,
  EngagementModel,
  FormFieldItem,
  MilestoneDueRule,
} from '@gggs/shared/models';
import { shareTotal, today } from './sales-shared';

/** The relationship that makes a contact the delivery contact every booking needs. */
export const DELIVERY_CONTACT = 'DELIVERY_SPOC';

export function contactGroup(contact?: Partial<BookingContact>) {
  return new FormGroup({
    salutation: new FormControl(contact?.salutation ?? 'Mr.', { nonNullable: true }),
    name: new FormControl(contact?.name ?? '', { nonNullable: true }),
    jobTitle: new FormControl(contact?.jobTitle ?? '', { nonNullable: true }),
    email: new FormControl(contact?.email ?? '', { nonNullable: true }),
    relationshipCode: new FormControl<string | null>(contact?.relationshipCode ?? null),
    stakeholderRoleCode: new FormControl<string | null>(contact?.stakeholderRoleCode ?? null),
  });
}

export function milestoneGroup(milestone?: Partial<BookingMilestone>) {
  return new FormGroup({
    description: new FormControl(milestone?.description ?? '', { nonNullable: true }),
    sharePercent: new FormControl<number | null>(milestone?.sharePercent ?? null),
    dueRule: new FormControl<MilestoneDueRule>(milestone?.dueRule ?? 'MilestoneCompletion', { nonNullable: true }),
    dueDate: new FormControl(milestone?.dueDate ?? '', { nonNullable: true }),
  });
}

export function rateGroup(rate?: Partial<BookingRate>) {
  return new FormGroup({
    role: new FormControl(rate?.role ?? '', { nonNullable: true }),
    unit: new FormControl<BillingUnit>(rate?.unit ?? 'PerMonth', { nonNullable: true }),
    rate: new FormControl<number | null>(rate?.rate ?? null),
    unitsPerMonth: new FormControl<number | null>(rate?.unitsPerMonth ?? null),
    minimumAssured: new FormControl<number | null>(rate?.minimumAssured ?? null),
    contractUnits: new FormControl<number | null>(rate?.contractUnits ?? null),
  });
}

export type ContactGroup = ReturnType<typeof contactGroup>;
export type MilestoneGroup = ReturnType<typeof milestoneGroup>;
export type RateGroup = ReturnType<typeof rateGroup>;

export function bookingForm() {
  return new FormGroup({
    bookingDate: new FormControl(today(), { nonNullable: true }),
    typeCode: new FormControl<string | null>('NEW_ORDER'),
    ownerEmployeeId: new FormControl<string | null>(null),
    supportingOwnerEmployeeId: new FormControl<string | null>(null),
    signedWith: new FormControl<'company' | 'partner'>('company', { nonNullable: true }),
    partnerId: new FormControl('', { nonNullable: true }),
    contractCompanyId: new FormControl('', { nonNullable: true }),
    customerMode: new FormControl<'new' | 'existing'>('new', { nonNullable: true }),
    existingClientId: new FormControl('', { nonNullable: true }),
    customer: new FormGroup({
      name: new FormControl('', { nonNullable: true }),
      code: new FormControl('', { nonNullable: true }),
      website: new FormControl('', { nonNullable: true }),
      geographyCode: new FormControl<string | null>(null),
      domainCode: new FormControl<string | null>(null),
      subDomainCode: new FormControl<string | null>(null),
      leadSourceCode: new FormControl<string | null>(null),
      leadProcessingCode: new FormControl<string | null>(null),
      address: new FormControl('', { nonNullable: true }),
      city: new FormControl('', { nonNullable: true }),
      stateCode: new FormControl<string | null>(null),
      postalCode: new FormControl('', { nonNullable: true }),
      countryCode: new FormControl<string | null>(null),
      phone: new FormControl('', { nonNullable: true }),
      newsletterOptOut: new FormControl<'no' | 'yes'>('no', { nonNullable: true }),
    }),
    contacts: new FormArray<ContactGroup>([contactGroup({ relationshipCode: DELIVERY_CONTACT })]),
    projectMode: new FormControl<'new' | 'existing'>('new', { nonNullable: true }),
    existingProjectId: new FormControl('', { nonNullable: true }),
    projectTitle: new FormControl('', { nonNullable: true }),
    startDate: new FormControl('', { nonNullable: true }),
    endDate: new FormControl('', { nonNullable: true }),
    poNumber: new FormControl('', { nonNullable: true }),
    poDate: new FormControl('', { nonNullable: true }),
    departmentId: new FormControl<string | null>(null),
    model: new FormControl<EngagementModel>('FixedPrice', { nonNullable: true }),
    deliveryLocationCode: new FormControl<string | null>('OFFSHORE'),
    offeringCodes: new FormControl<string[]>([], { nonNullable: true }),
    currency: new FormControl<string | null>('USD'),
    paymentTermDays: new FormControl<number | null>(30),
    bookedValue: new FormControl<number | null>(null),
    budgetedHours: new FormControl<number | null>(null),
    billingPeriod: new FormControl<BillingPeriod>('Monthly', { nonNullable: true }),
    milestones: new FormArray<MilestoneGroup>([milestoneGroup()]),
    rates: new FormArray<RateGroup>([rateGroup()]),
    notesToDelivery: new FormControl('', { nonNullable: true }),
    notesToAccounts: new FormControl('', { nonNullable: true }),
    custom: new FormGroup<Record<string, FormControl<string>>>({}),
  });
}

export type BookingForm = ReturnType<typeof bookingForm>;
export type BookingFormValue = ReturnType<BookingForm['getRawValue']>;

const blank = (value: string | null | undefined): string | null => (value && value.trim().length ? value.trim() : null);
const num = (value: number | null | undefined): number | null => (value === null || value === undefined || Number.isNaN(Number(value)) ? null : Number(value));

/** The rate card's estimated value: rate times contract units per line. */
export function rateCardValue(rates: BookingFormValue['rates']): number {
  return rates.reduce((sum, rate) => sum + (num(rate.rate) ?? 0) * (num(rate.contractUnits) ?? 0), 0);
}

export function bookedValueOf(value: BookingFormValue): number {
  return value.model === 'FixedPrice' ? (num(value.bookedValue) ?? 0) : rateCardValue(value.rates);
}

/** What the API takes, from what the form holds: blanks become nulls, empty rows are left out. */
export function toInput(value: BookingFormValue): BookingInput {
  const existingCustomer = value.customerMode === 'existing' && !!value.existingClientId;
  const existingProject = existingCustomer && value.projectMode === 'existing' && !!value.existingProjectId;
  const fixed = value.model === 'FixedPrice';
  const c = value.customer;
  return {
    typeCode: value.typeCode ?? 'NEW_ORDER',
    ownerEmployeeId: value.ownerEmployeeId,
    supportingOwnerEmployeeId: value.supportingOwnerEmployeeId,
    partnerId: value.signedWith === 'partner' ? blank(value.partnerId) : null,
    contractCompanyId: value.signedWith === 'company' ? blank(value.contractCompanyId) : null,
    existingClientId: existingCustomer ? value.existingClientId : null,
    customer: existingCustomer
      ? null
      : {
          name: c.name.trim(),
          code: blank(c.code)?.toUpperCase() ?? null,
          website: blank(c.website),
          geographyCode: c.geographyCode,
          domainCode: c.domainCode,
          subDomainCode: c.subDomainCode,
          leadSourceCode: c.leadSourceCode,
          leadProcessingCode: c.leadProcessingCode,
          address: blank(c.address),
          city: blank(c.city),
          stateCode: c.stateCode,
          postalCode: blank(c.postalCode),
          countryCode: c.countryCode,
          phone: blank(c.phone),
          newsletterOptOut: c.newsletterOptOut === 'yes',
        },
    contacts: value.contacts
      .filter((contact) => contact.name.trim().length > 0)
      .map((contact) => ({
        salutation: blank(contact.salutation),
        name: contact.name.trim(),
        jobTitle: blank(contact.jobTitle),
        email: blank(contact.email),
        relationshipCode: contact.relationshipCode,
        stakeholderRoleCode: contact.stakeholderRoleCode,
      })),
    existingProjectId: existingProject ? value.existingProjectId : null,
    projectTitle: existingProject ? null : blank(value.projectTitle),
    startDate: blank(value.startDate),
    endDate: blank(value.endDate),
    poNumber: blank(value.poNumber),
    poDate: blank(value.poDate),
    departmentId: value.departmentId,
    model: value.model,
    deliveryLocationCode: value.deliveryLocationCode,
    offeringCodes: value.offeringCodes,
    currency: value.currency ?? 'USD',
    paymentTermDays: num(value.paymentTermDays) ?? 30,
    bookedValue: fixed ? num(value.bookedValue) : rateCardValue(value.rates),
    budgetedHours: num(value.budgetedHours),
    billingPeriod: fixed ? null : value.billingPeriod,
    milestones: value.milestones
      .filter((milestone) => milestone.description.trim().length > 0 || num(milestone.sharePercent) !== null)
      .map((milestone) => ({
        description: milestone.description.trim(),
        sharePercent: fixed ? num(milestone.sharePercent) : null,
        dueRule: milestone.dueRule,
        dueDate: blank(milestone.dueDate),
      })),
    rates: fixed
      ? []
      : value.rates
          .filter((rate) => rate.role.trim().length > 0 || num(rate.rate) !== null)
          .map((rate) => ({
            role: rate.role.trim(),
            unit: rate.unit,
            rate: num(rate.rate) ?? 0,
            unitsPerMonth: num(rate.unitsPerMonth),
            minimumAssured: num(rate.minimumAssured),
            contractUnits: num(rate.contractUnits) ?? 0,
          })),
    notesToDelivery: blank(value.notesToDelivery),
    notesToAccounts: blank(value.notesToAccounts),
    customValues: Object.fromEntries(Object.entries(value.custom).filter(([, entry]) => entry !== '' && entry !== null && entry !== undefined)),
  };
}

/** Fills the form from a saved booking (the arrays are rebuilt to its rows). */
export function patchForm(form: BookingForm, booking: BookingDetail): void {
  const c = booking.customer;
  form.controls.contacts.clear({ emitEvent: false });
  for (const contact of booking.contacts.length ? booking.contacts : [{ relationshipCode: DELIVERY_CONTACT }]) {
    form.controls.contacts.push(contactGroup(contact), { emitEvent: false });
  }

  form.controls.milestones.clear({ emitEvent: false });
  for (const milestone of booking.milestones.length || booking.model === 'TimeAndMaterial' ? booking.milestones : [{}]) {
    form.controls.milestones.push(milestoneGroup(milestone), { emitEvent: false });
  }

  form.controls.rates.clear({ emitEvent: false });
  for (const rate of booking.rates.length ? booking.rates : [{}]) {
    form.controls.rates.push(rateGroup(rate), { emitEvent: false });
  }

  // The custom-field controls may already exist (the field list can load first): fill those too.
  for (const [key, control] of Object.entries(form.controls.custom.controls)) {
    control.setValue(booking.customValues[key] ?? '', { emitEvent: false });
  }
  for (const [key, entry] of Object.entries(booking.customValues)) {
    if (!form.controls.custom.contains(key)) {
      form.controls.custom.addControl(key, new FormControl(entry, { nonNullable: true }), { emitEvent: false });
    }
  }

  form.patchValue(
    {
      bookingDate: booking.bookingDate,
      typeCode: booking.typeCode,
      ownerEmployeeId: booking.ownerEmployeeId,
      supportingOwnerEmployeeId: booking.supportingOwnerEmployeeId,
      signedWith: booking.partnerId ? 'partner' : 'company',
      partnerId: booking.partnerId ?? '',
      contractCompanyId: booking.contractCompanyId ?? '',
      customerMode: booking.existingClientId ? 'existing' : 'new',
      existingClientId: booking.existingClientId ?? '',
      customer: {
        name: c?.name ?? '',
        code: c?.code ?? '',
        website: c?.website ?? '',
        geographyCode: c?.geographyCode ?? null,
        domainCode: c?.domainCode ?? null,
        subDomainCode: c?.subDomainCode ?? null,
        leadSourceCode: c?.leadSourceCode ?? null,
        leadProcessingCode: c?.leadProcessingCode ?? null,
        address: c?.address ?? '',
        city: c?.city ?? '',
        stateCode: c?.stateCode ?? null,
        postalCode: c?.postalCode ?? '',
        countryCode: c?.countryCode ?? null,
        phone: c?.phone ?? '',
        newsletterOptOut: c?.newsletterOptOut ? 'yes' : 'no',
      },
      projectMode: booking.existingProjectId ? 'existing' : 'new',
      existingProjectId: booking.existingProjectId ?? '',
      projectTitle: booking.existingProjectId ? '' : booking.projectTitle === 'New project' ? '' : booking.projectTitle,
      startDate: booking.startDate ?? '',
      endDate: booking.endDate ?? '',
      poNumber: booking.poNumber ?? '',
      poDate: booking.poDate ?? '',
      departmentId: booking.departmentId,
      model: booking.model,
      deliveryLocationCode: booking.deliveryLocationCode,
      offeringCodes: [...booking.offeringCodes],
      currency: booking.currency,
      paymentTermDays: booking.paymentTermDays,
      bookedValue: booking.model === 'FixedPrice' && booking.bookedValue ? booking.bookedValue : null,
      budgetedHours: booking.budgetedHours,
      billingPeriod: booking.billingPeriod ?? 'Monthly',
      notesToDelivery: booking.notesToDelivery ?? '',
      notesToAccounts: booking.notesToAccounts ?? '',
    },
    { emitEvent: false },
  );
}

export interface FormContext {
  /** Whether a standard field is asked and required (core fields always are). */
  readonly asked: (key: string) => boolean;
  readonly customFields: readonly FormFieldItem[];
  readonly attachments: readonly BookingAttachment[];
}

/** Everything still missing before the booking can be submitted, as the server will judge it. */
export function bookingProblems(value: BookingFormValue, context: FormContext): string[] {
  const problems: string[] = [];
  const need = (key: string, present: boolean, text: string) => {
    if (context.asked(key) && !present) {
      problems.push(text);
    }
  };
  const existingCustomer = value.customerMode === 'existing';
  const fixed = value.model === 'FixedPrice';

  if (value.signedWith === 'partner' && !value.partnerId) {
    problems.push('Choose the partner the contract is signed with');
  } else if (value.signedWith === 'company' && !value.contractCompanyId) {
    problems.push('Choose which of our companies signed the contract');
  }

  need('team.supporting', !!value.supportingOwnerEmployeeId, 'Choose the supporting sales owner');

  if (existingCustomer) {
    if (!value.existingClientId) {
      problems.push('Choose the customer');
    }
  } else {
    const c = value.customer;
    if (!c.name.trim()) {
      problems.push('Give the customer a name');
    }

    if (!c.geographyCode || !c.domainCode) {
      problems.push("Choose the customer's geography and domain");
    }

    if (!c.address.trim() || !c.city.trim() || !c.countryCode) {
      problems.push("Fill in the customer's street, city and country");
    }

    need('customer.code', !!c.code.trim(), 'Give the customer a code');
    need('customer.website', !!c.website.trim(), "Fill in the customer's website");
    need('customer.subDomain', !!c.subDomainCode, "Choose the customer's sub domain");
    need('customer.leadSource', !!c.leadSourceCode, 'Choose the lead source');
    need('customer.leadProcessing', !!c.leadProcessingCode, 'Choose the lead processing type');
    need('customer.phone', !!c.phone.trim(), "Fill in the customer's phone");
  }

  const contacts = value.contacts.filter((contact) => contact.name.trim());
  if (!contacts.some((contact) => contact.email.trim() && contact.relationshipCode === DELIVERY_CONTACT)) {
    problems.push('Add a delivery contact with an email');
  }

  if (contacts.some((contact) => !contact.jobTitle.trim() || !contact.email.trim() || !contact.relationshipCode)) {
    problems.push('Give every contact a job title, email and relationship');
  }

  if (contacts.some((contact) => contact.email.trim() && !contact.email.includes('@'))) {
    problems.push('Check the contact email addresses');
  }

  if (existingCustomer && value.projectMode === 'existing' ? !value.existingProjectId : !value.projectTitle.trim()) {
    problems.push(existingCustomer && value.projectMode === 'existing' ? 'Choose the project' : 'Give the project a title');
  }

  if (!value.startDate || !value.endDate) {
    problems.push('Set the project start and end dates');
  } else if (value.endDate < value.startDate) {
    problems.push('The end date is before the start date');
  }

  if (!value.departmentId) {
    problems.push('Choose the department');
  }

  need('project.po', !!value.poNumber.trim(), 'Fill in the PO number');
  need('project.location', !!value.deliveryLocationCode, 'Choose the delivery location');
  need('project.offering', value.offeringCodes.length > 0, 'Pick at least one offering');

  if (bookedValueOf(value) <= 0) {
    problems.push(fixed ? 'Enter the booked value' : 'Add a rate card line with a rate and contract units');
  }

  const milestones = value.milestones.filter((milestone) => milestone.description.trim() || milestone.sharePercent !== null);
  if (!milestones.length) {
    problems.push(fixed ? 'Add the billing milestones' : 'Generate the billing milestones');
  } else {
    if (milestones.some((milestone) => !milestone.description.trim())) {
      problems.push('Describe every billing milestone');
    }

    if (milestones.some((milestone) => milestone.dueRule === 'SpecificDate' && !milestone.dueDate)) {
      problems.push('Give a date to milestones due on a specific date');
    }

    if (fixed && Math.abs(shareTotal(milestones) - 100) > 0.01) {
      problems.push('Make the milestone shares add up to 100%');
    }
  }

  need('billing.hours', !fixed || (Number(value.budgetedHours) || 0) > 0, 'Enter the budgeted hours');

  const contractFiles = context.attachments.filter((file) => file.purpose === 'Contract');
  if (!existingCustomer && !contractFiles.some((file) => file.documentTypeCode === 'MSA')) {
    problems.push('Attach the MSA (required for a new customer)');
  } else if (!contractFiles.length) {
    problems.push('Attach the signed contract');
  }

  need('documents.delivery', context.attachments.some((file) => file.purpose === 'Delivery'), 'Attach the documents for delivery');
  need('notes.delivery', !!value.notesToDelivery.trim(), 'Add the notes to delivery');
  need('notes.accounts', !!value.notesToAccounts.trim(), 'Add the notes to accounts');

  for (const field of context.customFields) {
    if (field.required && field.visible && !field.isRemoved && !value.custom[field.key]) {
      problems.push(`Fill in ${field.label}`);
    }
  }

  return problems;
}

export type SectionId = 'booking' | 'team' | 'customer' | 'project' | 'billing' | 'documents' | 'notes' | 'extra';

/** Which of the six required sections are complete, for the progress in the section menu. */
export function sectionsDone(value: BookingFormValue, problems: readonly string[]): Record<SectionId, boolean> {
  const has = (...texts: string[]) => texts.some((text) => problems.some((problem) => problem.startsWith(text)));
  return {
    booking: !!value.bookingDate && !!value.typeCode,
    team: !has('Choose the partner', 'Choose the supporting'),
    customer: !has('Choose the customer', 'Give the customer', "Choose the customer's", "Fill in the customer's", 'Choose the lead', 'Add a delivery contact', 'Give every contact', 'Check the contact'),
    project: !has('Choose the project', 'Give the project', 'Set the project', 'The end date', 'Choose the department', 'Fill in the PO', 'Choose the delivery location', 'Pick at least one offering'),
    billing: !has('Enter the booked value', 'Add a rate card', 'Add the billing', 'Generate the billing', 'Describe every', 'Give a date', 'Make the milestone', 'Enter the budgeted'),
    documents: !has('Attach the'),
    notes: !has('Add the notes'),
    extra: !has('Fill in ') || !problems.some((problem) => problem.startsWith('Fill in ') && !problem.startsWith("Fill in the customer's") && !problem.startsWith('Fill in the PO')),
  };
}
