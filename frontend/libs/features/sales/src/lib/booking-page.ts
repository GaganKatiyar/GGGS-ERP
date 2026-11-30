import { Location } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { SalesApi } from '@gggs/shared/delivery';
import { EmployeeSelect } from '@gggs/shared/employee-reference';
import { LookupMultiSelect, LookupSelect, MasterDataApi } from '@gggs/shared/master-data';
import type {
  AttachmentPurpose,
  BookingAttachment,
  BookingCompanyOption,
  BookingCustomerContext,
  BookingCustomerOption,
  BookingPartnerOption,
  BookingView,
  FormFieldItem,
  LookupValue,
} from '@gggs/shared/models';
import { LOOKUP_LISTS } from '@gggs/shared/models';
import { OrgSelect } from '@gggs/shared/org-reference';
import { ConfirmationService } from 'primeng/api';
import { confirmBookingDelete } from './confirm-delete';
import {
  type BookingFormValue,
  DELIVERY_CONTACT,
  type SectionId,
  bookedValueOf,
  bookingForm,
  bookingProblems,
  contactGroup,
  milestoneGroup,
  patchForm,
  rateGroup,
  sectionsDone,
  toInput,
} from './booking-form';
import {
  CATEGORY_TEXT,
  DUE_RULES,
  MODEL_LABEL,
  STATUS_LABEL,
  categoryOf,
  dueRuleLabel,
  fileSize,
  fiscalLabel,
  message,
  money,
  monthsBetween,
  saveBlob,
  shareTotal,
  shortDate,
} from './sales-shared';
import { DeliveryDepartments } from './delivery-departments';

type Mode = 'create' | 'edit' | 'review' | 'read';

const SECTIONS: readonly { id: SectionId; label: string; optional?: boolean }[] = [
  { id: 'booking', label: 'Booking' },
  { id: 'team', label: 'Sales team' },
  { id: 'customer', label: 'Customer' },
  { id: 'project', label: 'Project' },
  { id: 'billing', label: 'Billing' },
  { id: 'documents', label: 'Documents' },
  { id: 'notes', label: 'Notes', optional: true },
  { id: 'extra', label: 'Additional details', optional: true },
];

/**
 * One booking, start to finish: sales adds and edits it, the approver reviews and corrects it while it
 * waits (and sees the customer code), and everyone else reads it. Approving happens on Approvals.
 */
@Component({
  selector: 'gggs-booking-page',
  imports: [ReactiveFormsModule, RouterLink, LookupSelect, LookupMultiSelect, EmployeeSelect, OrgSelect],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./sales-3d.css', './sales-list.css', './sales-form.css', './booking-page.css'],
  template: `
    <div class="s-head">
      <div>
        <h1>{{ heading() }}</h1>
        <p class="small muted">{{ subheading() }}</p>
      </div>
      @if (view(); as current) {
        <span [class]="'s-st s-st--' + current.booking.status">{{ statusLabel[current.booking.status] }}</span>
      }
      <div class="s-end">
        <a class="btn" routerLink="/sales/bookings">{{ editable() ? 'Cancel' : 'Back to bookings' }}</a>
        @if (view()?.can?.delete) {
          <button class="btn btn--ghost s-danger" type="button" [disabled]="busy()" (click)="remove()"><i class="pi pi-trash" aria-hidden="true"></i> Delete booking</button>
        }
        @switch (mode()) {
          @case ('review') {
            <a class="btn btn--primary" routerLink="/sales/approvals" [queryParams]="{ review: currentId() }"><i class="pi pi-check-square" aria-hidden="true"></i> Go to approval</a>
          }
          @case ('read') {
            @if (view()?.can?.withdraw) {
              <button class="btn" type="button" [disabled]="busy()" (click)="withdraw()">Withdraw to edit</button>
            }
            @if (canRaiseChange()) {
              <a class="btn btn--primary" routerLink="/sales/bookings/new" [queryParams]="{ from: currentId() }"><i class="pi pi-plus" aria-hidden="true"></i> Raise a change booking</a>
            }
          }
          @default {
            <button class="btn" type="button" [disabled]="busy()" (click)="save(false)">{{ busy() === 'save' ? 'Saving…' : 'Save draft' }}</button>
            <button class="btn btn--primary" type="button" [disabled]="!!busy()" (click)="save(true)">{{ busy() === 'submit' ? 'Submitting…' : 'Submit for approval' }}</button>
          }
        }
      </div>
    </div>

    @if (error()) {
      <p class="s-note s-note--crit" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i> {{ error() }}</p>
    }
    @if (notice()) {
      <p class="s-note s-note--ok" role="status"><i class="pi pi-check" aria-hidden="true"></i> {{ notice() }}</p>
    }
    @if (view()?.booking?.decisionComment; as comment) {
      <p class="s-note" [class.s-note--warn]="view()?.booking?.status === 'Returned'" [class.s-note--crit]="view()?.booking?.status === 'Rejected'">
        <b>{{ statusLabel[view()!.booking.status] }}{{ view()?.booking?.deciderName ? ' by ' + view()?.booking?.deciderName : '' }}:</b> {{ comment }}
      </p>
    }
    @if (mode() === 'review') {
      <p class="s-note">This booking is submitted and can't be changed here. Give the customer code, then approve, return or reject it on <a routerLink="/sales/approvals" [queryParams]="{ review: currentId() }">Approvals</a>.</p>
    }

    @if (loading()) {
      <p class="muted">Loading…</p>
    } @else {
      <div class="bf-wrap" [formGroup]="form">
        <aside class="bf-rail">
          <nav class="bf-toc" aria-label="Form sections">
            <div class="bf-prog"><span>{{ doneCount() }} of 6 sections done</span><i><b [style.width.%]="(doneCount() / 6) * 100"></b></i></div>
            @for (section of sections; track section.id) {
              <a [href]="'#bf-' + section.id" [class.bf-done]="done()[section.id]" [class.bf-opt]="section.optional" (click)="jump($event, section.id)">{{ section.label }}</a>
            }
          </nav>
          <div class="s-card s-card--pad bf-raise" aria-label="Booking summary">
            <div class="s-kv"><span>Booking category</span><b><span [class]="'s-cat s-cat--' + category()">{{ category() }}</span></b></div>
            <p class="xs muted bf-tight">{{ categoryText[category()] }} · set automatically</p>
            <div class="s-kv"><span>Year · quarter</span><b>{{ fiscal() }}</b></div>
            <div class="s-kv"><span>Engagement model</span><b>{{ modelLabel[value().model] }}</b></div>
            <div class="s-kv"><span>Booked value</span><b>{{ amount(bookedValue()) }}</b></div>
            @if (view()?.booking?.valueUsd !== null && view()?.booking?.valueUsd !== undefined && value().currency !== 'USD') {
              <div class="s-kv"><span>At approval, in USD</span><b>{{ money(view()!.booking.valueUsd!, 'USD') }}</b></div>
            }
            <div class="s-kv"><span>Billing milestones</span><b>{{ milestoneCount() }}</b></div>
          </div>
        </aside>

        <div class="bf-main">
          <!-- Booking -->
          <section class="s-sec" id="bf-booking">
            <div class="s-sec__h"><h2>Booking</h2></div>
            <div class="s-grid">
              <div class="s-f"><span>Booking type <b class="s-req">*</b></span><gggs-lookup-select placeholder="Select" [list]="lists.bookingType" formControlName="typeCode" ariaLabel="Booking type" /></div>
            </div>
          </section>

          <!-- Sales team -->
          <section class="s-sec" id="bf-team">
            <div class="s-sec__h"><h2>Sales team</h2></div>
            <div class="s-grid">
              <div class="s-f"><span>Account owner <b class="s-req">*</b></span><gggs-employee-select formControlName="ownerEmployeeId" ariaLabel="Account owner" /><span class="s-hint">Leave empty to book as yourself.</span></div>
              @if (shown('team.supporting')) {
                <div class="s-f"><span>Supporting sales owner @if (required('team.supporting')) {<b class="s-req">*</b>}</span><gggs-employee-select formControlName="supportingOwnerEmployeeId" ariaLabel="Supporting sales owner" /></div>
              }
              <div class="s-f s-span2">
                <span>Contract signed with <b class="s-req">*</b></span>
                <div class="bf-inline">
                  <div class="s-seg" role="radiogroup" aria-label="Contract signed with">
                    <label><input type="radio" formControlName="signedWith" value="company" /><span>Our company</span></label>
                    <label><input type="radio" formControlName="signedWith" value="partner" /><span>A partner</span></label>
                  </div>
                  @if (value().signedWith === 'partner') {
                    <select formControlName="partnerId" aria-label="Partner">
                      <option value="">Select</option>
                      @for (partner of partners(); track partner.id) {
                        <option [value]="partner.id">{{ partner.name }}</option>
                      }
                    </select>
                  } @else {
                    <select formControlName="contractCompanyId" aria-label="Our company">
                      <option value="">Select</option>
                      @for (company of companies(); track company.id) {
                        <option [value]="company.id">{{ company.name }}</option>
                      }
                    </select>
                  }
                </div>
              </div>
            </div>
          </section>

          <!-- Customer -->
          <section class="s-sec" id="bf-customer">
            <div class="s-sec__h">
              <h2>Customer</h2>
              <div class="s-seg" role="radiogroup" aria-label="Customer">
                <label><input type="radio" formControlName="customerMode" value="new" /><span>New customer</span></label>
                <label><input type="radio" formControlName="customerMode" value="existing" /><span>Existing customer</span></label>
              </div>
            </div>

            @if (value().customerMode === 'existing') {
              <label class="s-f">
                <span>Customer <b class="s-req">*</b></span>
                <select formControlName="existingClientId">
                  <option value="">Select</option>
                  @for (customer of customers(); track customer.id) {
                    <option [value]="customer.id">{{ customer.name }} ({{ customer.code }})</option>
                  }
                </select>
              </label>
              @if (customerContext(); as context) {
                <div class="bf-pick">
                  <div><b>{{ context.profile.name }}</b> <span class="muted small">{{ context.profile.code }}</span></div>
                  <div class="small muted">Customer since <b>{{ date(context.profile.customerSince) }}</b></div>
                </div>
                <div class="s-grid">
                  <label class="s-f"><span>Company website</span><input type="text" readonly [value]="context.profile.website ?? '—'" /></label>
                  <label class="s-f"><span>City</span><input type="text" readonly [value]="context.profile.city ?? '—'" /></label>
                  <label class="s-f s-span2"><span>Street</span><input type="text" readonly [value]="context.profile.address ?? '—'" /></label>
                  <label class="s-f"><span>Currency · payment terms</span><input type="text" readonly [value]="(context.profile.currency ?? '—') + ' · ' + (context.profile.paymentTermDays ?? '—') + ' days'" /></label>
                  <label class="s-f"><span>Open projects</span><input type="text" readonly [value]="context.projects.length" /></label>
                </div>
                <p class="s-hint">These come from the customer record. Contacts below are added to the customer on approval.</p>
              } @else {
                <p class="s-hint">Pick a customer to see its details.</p>
              }
            } @else {
              <div class="s-grid" formGroupName="customer">
                <label class="s-f s-span2"><span>Customer name <b class="s-req">*</b></span><input type="text" formControlName="name" maxlength="200" /></label>
                @if (shown('customer.code') || mode() === 'review') {
                  <label class="s-f">
                    <span>Customer code @if (required('customer.code') || mode() === 'review') {<b class="s-req">*</b>}</span>
                    <input type="text" formControlName="code" maxlength="32" placeholder="For example: SBF" />
                    <span class="s-hint">{{ mode() === 'review' ? 'Needed to approve. Give it on Approvals.' : 'Usually set by the approver.' }}</span>
                  </label>
                }
                @if (shown('customer.website')) {
                  <label class="s-f"><span>Company website @if (required('customer.website')) {<b class="s-req">*</b>}</span><input type="text" formControlName="website" maxlength="200" placeholder="example.com" /></label>
                }
                <div class="s-f"><span>Geography <b class="s-req">*</b></span><gggs-lookup-select placeholder="Select" [list]="lists.customerGeography" formControlName="geographyCode" ariaLabel="Geography" /></div>
                <div class="s-f"><span>Domain <b class="s-req">*</b></span><gggs-lookup-select placeholder="Select" [list]="lists.customerDomain" formControlName="domainCode" ariaLabel="Domain" /></div>
                @if (shown('customer.subDomain')) {
                  <div class="s-f"><span>Sub domain @if (required('customer.subDomain')) {<b class="s-req">*</b>}</span><gggs-lookup-select placeholder="Select" [list]="lists.customerSubDomain" [parent]="value().customer.domainCode ?? ''" formControlName="subDomainCode" ariaLabel="Sub domain" /></div>
                }
                @if (shown('customer.leadSource')) {
                  <div class="s-f"><span>Lead source @if (required('customer.leadSource')) {<b class="s-req">*</b>}</span><gggs-lookup-select placeholder="Select" [list]="lists.leadSource" formControlName="leadSourceCode" ariaLabel="Lead source" /></div>
                }
                @if (shown('customer.leadProcessing')) {
                  <div class="s-f"><span>Lead processing type @if (required('customer.leadProcessing')) {<b class="s-req">*</b>}</span><gggs-lookup-select placeholder="Select" [list]="lists.leadProcessing" formControlName="leadProcessingCode" ariaLabel="Lead processing type" /></div>
                }
                <div class="s-f s-full"><span class="bf-sub">Address</span></div>
                <label class="s-f s-span2"><span>Street <b class="s-req">*</b></span><input type="text" formControlName="address" maxlength="500" /></label>
                <label class="s-f"><span>City <b class="s-req">*</b></span><input type="text" formControlName="city" maxlength="100" /></label>
                <div class="s-f"><span>Country <b class="s-req">*</b></span><gggs-lookup-select placeholder="Select" [list]="lists.country" formControlName="countryCode" ariaLabel="Country" /></div>
                <div class="s-f"><span>State</span><gggs-lookup-select placeholder="Select" [list]="lists.state" [parent]="value().customer.countryCode ?? ''" formControlName="stateCode" ariaLabel="State" /></div>
                <label class="s-f"><span>Zip</span><input type="text" formControlName="postalCode" maxlength="20" /></label>
                @if (shown('customer.phone')) {
                  <label class="s-f"><span>Phone @if (required('customer.phone')) {<b class="s-req">*</b>}</span><input type="text" formControlName="phone" maxlength="40" /></label>
                }
                @if (shown('customer.newsletter')) {
                  <div class="s-f">
                    <span>Newsletter opt-out</span>
                    <div class="s-seg" role="radiogroup" aria-label="Newsletter opt-out">
                      <label><input type="radio" formControlName="newsletterOptOut" value="no" /><span>No</span></label>
                      <label><input type="radio" formControlName="newsletterOptOut" value="yes" /><span>Yes</span></label>
                    </div>
                  </div>
                }
                <p class="s-hint s-full">On approval the account owner becomes the customer's account manager; the currency, payment terms and contract party below become its billing defaults.</p>
              </div>
            }

            <div class="bf-block">
              <div class="s-sec__h">
                <h3>Contacts <b class="s-req">*</b></h3>
                @if (editable()) {
                  <button class="btn btn--sm" type="button" (click)="addContact()"><i class="pi pi-plus" aria-hidden="true"></i> Add contact</button>
                }
              </div>
              <div class="s-gt">
                <table class="s-table">
                  <thead>
                    <tr>
                      <th style="width: 32%">Name</th><th style="width: 21%">Job title</th><th style="width: 25%">Email</th><th style="width: 18%">Relationship</th>
                      <th style="width: 4%"></th>
                    </tr>
                  </thead>
                  <tbody formArrayName="contacts">
                    @for (contact of form.controls.contacts.controls; track contact; let i = $index) {
                      <tr [formGroupName]="i">
                        <td>
                          <div class="bf-name">
                            <select formControlName="salutation" aria-label="Salutation"><option>Mr.</option><option>Ms.</option><option>Dr.</option></select>
                            <input type="text" formControlName="name" placeholder="Full name" aria-label="Contact name" />
                          </div>
                        </td>
                        <td><input type="text" formControlName="jobTitle" aria-label="Job title" /></td>
                        <td><input type="email" formControlName="email" aria-label="Email" /></td>
                        <td><gggs-lookup-select placeholder="Select" [list]="lists.contactRelationship" formControlName="relationshipCode" ariaLabel="Relationship" /></td>
                        <td>
                          @if (editable() && form.controls.contacts.length > 1) {
                            <button class="s-x" type="button" aria-label="Remove contact" (click)="form.controls.contacts.removeAt(i)"><i class="pi pi-times" aria-hidden="true"></i></button>
                          }
                        </td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
              <p class="s-hint">Every booking needs a delivery contact; invoices go to the accounting contact.</p>
            </div>
          </section>

          <!-- Project -->
          <section class="s-sec" id="bf-project">
            <div class="s-sec__h">
              <h2>Project</h2>
              <div class="bf-inline">
                <div class="s-seg" role="radiogroup" aria-label="Project">
                  <label><input type="radio" formControlName="projectMode" value="new" /><span>New project</span></label>
                  <label><input type="radio" formControlName="projectMode" value="existing" [attr.disabled]="canPickProject() ? null : true" /><span>Existing project</span></label>
                </div>
                @if (!canPickProject()) {
                  <span class="s-hint">Existing projects need an existing customer.</span>
                }
              </div>
            </div>
            <div class="s-grid">
              @if (value().projectMode === 'existing' && canPickProject()) {
                <label class="s-f s-span2">
                  <span>Project <b class="s-req">*</b></span>
                  <select formControlName="existingProjectId">
                    <option value="">Select</option>
                    @for (project of customerContext()?.projects ?? []; track project.id) {
                      <option [value]="project.id">{{ project.code }} · {{ project.name }}</option>
                    }
                  </select>
                </label>
              } @else {
                <label class="s-f s-span2"><span>Project title <b class="s-req">*</b></span><input type="text" formControlName="projectTitle" maxlength="200" /></label>
              }
              <label class="s-f"><span>Start date <b class="s-req">*</b></span><input type="date" formControlName="startDate" /></label>
              <label class="s-f"><span>End date <b class="s-req">*</b></span><input type="date" formControlName="endDate" /></label>
              <label class="s-f"><span>Duration</span><input type="text" readonly [value]="duration()" /></label>
              @if (shown('project.po')) {
                <label class="s-f"><span>PO number @if (required('project.po')) {<b class="s-req">*</b>}</span><input type="text" formControlName="poNumber" maxlength="64" /></label>
                <label class="s-f"><span>PO date</span><input type="date" formControlName="poDate" /></label>
              }
              <div class="s-f"><span>Department <b class="s-req">*</b></span><gggs-org-select kind="departments" [topLevelOnly]="true" [where]="deliveryOnly()" formControlName="departmentId" placeholder="Select" ariaLabel="Department" /></div>
              <div class="s-f">
                <span>Engagement model <b class="s-req">*</b></span>
                <div class="s-seg" role="radiogroup" aria-label="Engagement model">
                  <label><input type="radio" formControlName="model" value="FixedPrice" /><span>Fixed price</span></label>
                  <label><input type="radio" formControlName="model" value="TimeAndMaterial" /><span>Time &amp; material</span></label>
                </div>
              </div>
              @if (shown('project.location')) {
                <div class="s-f"><span>Delivery location @if (required('project.location')) {<b class="s-req">*</b>}</span><gggs-lookup-select placeholder="Select" [list]="lists.deliveryLocation" formControlName="deliveryLocationCode" ariaLabel="Delivery location" /></div>
              }
              @if (shown('project.offering')) {
                <div class="s-f s-span2"><span>Offering @if (required('project.offering')) {<b class="s-req">*</b>}</span><gggs-lookup-multi-select [list]="lists.projectOffering" formControlName="offeringCodes" placeholder="Select" ariaLabel="Offering" /></div>
              }
            </div>
          </section>

          <!-- Billing -->
          <section class="s-sec" id="bf-billing">
            <div class="s-sec__h"><h2>Billing</h2><p>{{ fixed() ? 'Fixed price: a booked value split into billing milestones.' : 'Time & material: a rate card, billed each period as per actual.' }}</p></div>
            <div class="s-grid">
              <div class="s-f"><span>Currency <b class="s-req">*</b></span><gggs-lookup-select placeholder="Select" [list]="lists.currency" [showCode]="true" formControlName="currency" ariaLabel="Currency" /></div>
              <label class="s-f"><span>Payment terms (days) <b class="s-req">*</b></span><input type="number" min="0" max="365" formControlName="paymentTermDays" /></label>
              @if (fixed()) {
                <label class="s-f"><span>Booked value <b class="s-req">*</b></span><input type="number" min="0" formControlName="bookedValue" /></label>
                @if (shown('billing.hours')) {
                  <label class="s-f"><span>Budgeted hours @if (required('billing.hours')) {<b class="s-req">*</b>}</span><input type="number" min="0" formControlName="budgetedHours" /></label>
                }
              }
            </div>

            @if (fixed()) {
              <div class="bf-block">
                <div class="s-sec__h">
                  <h3>Billing milestones <b class="s-req">*</b></h3>
                  @if (editable()) {
                    <button class="btn btn--sm" type="button" (click)="form.controls.milestones.push(newMilestone())"><i class="pi pi-plus" aria-hidden="true"></i> Add milestone</button>
                  }
                </div>
                <div class="s-gt">
                  <table class="s-table">
                    <thead>
                      <tr><th style="width: 36%">Description</th><th class="r" style="width: 11%">Share %</th><th class="r" style="width: 15%">Value ({{ value().currency }})</th><th style="width: 19%">Invoice due</th><th style="width: 15%">Date</th><th style="width: 4%"></th></tr>
                    </thead>
                    <tbody formArrayName="milestones">
                      @for (milestone of form.controls.milestones.controls; track milestone; let i = $index) {
                        <tr [formGroupName]="i">
                          <td><input type="text" formControlName="description" placeholder="What is delivered" aria-label="Milestone" /></td>
                          <td><input type="number" min="0" max="100" step="0.01" formControlName="sharePercent" aria-label="Share" /></td>
                          <td class="s-calc">{{ amount(((value().milestones[i]?.sharePercent ?? 0) * bookedValue()) / 100) }}</td>
                          <td>
                            <select formControlName="dueRule" aria-label="Invoice due">
                              @for (rule of dueRules; track rule.value) {
                                <option [value]="rule.value">{{ rule.label }}</option>
                              }
                            </select>
                          </td>
                          <td><input type="date" formControlName="dueDate" aria-label="Date" /></td>
                          <td>
                            @if (editable() && form.controls.milestones.length > 1) {
                              <button class="s-x" type="button" aria-label="Remove milestone" (click)="form.controls.milestones.removeAt(i)"><i class="pi pi-times" aria-hidden="true"></i></button>
                            }
                          </td>
                        </tr>
                      }
                    </tbody>
                    <tfoot>
                      <tr>
                        <td>Total</td>
                        <td class="r" [style.color]="sharesOk() ? 'var(--gggs-color-success)' : 'var(--gggs-color-danger)'">{{ shares().toFixed(2) }}%</td>
                        <td class="r">{{ amount((bookedValue() * shares()) / 100) }}</td>
                        <td colspan="3" class="xs muted">Shares must add up to 100%</td>
                      </tr>
                    </tfoot>
                  </table>
                </div>
              </div>
            } @else {
              <div class="bf-block">
                <div class="s-sec__h">
                  <h3>Rate card <b class="s-req">*</b></h3>
                  @if (editable()) {
                    <button class="btn btn--sm" type="button" (click)="form.controls.rates.push(newRate())"><i class="pi pi-plus" aria-hidden="true"></i> Add role</button>
                  }
                </div>
                <div class="s-gt">
                  <table class="s-table">
                    <thead>
                      <tr>
                        <th style="width: 21%">Role or description</th><th style="width: 14%">Billing unit</th><th class="r" style="width: 11%">Rate</th>
                        <th class="r" style="width: 11%" title="Estimated units per month">Units / month</th><th class="r" style="width: 11%">Min. assured</th>
                        <th class="r" style="width: 12%" title="Estimated units over the contract">Contract units</th><th class="r" style="width: 16%">Estimated value</th><th style="width: 4%"></th>
                      </tr>
                    </thead>
                    <tbody formArrayName="rates">
                      @for (rate of form.controls.rates.controls; track rate; let i = $index) {
                        <tr [formGroupName]="i">
                          <td><input type="text" formControlName="role" placeholder="For example: Senior developer" aria-label="Role" /></td>
                          <td>
                            <select formControlName="unit" aria-label="Billing unit"><option value="PerHour">Per hour</option><option value="PerDay">Per day</option><option value="PerMonth">Per month</option></select>
                          </td>
                          <td><input type="number" min="0" formControlName="rate" aria-label="Rate" /></td>
                          <td><input type="number" min="0" formControlName="unitsPerMonth" aria-label="Units per month" /></td>
                          <td><input type="number" min="0" formControlName="minimumAssured" aria-label="Minimum assured billing" /></td>
                          <td><input type="number" min="0" formControlName="contractUnits" aria-label="Contract units" /></td>
                          <td class="s-calc">{{ amount((value().rates[i]?.rate ?? 0) * (value().rates[i]?.contractUnits ?? 0)) }}</td>
                          <td>
                            @if (editable() && form.controls.rates.length > 1) {
                              <button class="s-x" type="button" aria-label="Remove role" (click)="form.controls.rates.removeAt(i)"><i class="pi pi-times" aria-hidden="true"></i></button>
                            }
                          </td>
                        </tr>
                      }
                    </tbody>
                    <tfoot>
                      <tr><td colspan="6">Total booked value</td><td class="r">{{ amount(bookedValue()) }}</td><td></td></tr>
                    </tfoot>
                  </table>
                </div>
              </div>
              <div class="bf-inline bf-gen">
                <label class="s-f">
                  <span>Billing period <b class="s-req">*</b></span>
                  <select formControlName="billingPeriod"><option value="Monthly">Monthly</option><option value="Weekly">Weekly</option><option value="Fortnightly">Every two weeks</option><option value="OneTime">One-time</option></select>
                </label>
                @if (editable()) {
                  <button class="btn" type="button" [disabled]="busy() === 'generate'" (click)="generate()"><i class="pi pi-calendar" aria-hidden="true"></i> Generate milestones</button>
                }
                <span class="s-hint">Calendar based, from the project's start and end dates.</span>
              </div>
              <div class="s-gt">
                <table class="s-table">
                  <thead><tr><th style="width: 46%">Billing milestone</th><th class="r" style="width: 18%">Value</th><th style="width: 20%">Invoice due</th><th style="width: 16%">Date</th></tr></thead>
                  <tbody>
                    @for (milestone of value().milestones; track $index) {
                      <tr><td [title]="milestone.description">{{ milestone.description }}</td><td class="s-calc">As per actual</td><td>{{ ruleLabel(milestone.dueRule) }}</td><td class="num">{{ date(milestone.dueDate) }}</td></tr>
                    } @empty {
                      <tr><td colspan="4" class="s-empty">Set the project dates and press Generate milestones.</td></tr>
                    }
                  </tbody>
                </table>
              </div>
            }
            <div class="s-note">These are <b>billing milestones</b> (when we invoice). <b>Delivery milestones</b> (what the team delivers) are planned later by the project manager inside the project.</div>
          </section>

          <!-- Documents -->
          <section class="s-sec" id="bf-documents">
            <div class="s-sec__h"><h2>Documents</h2><p>The signed contract, and what delivery needs to start.</p></div>
            <div class="bf-block">
              <div class="s-sec__h">
                <h3>Signed contract <b class="s-req">*</b></h3>
                <span class="xs muted">{{ contractFiles().length ? contractFiles().length + ' attached' : value().customerMode === 'new' ? 'An MSA is required for a new customer' : 'Attach at least one' }}</span>
              </div>
              <div class="bf-docs">
                @for (type of documentTypes(); track type.code) {
                  @let file = contractFile(type.code);
                  @let needed = type.code === 'MSA' && value().customerMode === 'new' && !file;
                  <div class="bf-doc" [class.bf-doc--has]="!!file" [class.bf-doc--need]="needed">
                    <span class="bf-doc__ic"><i class="pi" [class.pi-check]="!!file" [class.pi-file]="!file" aria-hidden="true"></i></span>
                    <div class="bf-doc__t">
                      <b>{{ type.label }} @if (type.code === 'MSA' && value().customerMode === 'new') {<span class="bf-req-tag">required</span>}</b>
                      @if (file) {
                        <button type="button" class="btn--link xs" [title]="file.fileName" (click)="download(file)">{{ file.fileName }}</button>
                      } @else {
                        <span class="xs muted">Not attached</span>
                      }
                    </div>
                    @if (attachable()) {
                      @if (file) {
                        <button class="s-x" type="button" [attr.aria-label]="'Remove ' + type.label" (click)="detach(file)"><i class="pi pi-times" aria-hidden="true"></i></button>
                      }
                      <label class="btn btn--sm"><i class="pi pi-upload" aria-hidden="true"></i> {{ file ? 'Replace' : 'Attach' }}<input type="file" hidden [accept]="accept" (change)="attachContract(type.code, $event)" /></label>
                    }
                  </div>
                }
              </div>
            </div>
            @if (shown('documents.delivery')) {
              <div class="bf-block">
                <h3>Documents for delivery @if (required('documents.delivery')) {<b class="s-req">*</b>}</h3>
                @if (attachable()) {
                  <label class="bf-drop" [class.bf-drop--over]="dragOver()" (dragover)="$event.preventDefault(); dragOver.set(true)" (dragleave)="dragOver.set(false)" (drop)="dropDelivery($event)">
                    <i class="pi pi-upload" aria-hidden="true"></i>
                    <b>Drop files here or click to choose</b>
                    <span class="xs muted">Scope, requirements and contacts for the delivery team. Leave out prices and commercial terms. PDF, Office, email or images up to 15 MB.</span>
                    <input type="file" multiple hidden [accept]="accept" (change)="attachDelivery($event)" />
                  </label>
                }
                @if (deliveryFiles().length) {
                  <div class="bf-files">
                    @for (file of deliveryFiles(); track file.id) {
                      <span class="bf-file">
                        <i class="pi pi-file" aria-hidden="true"></i>
                        <button type="button" class="btn--link" [title]="file.fileName + ' · ' + size(file.sizeBytes)" (click)="download(file)">{{ file.fileName }}</button>
                        @if (attachable()) {
                          <button type="button" class="s-x" [attr.aria-label]="'Remove ' + file.fileName" (click)="detach(file)">×</button>
                        }
                      </span>
                    }
                  </div>
                } @else if (!attachable()) {
                  <p class="s-hint">No documents for delivery.</p>
                }
              </div>
            }
            @if (uploading()) {
              <p class="s-hint" role="status">Uploading…</p>
            }
            @if (!currentId() && editable()) {
              <p class="s-hint">Attaching the first file saves the booking as a draft, so the files have a place to go.</p>
            }
          </section>

          <!-- Notes -->
          @if (shown('notes.delivery') || shown('notes.accounts')) {
            <section class="s-sec" id="bf-notes">
              <div class="s-sec__h"><h2>Notes</h2></div>
              <div class="s-grid">
                @if (shown('notes.delivery')) {
                  <label class="s-f"><span>Notes to delivery @if (required('notes.delivery')) {<b class="s-req">*</b>}</span><textarea formControlName="notesToDelivery" maxlength="4000"></textarea></label>
                }
                @if (shown('notes.accounts')) {
                  <label class="s-f"><span>Notes to accounts @if (required('notes.accounts')) {<b class="s-req">*</b>}</span><textarea formControlName="notesToAccounts" maxlength="4000"></textarea></label>
                }
              </div>
            </section>
          }

          <!-- Additional details (custom fields) -->
          <section class="s-sec" id="bf-extra">
            <div class="s-sec__h">
              <h2>Additional details</h2>
              <p>Fields your organisation added. @if (canManageFields) {<a routerLink="/sales/form-fields">Manage</a>}</p>
            </div>
            @if (customFields().length) {
              <div class="s-grid" formGroupName="custom">
                @for (field of customFields(); track field.id) {
                  <div class="s-f" [class.s-span2]="field.type === 'LongText' || field.type === 'MultiSelect'">
                    <span>{{ field.label }} @if (field.required) {<b class="s-req">*</b>}<span class="s-custom">custom</span>@if (field.section !== 'Additional details') {<span class="xs muted"> · {{ field.section }}</span>}</span>
                    @switch (field.type) {
                      @case ('LongText') {
                        <textarea [formControlName]="field.key" [attr.aria-label]="field.label"></textarea>
                      }
                      @case ('Number') {
                        <input type="number" [formControlName]="field.key" [attr.aria-label]="field.label" />
                      }
                      @case ('Money') {
                        <input type="number" min="0" [formControlName]="field.key" [attr.aria-label]="field.label" />
                      }
                      @case ('Date') {
                        <input type="date" [formControlName]="field.key" [attr.aria-label]="field.label" />
                      }
                      @case ('YesNo') {
                        <select [formControlName]="field.key" [attr.aria-label]="field.label"><option value="">Select</option><option>Yes</option><option>No</option></select>
                      }
                      @case ('Person') {
                        <gggs-employee-select [formControlName]="field.key" [ariaLabel]="field.label" />
                      }
                      @case ('Dropdown') {
                        <select [formControlName]="field.key" [attr.aria-label]="field.label">
                          <option value="">Select</option>
                          @for (option of optionsOf(field); track option.code) {
                            <option [value]="option.code">{{ option.label }}</option>
                          }
                        </select>
                      }
                      @case ('MultiSelect') {
                        <div class="bf-checks" role="group" [attr.aria-label]="field.label">
                          @for (option of optionsOf(field); track option.code) {
                            <label><input type="checkbox" [checked]="picked(field.key, option.code)" [disabled]="!editable()" (change)="togglePick(field.key, option.code, $any($event.target).checked)" /> {{ option.label }}</label>
                          }
                        </div>
                      }
                      @default {
                        <input type="text" [formControlName]="field.key" [attr.aria-label]="field.label" />
                      }
                    }
                    @if (field.help) {
                      <span class="s-hint">{{ field.help }}</span>
                    }
                  </div>
                }
              </div>
            } @else {
              <p class="s-hint">No additional fields yet.</p>
            }
          </section>
        </div>
      </div>
    }
  `,
})
export class BookingPage {
  private readonly api = inject(SalesApi);
  private readonly deliveryDepartments = inject(DeliveryDepartments);
  /** Bookings name a delivery department; the dropdowns offer only those. */
  protected readonly deliveryOnly = this.deliveryDepartments.filter;
  private readonly masterData = inject(MasterDataApi);
  private readonly router = inject(Router);
  private readonly location = inject(Location);
  private readonly destroyRef = inject(DestroyRef);
  private readonly permissions = inject(PermissionStore);
  private readonly confirmation = inject(ConfirmationService);

  /** The booking's id from the route; absent on /sales/bookings/new. */
  readonly id = input<string>();
  /** On /new: a booking to raise a change against (same customer and project). */
  readonly from = input<string>();
  /** On /new: the won CRM deal the booking is raised from; its customer, contacts and value fill in. */
  readonly deal = input<string>();
  /** The CRM deal the first save tells, so the deal follows its booking. */
  private sourceDealId: string | null = null;

  protected readonly lists = LOOKUP_LISTS;
  protected readonly sections = SECTIONS;
  protected readonly statusLabel = STATUS_LABEL;
  protected readonly categoryText = CATEGORY_TEXT;
  protected readonly modelLabel = MODEL_LABEL;
  protected readonly dueRules = DUE_RULES;
  protected readonly money = money;
  protected readonly date = shortDate;
  protected readonly size = fileSize;
  protected readonly ruleLabel = dueRuleLabel;
  protected readonly accept = '.pdf,.doc,.docx,.xls,.xlsx,.ppt,.pptx,.png,.jpg,.jpeg,.eml,.msg';
  protected readonly canManageFields = this.permissions.has('admin.custom-field.manage');
  protected readonly newMilestone = () => milestoneGroup();
  protected readonly newRate = () => rateGroup();

  protected readonly form = bookingForm();
  protected readonly value = signal<BookingFormValue>(this.form.getRawValue());

  protected readonly loading = signal(true);
  protected readonly busy = signal<'' | 'save' | 'submit' | 'generate' | 'other'>('');
  protected readonly uploading = signal(false);
  protected readonly dragOver = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly view = signal<BookingView | null>(null);
  protected readonly savedId = signal<string | null>(null);
  protected readonly fields = signal<readonly FormFieldItem[]>([]);
  protected readonly customers = signal<readonly BookingCustomerOption[]>([]);
  protected readonly partners = signal<readonly BookingPartnerOption[]>([]);
  protected readonly companies = signal<readonly BookingCompanyOption[]>([]);
  protected readonly customerContext = signal<BookingCustomerContext | null>(null);
  protected readonly documentTypes = signal<readonly LookupValue[]>([]);
  private readonly listOptions = signal<Readonly<Record<string, readonly LookupValue[]>>>({});

  protected readonly currentId = computed(() => this.savedId() ?? this.id() ?? null);
  protected readonly mode = computed<Mode>(() => {
    const current = this.view();
    if (!this.currentId() || !current) {
      return 'create';
    }

    return current.can.review ? 'review' : current.can.edit ? 'edit' : 'read';
  });
  /** A submitted booking is read-only here; the approver decides (and gives the customer code) on Approvals. */
  protected readonly editable = computed(() => this.mode() === 'create' || this.mode() === 'edit');
  protected readonly attachable = computed(() => this.editable() && (!this.view() || this.view()!.can.attach));
  protected readonly attachments = computed(() => this.view()?.attachments ?? []);
  protected readonly contractFiles = computed(() => this.attachments().filter((file) => file.purpose === 'Contract'));
  protected readonly deliveryFiles = computed(() => this.attachments().filter((file) => file.purpose === 'Delivery'));
  /** The organisation's own fields on the booking form. */
  protected readonly customFields = computed(() => this.fields().filter((field) => field.kind === 'Custom' && field.visible && !field.isRemoved));

  protected readonly fixed = computed(() => this.value().model === 'FixedPrice');
  protected readonly bookedValue = computed(() => bookedValueOf(this.value()));
  protected readonly shares = computed(() => shareTotal(this.value().milestones));
  protected readonly sharesOk = computed(() => Math.abs(this.shares() - 100) < 0.01);
  protected readonly fiscal = computed(() => fiscalLabel(this.value().bookingDate));
  protected readonly canPickProject = computed(() => this.value().customerMode === 'existing' && !!this.value().existingClientId);
  protected readonly category = computed(() => categoryOf(this.value().customerMode === 'existing', this.canPickProject() && this.value().projectMode === 'existing'));
  protected readonly milestoneCount = computed(() => this.value().milestones.filter((milestone) => milestone.description.trim()).length);
  protected readonly duration = computed(() => {
    const months = monthsBetween(this.value().startDate || null, this.value().endDate || null);
    return months ? `${months} ${months === 1 ? 'month' : 'months'}` : '—';
  });
  protected readonly problems = computed(() =>
    bookingProblems(this.value(), { asked: (key) => this.required(key), customFields: this.customFields(), attachments: this.attachments() }),
  );
  protected readonly done = computed(() => sectionsDone(this.value(), this.problems()));
  protected readonly doneCount = computed(() => {
    const done = this.done();
    return (['booking', 'team', 'customer', 'project', 'billing', 'documents'] as const).filter((id) => done[id]).length;
  });
  protected readonly canRaiseChange = computed(() => {
    const booking = this.view()?.booking;
    return !!booking && booking.status === 'Approved' && this.permissions.has('sales.booking.create');
  });
  protected readonly heading = computed(() => {
    const booking = this.view()?.booking;
    if (!booking) {
      return 'Add booking';
    }

    return this.mode() === 'review' ? `Review ${booking.reference}` : booking.reference;
  });
  protected readonly subheading = computed(() => {
    const booking = this.view()?.booking;
    if (!booking) {
      return 'A booking creates the customer and the project once it is approved.';
    }

    return `${booking.customerName} · ${booking.projectTitle} · booked ${shortDate(booking.bookingDate)} by ${booking.ownerName ?? 'the account owner'}`;
  });

  constructor() {
    this.form.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => this.value.set(this.form.getRawValue()));

    // Picking a customer loads its details and projects, and takes its billing defaults.
    this.form.controls.existingClientId.valueChanges.pipe(takeUntilDestroyed()).subscribe((clientId) => void this.loadCustomer(clientId, true));
    this.form.controls.customerMode.valueChanges.pipe(takeUntilDestroyed()).subscribe((mode) => {
      if (mode === 'new') {
        this.form.patchValue({ projectMode: 'new', existingProjectId: '' });
      }
    });
    // Switching model swaps fixed-price milestones for generated calendar ones and back.
    this.form.controls.model.valueChanges.pipe(takeUntilDestroyed()).subscribe((model) => {
      const milestones = this.form.controls.milestones;
      milestones.clear();
      if (model === 'FixedPrice') {
        milestones.push(milestoneGroup());
      }
    });

    void this.loadLookups();

    effect(() => {
      const id = this.id();
      const from = this.from();
      const deal = this.deal();
      untracked(() => void this.load(id ?? null, from ?? null, deal ?? null));
    });
  }

  protected shown(key: string): boolean {
    const field = this.fields().find((item) => item.key === key);
    return field ? field.visible && !field.isRemoved : true;
  }

  protected required(key: string): boolean {
    const field = this.fields().find((item) => item.key === key);
    return !!field && field.visible && field.required && !field.isRemoved;
  }

  protected amount(value: number): string {
    return money(value, this.value().currency ?? 'USD');
  }

  protected contractFile(type: string): BookingAttachment | undefined {
    return this.contractFiles().find((file) => file.documentTypeCode === type);
  }

  protected optionsOf(field: FormFieldItem): readonly LookupValue[] {
    if (field.listCode) {
      return this.listOptions()[field.listCode] ?? [];
    }

    return field.options.map((option) => ({ code: option, label: option }) as LookupValue);
  }

  protected picked(key: string, code: string): boolean {
    return (this.value().custom[key] ?? '').split('|').includes(code);
  }

  protected togglePick(key: string, code: string, on: boolean): void {
    const control = this.form.controls.custom.controls[key];
    if (!control) {
      return;
    }

    const values = new Set(control.value ? control.value.split('|') : []);
    if (on) {
      values.add(code);
    } else {
      values.delete(code);
    }

    control.setValue([...values].join('|'));
  }

  protected jump(event: Event, id: SectionId): void {
    event.preventDefault();
    document.getElementById(`bf-${id}`)?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  protected addContact(): void {
    this.form.controls.contacts.push(contactGroup());
  }

  private async loadLookups(): Promise<void> {
    const [customers, partners, companies, documentTypes, fields] = await Promise.all([
      this.api.customers().catch(() => []),
      this.api.partners().catch(() => []),
      this.api.companies().catch(() => []),
      this.masterData.values(LOOKUP_LISTS.bookingDocumentType).catch(() => []),
      this.api.formFields().catch(() => []),
    ]);
    this.customers.set(customers);
    this.partners.set(partners.filter((partner) => partner.isActive));
    this.companies.set(companies);
    this.documentTypes.set(documentTypes);
    this.fields.set(fields);

    for (const field of fields.filter((item) => item.kind === 'Custom')) {
      if (!this.form.controls.custom.contains(field.key)) {
        this.form.controls.custom.addControl(field.key, new FormControl('', { nonNullable: true }));
      }
    }

    const listCodes = [...new Set(fields.map((field) => field.listCode).filter((code): code is string => !!code))];
    const loaded = await Promise.all(listCodes.map(async (code) => [code, await this.masterData.values(code).catch(() => [])] as const));
    this.listOptions.set(Object.fromEntries(loaded));
    this.applyMode();
  }

  private async load(id: string | null, from: string | null, deal: string | null): Promise<void> {
    this.loading.set(true);
    this.error.set(null);
    try {
      if (id) {
        const view = await this.api.get(id);
        this.show(view);
      } else if (from) {
        await this.prefillChange(from);
      } else if (deal) {
        await this.prefillDeal(deal);
      }
    } catch (error) {
      this.error.set(message(error, 'The booking could not be loaded.'));
    } finally {
      this.loading.set(false);
      this.applyMode();
    }
  }

  private show(view: BookingView): void {
    this.view.set(view);
    patchForm(this.form, view.booking);
    this.value.set(this.form.getRawValue());
    if (view.booking.existingClientId) {
      void this.loadCustomer(view.booking.existingClientId, false);
    }

    this.applyMode();
  }

  /** Read-only unless the viewer may change the booking now. */
  private applyMode(): void {
    if (this.editable()) {
      this.form.enable({ emitEvent: false });
    } else {
      this.form.disable({ emitEvent: false });
    }
  }

  /** A change booking: same customer and project, the original's commercial defaults. */
  private async prefillChange(fromId: string): Promise<void> {
    const source = (await this.api.get(fromId)).booking;
    if (!source.clientId) {
      return;
    }

    this.form.controls.contacts.clear({ emitEvent: false });
    for (const contact of source.contacts) {
      this.form.controls.contacts.push(contactGroup(contact), { emitEvent: false });
    }

    this.form.patchValue(
      {
        typeCode: 'CHANGE_REQUEST',
        ownerEmployeeId: source.ownerEmployeeId,
        supportingOwnerEmployeeId: source.supportingOwnerEmployeeId,
        signedWith: source.partnerId ? 'partner' : 'company',
        partnerId: source.partnerId ?? '',
        contractCompanyId: source.contractCompanyId ?? '',
        customerMode: 'existing',
        existingClientId: source.clientId,
        projectMode: source.projectId ? 'existing' : 'new',
        existingProjectId: source.projectId ?? '',
        departmentId: source.departmentId,
        deliveryLocationCode: source.deliveryLocationCode,
        offeringCodes: [...source.offeringCodes],
        currency: source.currency,
        paymentTermDays: source.paymentTermDays,
      },
      { emitEvent: false },
    );
    this.value.set(this.form.getRawValue());
    await this.loadCustomer(source.clientId, false);
    this.notice.set(`A change booking for ${source.customerName} · ${source.projectTitle}. Add what changes and its billing milestones.`);
  }

  /** A booking for a won CRM deal: its customer (or the company's details), contacts, title, value and owner. */
  private async prefillDeal(dealId: string): Promise<void> {
    const deal = await this.api.dealPrefill(dealId);
    this.sourceDealId = deal.dealId;
    if (deal.contacts.length) {
      this.form.controls.contacts.clear({ emitEvent: false });
      deal.contacts.forEach((contact, index) =>
        this.form.controls.contacts.push(contactGroup({ name: contact.name, jobTitle: contact.title, email: contact.email, relationshipCode: index === 0 ? DELIVERY_CONTACT : null }), { emitEvent: false }),
      );
    }

    this.form.patchValue(
      {
        ownerEmployeeId: deal.ownerEmployeeId,
        customerMode: deal.clientId ? 'existing' : 'new',
        existingClientId: deal.clientId ?? '',
        customer: deal.clientId ? {} : { name: deal.customerName, website: deal.website ?? '', city: deal.city ?? '', phone: deal.phone ?? '' },
        projectTitle: deal.projectTitle,
        currency: deal.currency,
        bookedValue: deal.value,
        notesToDelivery: deal.notesToDelivery ?? '',
      },
      { emitEvent: false },
    );
    if (deal.rates.length) {
      this.form.controls.rates.clear({ emitEvent: false });
      for (const rate of deal.rates) {
        this.form.controls.rates.push(rateGroup({ role: rate.role, unit: 'PerHour', rate: rate.rate, contractUnits: rate.hours }), { emitEvent: false });
      }
    }

    this.value.set(this.form.getRawValue());
    if (deal.clientId) {
      await this.loadCustomer(deal.clientId, true);
    }

    this.notice.set(`Filled in from the won deal “${deal.dealName}”. Check it, add the billing milestones and dates, then save; approving the booking creates the customer and project and links them to the deal.`);
  }

  private async loadCustomer(clientId: string, applyDefaults: boolean): Promise<void> {
    if (!clientId) {
      this.customerContext.set(null);
      return;
    }

    try {
      const context = await this.api.customer(clientId);
      this.customerContext.set(context);
      if (applyDefaults && this.editable()) {
        // The customer's defaults fill in; what it does not have keeps what was already chosen.
        const profile = context.profile;
        const party = profile.partnerId
          ? { signedWith: 'partner' as const, partnerId: profile.partnerId }
          : profile.billingCompanyId
            ? { signedWith: 'company' as const, contractCompanyId: profile.billingCompanyId }
            : {};
        this.form.patchValue({
          currency: profile.currency ?? this.form.controls.currency.value,
          paymentTermDays: profile.paymentTermDays ?? this.form.controls.paymentTermDays.value,
          ...party,
          existingProjectId: '',
        });
      }
    } catch (error) {
      this.error.set(message(error, 'The customer could not be loaded.'));
    }
  }

  protected async generate(): Promise<void> {
    const value = this.value();
    if (!value.startDate || !value.endDate) {
      this.error.set('Set the project start and end dates first.');
      return;
    }

    this.busy.set('generate');
    this.error.set(null);
    try {
      const milestones = await this.api.billingCalendar(value.startDate, value.endDate, value.billingPeriod);
      this.form.controls.milestones.clear();
      for (const milestone of milestones) {
        this.form.controls.milestones.push(milestoneGroup({ ...milestone, sharePercent: null }));
      }

      this.notice.set(`${milestones.length} billing ${milestones.length === 1 ? 'milestone' : 'milestones'} generated.`);
    } catch (error) {
      this.error.set(message(error, 'The milestones could not be generated.'));
    } finally {
      this.busy.set('');
    }
  }

  /** Saves (creating on first save); with submit, sends it for approval when nothing is missing. */
  protected async save(submit: boolean): Promise<string | null> {
    this.busy.set(submit ? 'submit' : 'save');
    this.error.set(null);
    this.notice.set(null);
    try {
      const creating = !this.currentId();
      let view = await this.api.save(this.currentId(), { ...toInput(this.form.getRawValue()), sourceDealId: creating ? this.sourceDealId : null });
      this.sourceDealId = null;
      this.remember(view);
      if (submit) {
        view = await this.api.submit(view.booking.id);
        this.show(view);
        this.notice.set(`Submitted ${view.booking.reference} for approval. The approvers have been told.`);
      } else {
        this.show(view);
        this.notice.set(this.mode() === 'review' ? 'Changes saved.' : `Saved ${view.booking.reference} as a draft.`);
      }

      return view.booking.id;
    } catch (error) {
      this.error.set(message(error, 'The booking could not be saved.'));
      return null;
    } finally {
      this.busy.set('');
    }
  }

  /** After the first save the page carries on as that booking, without reloading the form. */
  private remember(view: BookingView): void {
    if (!this.currentId()) {
      this.savedId.set(view.booking.id);
      this.location.replaceState(`/sales/bookings/${view.booking.id}`);
    }
  }

  protected async withdraw(): Promise<void> {
    const id = this.currentId();
    if (!id) {
      return;
    }

    this.busy.set('other');
    try {
      this.show(await this.api.withdraw(id));
      this.notice.set('Withdrawn. The booking is a draft again; submit it when ready.');
    } catch (error) {
      this.error.set(message(error, 'The booking could not be withdrawn.'));
    } finally {
      this.busy.set('');
    }
  }

  protected async remove(): Promise<void> {
    const id = this.currentId();
    const booking = this.view()?.booking;
    if (!id || !booking || !(await confirmBookingDelete(this.confirmation, booking))) {
      return;
    }

    this.busy.set('other');
    try {
      await this.api.remove(id);
      void this.router.navigate(['/sales/bookings']);
    } catch (error) {
      this.error.set(message(error, 'The booking could not be deleted.'));
      this.busy.set('');
    }
  }

  /** A booking needs an id before it can hold files: the first attachment saves it as a draft. */
  private async ensureSaved(): Promise<string | null> {
    return this.currentId() ?? (await this.save(false));
  }

  protected async attachContract(type: string, event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (file) {
      const existing = this.contractFile(type);
      await this.upload([file], 'Contract', type, existing);
    }
  }

  protected async attachDelivery(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const files = Array.from(input.files ?? []);
    input.value = '';
    await this.upload(files, 'Delivery', null);
  }

  protected async dropDelivery(event: DragEvent): Promise<void> {
    event.preventDefault();
    this.dragOver.set(false);
    await this.upload(Array.from(event.dataTransfer?.files ?? []), 'Delivery', null);
  }

  private async upload(files: readonly File[], purpose: AttachmentPurpose, type: string | null, replacing?: BookingAttachment): Promise<void> {
    if (!files.length) {
      return;
    }

    const id = await this.ensureSaved();
    if (!id) {
      return;
    }

    this.uploading.set(true);
    this.error.set(null);
    try {
      for (const file of files) {
        await this.api.attach(id, file, purpose, type);
      }

      if (replacing) {
        await this.api.removeAttachment(id, replacing.id);
      }

      await this.refreshFiles(id);
    } catch (error) {
      this.error.set(message(error, 'The file could not be attached.'));
      await this.refreshFiles(id);
    } finally {
      this.uploading.set(false);
    }
  }

  protected async detach(file: BookingAttachment): Promise<void> {
    const id = this.currentId();
    if (!id) {
      return;
    }

    try {
      await this.api.removeAttachment(id, file.id);
      await this.refreshFiles(id);
    } catch (error) {
      this.error.set(message(error, 'The file could not be removed.'));
    }
  }

  /** Refreshes the files (and abilities) without touching what is being typed. */
  private async refreshFiles(id: string): Promise<void> {
    const fresh = await this.api.get(id);
    this.view.set(fresh);
  }

  protected async download(file: BookingAttachment): Promise<void> {
    const id = this.currentId();
    if (!id) {
      return;
    }

    try {
      saveBlob(file.fileName, await this.api.attachmentContent(id, file.id));
    } catch (error) {
      this.error.set(message(error, 'The file could not be opened.'));
    }
  }
}
