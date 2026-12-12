import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { ClientsApi } from '@gggs/shared/delivery';
import { LookupSelect } from '@gggs/shared/master-data';
import type { BillingCompanyItem, PartnerItem } from '@gggs/shared/models';
import { LOOKUP_LISTS } from '@gggs/shared/models';
import { PageHeader, SidePanel, Skeleton } from '@gggs/shared/ui';
import { message } from './customer-shared';

/** Partners we invoice instead of the customer (B2B): terms, contact and the customers they bring. */
@Component({
  selector: 'gggs-partners-page',
  imports: [ReactiveFormsModule, PageHeader, SidePanel, Skeleton, LookupSelect],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./customers.css', './customer-form.css'],
  template: `
    <gggs-page-header title="Partners" subtitle="Partners we bill instead of the customer (B2B), with their terms and the customers that come through them.">
      @if (canManage) {
        <button type="button" class="btn btn--primary" (click)="edit(null)"><i class="pi pi-plus" aria-hidden="true"></i> Add partner</button>
      }
    </gggs-page-header>

    <div class="cu-stats">
      <div class="cu-stat"><span class="cu-stat__ic"><i class="pi pi-link" aria-hidden="true"></i></span><div><span>Active partners</span><b>{{ stats().active }}</b></div></div>
      <div class="cu-stat"><span class="cu-stat__ic"><i class="pi pi-users" aria-hidden="true"></i></span><div><span>Customers through partners</span><b>{{ stats().customers }}</b></div></div>
      <div class="cu-stat"><span class="cu-stat__ic"><i class="pi pi-clock" aria-hidden="true"></i></span><div><span>Average payment terms</span><b>{{ stats().terms }} days</b></div></div>
      <div class="cu-stat">
        <span class="cu-stat__ic" [class.cu-warn]="stats().noContact > 0"><i class="pi pi-exclamation-triangle" aria-hidden="true"></i></span>
        <div><span>No contact person</span><b [class.cu-warn]="stats().noContact > 0">{{ stats().noContact }}</b></div>
      </div>
    </div>

    <section class="panel">
      <div class="cu-filters" style="margin-block-end: 0.75rem">
        <label class="field grow"><span class="field__label">Search</span><input type="search" placeholder="Partner name or code" [value]="search()" (input)="search.set($any($event.target).value)" /></label>
        <label class="field">
          <span class="field__label">Partner status</span>
          <select [value]="status()" (change)="status.set($any($event.target).value)"><option value="">All</option><option value="active">Active</option><option value="inactive">Inactive</option></select>
        </label>
        <label class="field">
          <span class="field__label">Count customers</span>
          <select [value]="count()" (change)="count.set($any($event.target).value)"><option value="active">Active</option><option value="inactive">Inactive</option><option value="all">All</option></select>
        </label>
      </div>
      @if (loaded()) {
        <div class="cu-table-wrap">
          <table class="cu-table">
            <thead><tr><th>Partner</th><th>Billed by</th><th>Currency</th><th>Payment terms</th><th>Address</th><th>Contact person</th><th>Customers</th><th>Status</th></tr></thead>
            <tbody>
              @for (partner of shown(); track partner.id) {
                <tr (click)="edit(partner)">
                  <td><span class="cu-main">{{ partner.name }}</span><span class="cu-sub">{{ partner.code }}</span></td>
                  <td>{{ partner.billingCompanyName ?? '—' }}</td>
                  <td>{{ partner.currency }}</td>
                  <td>{{ partner.paymentTermDays }} days</td>
                  <td>{{ partner.address ?? '—' }}<span class="cu-sub">{{ place(partner) }}</span></td>
                  <td>
                    @if (partner.contactName) {
                      {{ partner.contactName }}<span class="cu-sub">{{ partner.contactEmail ?? '' }}</span>
                    } @else {
                      <span class="cu-flag">Not set</span>
                    }
                  </td>
                  <td><button type="button" class="cu-link" (click)="$event.stopPropagation(); customers(partner)">{{ countOf(partner) }} {{ countOf(partner) === 1 ? 'customer' : 'customers' }}</button></td>
                  <td><span class="cu-dot" [class.cu-dot--ok]="partner.isActive">{{ partner.isActive ? 'Active' : 'Inactive' }}</span></td>
                </tr>
              } @empty {
                <tr><td colspan="8" class="cu-empty">No partners match these filters.</td></tr>
              }
            </tbody>
          </table>
        </div>
      } @else {
        <gggs-skeleton [lines]="5" />
      }
      @if (error()) {
        <p class="alert alert--danger" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i><span>{{ error() }}</span></p>
      }
    </section>

    <gggs-side-panel [(visible)]="panelOpen" [title]="editing()?.name ?? 'Add partner'" [subtitle]="editing() ? editing()!.code + ' · ' + editing()!.activeCustomers + ' active customers' : 'Partners'" saveLabel="Save partner" [busy]="busy()" [error]="formError()" (save)="save()">
      <div [formGroup]="form" style="display: grid; gap: 0.85rem">
        <section class="cf-card">
          <div class="cf-card__h"><h3>Partner</h3></div>
          <div class="cf-grid">
            <label class="field cf-span"><span class="field__label">Name <b class="cf-req">*</b></span><input type="text" formControlName="name" maxlength="200" /></label>
            <label class="field"><span class="field__label">Code <b class="cf-req">*</b></span><input type="text" formControlName="code" maxlength="32" placeholder="For example: KST" /></label>
            <label class="field"><span class="field__label">Status</span><select formControlName="isActive"><option [ngValue]="true">Active</option><option [ngValue]="false">Inactive</option></select></label>
            <label class="field cf-span">
              <span class="field__label">Billing company <b class="cf-req">*</b></span>
              <select formControlName="billingCompanyId">
                <option [ngValue]="null">Select</option>
                @for (company of companies(); track company.id) {
                  <option [ngValue]="company.id">{{ company.name }}</option>
                }
              </select>
              <span class="field__hint">Our company that invoices this partner.</span>
            </label>
            <div class="field"><span class="field__label">Currency <b class="cf-req">*</b></span><gggs-lookup-select [list]="lists.currency" [showCode]="true" formControlName="currency" ariaLabel="Currency" /></div>
            <label class="field"><span class="field__label">Payment terms (days) <b class="cf-req">*</b></span><input type="number" min="0" max="365" formControlName="paymentTermDays" /></label>
          </div>
        </section>
        <section class="cf-card">
          <div class="cf-card__h"><h3>Address</h3></div>
          <div class="cf-grid">
            <label class="field cf-span"><span class="field__label">Street</span><input type="text" formControlName="address" maxlength="500" /></label>
            <label class="field"><span class="field__label">City</span><input type="text" formControlName="city" maxlength="100" /></label>
            <label class="field"><span class="field__label">State</span><input type="text" formControlName="state" maxlength="100" /></label>
            <label class="field"><span class="field__label">Country</span><input type="text" formControlName="country" maxlength="100" /></label>
          </div>
        </section>
        <section class="cf-card">
          <div class="cf-card__h"><h3>Contact person</h3></div>
          <div class="cf-grid">
            <label class="field"><span class="field__label">Name</span><input type="text" formControlName="contactName" maxlength="200" /></label>
            <label class="field"><span class="field__label">Email</span><input type="email" formControlName="contactEmail" maxlength="256" /></label>
            <label class="field"><span class="field__label">Phone</span><input type="tel" formControlName="contactPhone" maxlength="32" /></label>
          </div>
        </section>
      </div>
    </gggs-side-panel>
  `,
})
export class PartnersPage {
  private readonly api = inject(ClientsApi);
  private readonly router = inject(Router);

  protected readonly canManage = inject(PermissionStore).has('client.client.manage');
  protected readonly lists = LOOKUP_LISTS;
  protected readonly partners = signal<readonly PartnerItem[]>([]);
  protected readonly companies = signal<readonly BillingCompanyItem[]>([]);
  protected readonly loaded = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly search = signal('');
  protected readonly status = signal('active');
  protected readonly count = signal('active');
  protected readonly panelOpen = signal(false);
  protected readonly editing = signal<PartnerItem | null>(null);
  protected readonly busy = signal(false);
  protected readonly formError = signal<string | null>(null);

  protected readonly form = new FormGroup({
    name: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(200)] }),
    code: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(32)] }),
    isActive: new FormControl(true, { nonNullable: true }),
    billingCompanyId: new FormControl<string | null>(null, Validators.required),
    currency: new FormControl<string | null>('USD', Validators.required),
    paymentTermDays: new FormControl<number | null>(30, [Validators.required, Validators.min(0), Validators.max(365)]),
    address: new FormControl('', { nonNullable: true }),
    city: new FormControl('', { nonNullable: true }),
    state: new FormControl('', { nonNullable: true }),
    country: new FormControl('', { nonNullable: true }),
    contactName: new FormControl('', { nonNullable: true }),
    contactEmail: new FormControl('', { nonNullable: true, validators: Validators.email }),
    contactPhone: new FormControl('', { nonNullable: true }),
  });

  protected readonly shown = computed(() => {
    const term = this.search().trim().toLowerCase();
    return this.partners().filter(
      (partner) =>
        (!term || `${partner.name} ${partner.code}`.toLowerCase().includes(term)) &&
        (this.status() === '' || partner.isActive === (this.status() === 'active')),
    );
  });

  protected readonly stats = computed(() => {
    const active = this.partners().filter((partner) => partner.isActive);
    return {
      active: active.length,
      customers: this.partners().reduce((sum, partner) => sum + partner.activeCustomers, 0),
      terms: active.length ? Math.round(active.reduce((sum, partner) => sum + partner.paymentTermDays, 0) / active.length) : 0,
      noContact: active.filter((partner) => !partner.contactName).length,
    };
  });

  constructor() {
    void this.load();
    void this.api.billingCompanies().then((rows) => this.companies.set(rows), () => undefined);
  }

  protected place(partner: PartnerItem): string {
    return [partner.city, partner.state, partner.country].filter(Boolean).join(', ');
  }

  protected countOf(partner: PartnerItem): number {
    const count = this.count();
    return count === 'active' ? partner.activeCustomers : count === 'inactive' ? partner.inactiveCustomers : partner.activeCustomers + partner.inactiveCustomers;
  }

  protected customers(partner: PartnerItem): void {
    void this.router.navigate(['/clients'], { queryParams: { partner: partner.id } });
  }

  protected edit(partner: PartnerItem | null): void {
    if (!this.canManage) {
      return;
    }

    this.editing.set(partner);
    this.formError.set(null);
    this.form.reset({
      name: partner?.name ?? '',
      code: partner?.code ?? '',
      isActive: partner?.isActive ?? true,
      billingCompanyId: partner?.billingCompanyId ?? this.companies()[0]?.id ?? null,
      currency: partner?.currency ?? 'USD',
      paymentTermDays: partner?.paymentTermDays ?? 30,
      address: partner?.address ?? '',
      city: partner?.city ?? '',
      state: partner?.state ?? '',
      country: partner?.country ?? '',
      contactName: partner?.contactName ?? '',
      contactEmail: partner?.contactEmail ?? '',
      contactPhone: partner?.contactPhone ?? '',
    });
    this.panelOpen.set(true);
  }

  protected async save(): Promise<void> {
    this.form.markAllAsTouched();
    if (this.form.invalid) {
      this.formError.set('Fill in the name, code, billing company, currency and payment terms (0 to 365 days), and check the contact email.');
      return;
    }

    const value = this.form.getRawValue();
    this.busy.set(true);
    this.formError.set(null);
    try {
      this.partners.set(
        await this.api.savePartner(this.editing()?.id ?? null, {
          code: value.code.trim().toUpperCase(),
          name: value.name.trim(),
          billingCompanyId: value.billingCompanyId,
          currency: value.currency ?? 'USD',
          paymentTermDays: value.paymentTermDays ?? 0,
          address: value.address || null,
          city: value.city || null,
          state: value.state || null,
          country: value.country || null,
          contactName: value.contactName || null,
          contactEmail: value.contactEmail || null,
          contactPhone: value.contactPhone || null,
          isActive: value.isActive,
        }),
      );
      this.panelOpen.set(false);
    } catch (error) {
      this.formError.set(message(error, 'The partner could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }

  private async load(): Promise<void> {
    try {
      this.partners.set(await this.api.partners());
    } catch (error) {
      this.error.set(message(error, 'Partners could not be loaded.'));
    } finally {
      this.loaded.set(true);
    }
  }
}
