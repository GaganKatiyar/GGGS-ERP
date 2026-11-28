import { ChangeDetectionStrategy, Component, computed, effect, inject, input, model, output, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormArray, FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ClientsApi, ProjectsApi } from '@gggs/shared/delivery';
import { EmployeeSelect } from '@gggs/shared/employee-reference';
import { LookupSelect } from '@gggs/shared/master-data';
import type { BillingCompanyItem, ClientDetail, ClientStatus, ContactInput, CustomerBilling, PartnerItem } from '@gggs/shared/models';
import { LOOKUP_LISTS } from '@gggs/shared/models';
import { SidePanel } from '@gggs/shared/ui';
import { message, shortDate } from './customer-shared';

let nextPanel = 0;

function contactGroup(contact?: Partial<ContactInput>) {
  return new FormGroup({
    id: new FormControl<string | null>(contact?.id ?? null),
    salutation: new FormControl(contact?.salutation ?? 'Mr.', { nonNullable: true }),
    name: new FormControl(contact?.name ?? '', { nonNullable: true, validators: [Validators.required, Validators.maxLength(200)] }),
    designation: new FormControl(contact?.designation ?? '', { nonNullable: true, validators: [Validators.required, Validators.maxLength(100)] }),
    email: new FormControl(contact?.email ?? '', { nonNullable: true, validators: [Validators.required, Validators.email] }),
    relationshipCode: new FormControl<string | null>(contact?.relationshipCode ?? null, Validators.required),
    stakeholderRoleCode: new FormControl<string | null>(contact?.stakeholderRoleCode ?? null),
    linkedIn: new FormControl(contact?.linkedIn ?? '', { nonNullable: true }),
    isActive: new FormControl(contact?.isActive ?? true, { nonNullable: true }),
    isPrimary: new FormControl(contact?.isPrimary ?? false, { nonNullable: true }),
  });
}

type ContactGroup = ReturnType<typeof contactGroup>;

const LABELS: Readonly<Record<string, string>> = {
  name: 'Name', code: 'Customer code', website: 'Company website', geographyCode: 'Geography', industryCode: 'Domain', address: 'Street', city: 'City',
  countryCode: 'Country', postalCode: 'Zip', partnerId: 'Partner', billingCompanyId: 'Billing company', currency: 'Currency', paymentTermDays: 'Payment terms',
  accountManager: 'Account manager',
};

/** Add or edit a customer: basic details, address, contacts, billing and sales team, in one side panel. */
@Component({
  selector: 'gggs-customer-panel',
  imports: [ReactiveFormsModule, SidePanel, LookupSelect, EmployeeSelect],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./customer-form.css'],
  template: `
    <gggs-side-panel [(visible)]="visible" [wide]="true" [title]="title()" [subtitle]="subtitle()" saveLabel="Save customer" [busy]="busy()" [error]="error()" (save)="save()">
      <nav class="cf-steps" aria-label="Form sections">
        @for (step of steps; track step.id) {
          <button type="button" (click)="jump(step.id)">{{ step.label }}</button>
        }
      </nav>
      @if (loading()) {
        <p class="muted">Loading…</p>
      } @else {
        <div [formGroup]="form" style="display: grid; gap: 0.85rem">
          @if (customerId()) {
            <div class="cf-strip"><span><b>{{ openProjects() }}</b> open projects</span><span><b>{{ contacts.length }}</b> contacts</span><span>Since <b>{{ since() }}</b></span></div>
          }

          <section class="cf-card" [id]="sectionId('basic')">
            <div class="cf-card__h"><h3>Basic details</h3></div>
            <div class="cf-grid">
              <label class="field cf-span"><span class="field__label">Name <b class="cf-req">*</b></span><input type="text" formControlName="name" maxlength="200" /></label>
              <label class="field"><span class="field__label">Customer code <b class="cf-req">*</b></span><input type="text" formControlName="code" maxlength="32" placeholder="For example: HPC" /><span class="field__hint">{{ customerId() ? 'Fixed once created.' : 'Short and unique. Used on invoices.' }}</span></label>
              <label class="field"><span class="field__label">Customer since</span><input type="date" formControlName="customerSince" /></label>
              <label class="field"><span class="field__label">Company website <b class="cf-req">*</b></span><input type="text" formControlName="website" maxlength="200" placeholder="example.com" /></label>
              <div class="field"><span class="field__label">Geography <b class="cf-req">*</b></span><gggs-lookup-select [list]="lists.customerGeography" formControlName="geographyCode" ariaLabel="Geography" /></div>
              <div class="field"><span class="field__label">Domain <b class="cf-req">*</b></span><gggs-lookup-select [list]="lists.customerDomain" formControlName="industryCode" ariaLabel="Domain" /></div>
              <div class="field"><span class="field__label">Sub domain</span><gggs-lookup-select [list]="lists.customerSubDomain" [parent]="domain() ?? ''" formControlName="subDomainCode" ariaLabel="Sub domain" /><span class="field__hint">Follows the domain.</span></div>
              <div class="field"><span class="field__label">Lead source</span><gggs-lookup-select [list]="lists.leadSource" formControlName="leadSourceCode" ariaLabel="Lead source" /></div>
              <div class="field"><span class="field__label">Lead processing type</span><gggs-lookup-select [list]="lists.leadProcessing" formControlName="leadProcessingCode" ariaLabel="Lead processing type" /></div>
            </div>
          </section>

          <section class="cf-card" [id]="sectionId('address')">
            <div class="cf-card__h"><h3>Address</h3></div>
            <div class="cf-grid">
              <label class="field cf-span"><span class="field__label">Street <b class="cf-req">*</b></span><input type="text" formControlName="address" maxlength="500" /></label>
              <label class="field"><span class="field__label">City <b class="cf-req">*</b></span><input type="text" formControlName="city" maxlength="100" /></label>
              <div class="field"><span class="field__label">Country <b class="cf-req">*</b></span><gggs-lookup-select [list]="lists.country" formControlName="countryCode" ariaLabel="Country" /></div>
              <div class="field"><span class="field__label">State</span><gggs-lookup-select [list]="lists.state" [parent]="country() ?? ''" formControlName="stateCode" ariaLabel="State" /></div>
              <label class="field"><span class="field__label">Zip <b class="cf-req">*</b></span><input type="text" formControlName="postalCode" maxlength="20" /></label>
              <label class="field"><span class="field__label">Phone</span><input type="tel" formControlName="phone" maxlength="32" /></label>
              <div class="field">
                <span class="field__label">Newsletter</span>
                <div class="cf-seg" role="radiogroup" aria-label="Newsletter">
                  <label><input type="radio" formControlName="newsletterOptOut" [value]="false" /><span>Send</span></label>
                  <label><input type="radio" formControlName="newsletterOptOut" [value]="true" /><span>Opted out</span></label>
                </div>
              </div>
            </div>
          </section>

          <section class="cf-card" [id]="sectionId('contacts')">
            <div class="cf-card__h"><h3>Contacts</h3><button type="button" class="btn btn--sm" (click)="addContact()"><i class="pi pi-plus" aria-hidden="true"></i> Add contact</button></div>
            <div formArrayName="contacts" style="display: grid; gap: 0.6rem">
              @for (contact of contacts.controls; track contact; let i = $index) {
                <div class="cf-contact" [formGroupName]="i">
                  <div class="cf-contact__h">
                    <strong>Contact {{ i + 1 }}</strong>
                    <span>
                      <label class="cf-check" style="display: inline-flex"><input type="radio" name="primary-{{ uid }}" [checked]="contact.controls.isPrimary.value" (change)="makePrimary(i)" /> Primary</label>
                      @if (contacts.length > 1) {
                        <button type="button" class="btn btn--link btn--sm" (click)="contacts.removeAt(i)">Remove</button>
                      }
                    </span>
                  </div>
                  <div class="field">
                    <span class="field__label">Name <b class="cf-req">*</b></span>
                    <div class="cf-name">
                      <select formControlName="salutation" aria-label="Title"><option>Mr.</option><option>Ms.</option><option>Dr.</option></select>
                      <input type="text" formControlName="name" aria-label="Contact name" />
                    </div>
                  </div>
                  <label class="field"><span class="field__label">Job title <b class="cf-req">*</b></span><input type="text" formControlName="designation" /></label>
                  <label class="field"><span class="field__label">Email <b class="cf-req">*</b></span><input type="email" formControlName="email" /></label>
                  <div class="field"><span class="field__label">Relationship <b class="cf-req">*</b></span><gggs-lookup-select [list]="lists.contactRelationship" formControlName="relationshipCode" ariaLabel="Relationship" /></div>
                  <div class="field"><span class="field__label">Stakeholder role</span><gggs-lookup-select [list]="lists.stakeholderRole" formControlName="stakeholderRoleCode" ariaLabel="Stakeholder role" /></div>
                  <label class="field"><span class="field__label">LinkedIn profile</span><input type="text" formControlName="linkedIn" placeholder="linkedin.com/in/…" /></label>
                  <label class="cf-check" style="align-self: end"><input type="checkbox" formControlName="isActive" /> Active</label>
                </div>
              }
            </div>
            <span class="field__hint">Give every active customer a Delivery SPOC. Invoices go to the Accounting SPOC.</span>
          </section>

          <section class="cf-card" [id]="sectionId('billing')">
            <div class="cf-card__h"><h3>Billing</h3></div>
            <div class="cf-grid">
              <div class="field cf-span">
                <span class="field__label">Type <b class="cf-req">*</b></span>
                <div class="cf-seg" role="radiogroup" aria-label="Billing type">
                  <label><input type="radio" formControlName="billing" value="Direct" /><span>Direct</span></label>
                  <label><input type="radio" formControlName="billing" value="Partner" /><span>B2B through a partner</span></label>
                </div>
              </div>
              @if (billing() === 'Partner') {
                <label class="field">
                  <span class="field__label">Partner <b class="cf-req">*</b></span>
                  <select formControlName="partnerId">
                    <option [ngValue]="null">Select</option>
                    @for (partner of activePartners(); track partner.id) {
                      <option [ngValue]="partner.id">{{ partner.name }}</option>
                    }
                  </select>
                  <span class="field__hint">The partner is invoiced; the customer is not.</span>
                </label>
              }
              <label class="field">
                <span class="field__label">Billing company <b class="cf-req">*</b></span>
                <select formControlName="billingCompanyId">
                  <option [ngValue]="null">Select</option>
                  @for (company of companies(); track company.id) {
                    <option [ngValue]="company.id">{{ company.name }}</option>
                  }
                </select>
              </label>
              <div class="field"><span class="field__label">Currency <b class="cf-req">*</b></span><gggs-lookup-select [list]="lists.currency" [showCode]="true" formControlName="currency" ariaLabel="Currency" /></div>
              <label class="field"><span class="field__label">Payment terms (days) <b class="cf-req">*</b></span><input type="number" min="0" max="365" formControlName="paymentTermDays" /></label>
              <label class="field">
                <span class="field__label">Status</span>
                <select formControlName="status"><option value="Prospect">Prospect</option><option value="Active">Active</option><option value="Inactive">Inactive</option></select>
              </label>
            </div>
          </section>

          <section class="cf-card" [id]="sectionId('sales')">
            <div class="cf-card__h"><h3>Sales team</h3></div>
            <div class="cf-grid">
              <div class="field"><span class="field__label">Account manager <b class="cf-req">*</b></span><gggs-employee-select formControlName="accountManager" ariaLabel="Account manager" /><span class="field__hint">Looks after the customer day to day.</span></div>
            </div>
          </section>
        </div>
      }
    </gggs-side-panel>
  `,
})
export class CustomerPanel {
  private readonly api = inject(ClientsApi);
  private readonly projectsApi = inject(ProjectsApi);

  readonly visible = model(false);
  /** The customer to edit; null to add one. */
  readonly customerId = input<string | null>(null);
  readonly saved = output<ClientDetail>();

  protected readonly lists = LOOKUP_LISTS;
  protected readonly uid = nextPanel++;
  protected readonly steps = [
    { id: 'basic', label: 'Basic details' },
    { id: 'address', label: 'Address' },
    { id: 'contacts', label: 'Contacts' },
    { id: 'billing', label: 'Billing' },
    { id: 'sales', label: 'Sales team' },
  ];

  protected readonly form = new FormGroup({
    name: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(200)] }),
    code: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(32)] }),
    customerSince: new FormControl('', { nonNullable: true }),
    website: new FormControl('', { nonNullable: true, validators: Validators.required }),
    geographyCode: new FormControl<string | null>(null, Validators.required),
    industryCode: new FormControl<string | null>(null, Validators.required),
    subDomainCode: new FormControl<string | null>(null),
    leadSourceCode: new FormControl<string | null>(null),
    leadProcessingCode: new FormControl<string | null>(null),
    address: new FormControl('', { nonNullable: true, validators: Validators.required }),
    city: new FormControl('', { nonNullable: true, validators: Validators.required }),
    countryCode: new FormControl<string | null>(null, Validators.required),
    stateCode: new FormControl<string | null>(null),
    postalCode: new FormControl('', { nonNullable: true, validators: Validators.required }),
    phone: new FormControl('', { nonNullable: true }),
    newsletterOptOut: new FormControl(false, { nonNullable: true }),
    contacts: new FormArray<ContactGroup>([]),
    billing: new FormControl<CustomerBilling>('Direct', { nonNullable: true }),
    partnerId: new FormControl<string | null>(null),
    billingCompanyId: new FormControl<string | null>(null, Validators.required),
    currency: new FormControl<string | null>(null, Validators.required),
    paymentTermDays: new FormControl<number | null>(30, [Validators.required, Validators.min(0), Validators.max(365)]),
    status: new FormControl<ClientStatus>('Active', { nonNullable: true }),
    accountManager: new FormControl<string | null>(null, Validators.required),
  });

  protected get contacts(): FormArray<ContactGroup> {
    return this.form.controls.contacts;
  }

  protected readonly loading = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly partners = signal<readonly PartnerItem[]>([]);
  protected readonly companies = signal<readonly BillingCompanyItem[]>([]);
  protected readonly openProjects = signal(0);
  protected readonly loadedName = signal('');
  protected readonly since = signal('—');
  private wasStatus: ClientStatus = 'Active';

  protected readonly domain = toSignal(this.form.controls.industryCode.valueChanges, { initialValue: null });
  protected readonly country = toSignal(this.form.controls.countryCode.valueChanges, { initialValue: null });
  protected readonly billing = toSignal(this.form.controls.billing.valueChanges, { initialValue: 'Direct' as CustomerBilling });
  protected readonly activePartners = computed(() => this.partners().filter((partner) => partner.isActive || partner.id === this.form.controls.partnerId.value));
  protected readonly title = computed(() => (this.customerId() ? this.loadedName() || 'Edit customer' : 'Add customer'));
  protected readonly subtitle = computed(() => (this.customerId() ? 'Customers' : 'Customers · fields marked * are required'));

  constructor() {
    effect(() => {
      if (this.visible()) {
        void this.open(this.customerId());
      }
    });

    this.form.controls.industryCode.valueChanges.subscribe(() => this.form.controls.subDomainCode.setValue(null, { emitEvent: false }));
  }

  protected sectionId(id: string): string {
    return `cu-${this.uid}-${id}`;
  }

  protected jump(id: string): void {
    document.getElementById(this.sectionId(id))?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  protected addContact(): void {
    this.contacts.push(contactGroup({ isPrimary: this.contacts.length === 0 }));
  }

  protected makePrimary(index: number): void {
    this.contacts.controls.forEach((contact, i) => contact.controls.isPrimary.setValue(i === index));
  }

  private async open(id: string | null): Promise<void> {
    this.error.set(null);
    this.form.reset();
    this.contacts.clear();
    this.form.controls.code.enable();
    this.openProjects.set(0);
    this.loadedName.set('');
    this.since.set('—');
    void this.api.partners().then((rows) => this.partners.set(rows), () => undefined);
    void this.api.billingCompanies().then((rows) => this.companies.set(rows), () => undefined);

    if (!id) {
      this.addContact();
      this.wasStatus = 'Active';
      return;
    }

    this.loading.set(true);
    try {
      const [detail, projects] = await Promise.all([this.api.get(id), this.projectsApi.list({ clientId: id, pageSize: 1 })]);
      const c = detail.client;
      this.loadedName.set(c.name);
      this.since.set(shortDate(c.customerSince));
      this.openProjects.set(projects.totalCount ?? projects.items.length);
      this.wasStatus = c.status;
      this.form.patchValue({
        name: c.name, code: c.code, customerSince: c.customerSince ?? '', website: c.website ?? '', geographyCode: c.geographyCode ?? null,
        industryCode: c.industryCode ?? null, leadSourceCode: c.leadSourceCode ?? null, leadProcessingCode: c.leadProcessingCode ?? null,
        address: c.address ?? '', city: c.city ?? '', countryCode: c.countryCode ?? null, postalCode: c.postalCode ?? '', phone: c.phone ?? '',
        newsletterOptOut: c.newsletterOptOut ?? false, billing: c.billing ?? 'Direct', partnerId: c.partnerId ?? null, billingCompanyId: c.billingCompanyId ?? null,
        currency: c.currency ?? null, paymentTermDays: c.paymentTermDays ?? 30, status: c.status, accountManager: c.accountManagerEmployeeId ?? null,
      });
      // Children last: their lists follow the parent just set.
      this.form.patchValue({ subDomainCode: c.subDomainCode ?? null, stateCode: c.stateCode ?? null });
      this.form.controls.code.disable();
      for (const contact of detail.contacts) {
        this.contacts.push(contactGroup({ ...contact, designation: contact.designation ?? '', email: contact.email ?? '' }));
      }

      if (this.contacts.length === 0) {
        this.addContact();
      }
    } catch (error) {
      this.error.set(message(error, 'The customer could not be loaded.'));
    } finally {
      this.loading.set(false);
    }
  }

  protected async save(): Promise<void> {
    const partnerRequired = this.form.controls.billing.value === 'Partner';
    this.form.controls.partnerId.setValidators(partnerRequired ? Validators.required : null);
    this.form.controls.partnerId.updateValueAndValidity({ emitEvent: false });
    this.form.markAllAsTouched();

    if (this.form.invalid) {
      const missing = Object.entries(this.form.controls)
        .filter(([key, control]) => key !== 'contacts' && control.invalid)
        .map(([key]) => LABELS[key] ?? key);
      if (this.contacts.invalid) {
        missing.push('contact details (name, job title, a valid email and relationship)');
      }

      this.error.set(`Fill in: ${missing.join(', ')}.`);
      return;
    }

    const value = this.form.getRawValue();
    const id = this.customerId();
    if (id && value.status === 'Inactive' && this.wasStatus !== 'Inactive' && this.openProjects() > 0) {
      this.error.set(`This customer has ${this.openProjects()} open projects. Close them before making it inactive.`);
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    try {
      const detail = await this.api.save(id, {
        code: value.code.trim().toUpperCase(),
        name: value.name.trim(),
        industryCode: value.industryCode,
        countryCode: value.countryCode,
        stateCode: value.stateCode,
        city: value.city,
        address: value.address,
        postalCode: value.postalCode,
        website: value.website,
        phone: value.phone || null,
        accountManagerEmployeeId: value.accountManager,
        status: value.status,
        commercial: {
          geographyCode: value.geographyCode,
          subDomainCode: value.subDomainCode,
          leadSourceCode: value.leadSourceCode,
          leadProcessingCode: value.leadProcessingCode,
          customerSince: value.customerSince || null,
          newsletterOptOut: value.newsletterOptOut,
          billing: value.billing,
          partnerId: value.billing === 'Partner' ? value.partnerId : null,
          billingCompanyId: value.billingCompanyId,
          currency: value.currency,
          paymentTermDays: value.paymentTermDays,
        },
        contacts: value.contacts.map((contact) => ({
          id: contact.id,
          salutation: contact.salutation,
          name: contact.name.trim(),
          designation: contact.designation,
          email: contact.email,
          relationshipCode: contact.relationshipCode,
          stakeholderRoleCode: contact.stakeholderRoleCode,
          linkedIn: contact.linkedIn || null,
          isActive: contact.isActive,
          isPrimary: contact.isPrimary,
        })),
      });
      this.visible.set(false);
      this.saved.emit(detail);
    } catch (error) {
      this.error.set(message(error, 'The customer could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }
}
