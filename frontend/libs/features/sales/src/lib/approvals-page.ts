import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { SalesApi } from '@gggs/shared/delivery';
import { EmployeeSelect } from '@gggs/shared/employee-reference';
import { LookupMultiSelect, LookupSelect } from '@gggs/shared/master-data';
import type { ApprovalSetupView, BookingCompanyOption, BookingCustomer, BookingListItem, BookingSetup, BookingStatus, CustomerProfile } from '@gggs/shared/models';
import { LOOKUP_LISTS } from '@gggs/shared/models';
import { OrgSelect } from '@gggs/shared/org-reference';
import { SidePanel } from '@gggs/shared/ui';
import { CATEGORY_TEXT, MODEL_LABEL, STATUS_LABEL, compact, daysSince, dueRuleLabel, initials, message, money, shareTotal, shortDate } from './sales-shared';
import { DeliveryDepartments } from './delivery-departments';

type Tab = 'pending' | 'returned' | 'decided';

const TAB_STATUSES: Readonly<Record<Tab, readonly BookingStatus[]>> = {
  pending: ['Submitted'],
  returned: ['Returned'],
  decided: ['Approved', 'Rejected'],
};

function customerGroup() {
  return new FormGroup({
    name: new FormControl('', { nonNullable: true }),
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
    newsletterOptOut: new FormControl(false, { nonNullable: true }),
  });
}

function setupForm() {
  return new FormGroup({
    customerCode: new FormControl('', { nonNullable: true }),
    editCustomer: new FormControl(false, { nonNullable: true }),
    customer: customerGroup(),
    accountManagerEmployeeId: new FormControl<string | null>(null),
    billingCompanyId: new FormControl('', { nonNullable: true }),
    customerSince: new FormControl('', { nonNullable: true }),
    projectCode: new FormControl('', { nonNullable: true }),
    projectTitle: new FormControl('', { nonNullable: true }),
    businessUnitId: new FormControl<string | null>(null),
    departmentId: new FormControl<string | null>(null),
    serviceTypeCode: new FormControl<string | null>(null),
    categoryCode: new FormControl<string | null>(null),
    techStackCodes: new FormControl<string[]>([], { nonNullable: true }),
    subTechStackCodes: new FormControl<string[]>([], { nonNullable: true }),
    projectManagerEmployeeId: new FormControl<string | null>(null),
    comment: new FormControl('', { nonNullable: true }),
  });
}

const blank = (value: string | null | undefined): string | null => (value && value.trim() ? value.trim() : null);

/** The approver's queue: pending, returned and decided bookings; review opens the set-up and the decision. */
@Component({
  selector: 'gggs-approvals-page',
  imports: [ReactiveFormsModule, RouterLink, SidePanel, LookupSelect, LookupMultiSelect, EmployeeSelect, OrgSelect],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./sales-3d.css', './sales-list.css', './sales-form.css'],
  styles: `
    .ap-wrap { display: grid; gap: 0.75rem; }
    .ap-two { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 16rem), 1fr)); gap: 0.75rem; }
    .ap-decide textarea { width: 100%; min-height: 4.4rem; }
    .ap-row { display: flex; gap: 0.5rem; flex-wrap: wrap; justify-content: flex-end; }
    .ap-rv { display: flex; justify-content: space-between; gap: 0.75rem; flex-wrap: wrap; align-items: flex-start; }
    .ap-sub { font-size: 0.82rem; }
    .ap-sub span { font-weight: 400; }
  `,
  template: `
    <div class="s-head">
      <h1>Sales approvals</h1>
      <div class="s-pills">
        <span class="s-pill s-pill--info"><b>{{ pending().length }}</b> pending</span>
        <span class="s-pill"><b>{{ waitingValue() }}</b> waiting for approval</span>
        <span class="s-pill" [class.s-pill--warn]="oldest() > 3"><b>{{ oldest() }} {{ oldest() === 1 ? 'day' : 'days' }}</b> oldest</span>
        <span class="s-pill s-pill--ok"><b>{{ newCustomers() }}</b> new customers</span>
      </div>
      <p class="small muted s-full" style="flex-basis: 100%">Approving creates the customer and the project; the approver completes the set-up sales does not provide and names the team.</p>
    </div>

    @if (notice()) {
      <p class="s-note s-note--ok" role="status"><i class="pi pi-check" aria-hidden="true"></i> {{ notice() }}</p>
    }

    <section class="s-card s-fill">
      <div class="s-bar">
        <div class="s-seg" role="group" aria-label="Queue">
          @for (option of tabs; track option.value) {
            <button type="button" [attr.aria-pressed]="tab() === option.value" (click)="tab.set(option.value)">{{ option.label }} ({{ count(option.value) }})</button>
          }
        </div>
        <label class="s-search"><i class="pi pi-search" aria-hidden="true"></i><input type="search" placeholder="Search reference, customer, project or owner" aria-label="Search approvals" [value]="search()" (input)="search.set($any($event.target).value)" /></label>
      </div>
      <div class="s-scroll">
        <table class="s-table">
          <colgroup>
            <col style="width: 15%" /><col style="width: 24%" /><col class="h-md" style="width: 7%" /><col class="h-lg" style="width: 11%" /><col style="width: 12%" />
            <col class="h-xl" style="width: 12%" /><col style="width: 11%" /><col style="width: 8%" />
          </colgroup>
          <thead>
            <tr>
              <th>Booking</th><th>Customer · project</th><th class="h-md" title="Booking category">Cat.</th><th class="h-lg">Model</th><th class="r">Booked</th>
              <th class="h-xl">Account owner</th><th>{{ tab() === 'pending' ? 'Waiting' : 'Status' }}</th><th></th>
            </tr>
          </thead>
          <tbody>
            @if (loading()) {
              <tr><td colspan="8" class="s-empty">Loading…</td></tr>
            } @else if (error()) {
              <tr><td colspan="8" class="s-empty s-error">{{ error() }}</td></tr>
            } @else {
              @for (row of rows(); track row.id) {
                <tr class="s-row" tabindex="0" (click)="open(row.id)" (keydown.enter)="open(row.id)">
                  <td><span class="s-two num s-strong">{{ row.reference }}</span><span class="s-two">{{ date(row.bookingDate) }} · {{ row.typeLabel ?? row.typeCode }}</span></td>
                  <td [title]="row.customerName + ' · ' + row.projectTitle"><span class="s-two">{{ row.customerName }}</span><span class="s-two">{{ row.projectTitle }}</span></td>
                  <td class="h-md"><span [class]="'s-cat s-cat--' + row.category" [title]="categoryText[row.category]">{{ row.category }}</span></td>
                  <td class="h-lg"><span class="s-two">{{ row.model === 'FixedPrice' ? 'Fixed price' : 'T&M' }}</span><span class="s-two">{{ row.departmentName ?? '' }}</span></td>
                  <td class="r num"><span class="s-two">{{ money(row.bookedValue, row.currency) }}</span><span class="s-two">{{ row.currency !== 'USD' && row.bookedUsd !== null ? compact(row.bookedUsd, 'USD') : '' }}</span></td>
                  <td class="h-xl"><span class="s-av" aria-hidden="true">{{ initials(row.ownerName) }}</span>{{ row.ownerName ?? '—' }}</td>
                  <td>
                    @if (tab() === 'pending') {
                      @let days = waiting(row);
                      <span [class]="'s-st ' + (days > 3 ? 's-st--Returned' : 's-st--Submitted')">{{ days ? days + (days === 1 ? ' day' : ' days') : 'Today' }}</span>
                    } @else {
                      <span [class]="'s-st s-st--' + row.status">{{ statusLabel[row.status] }}</span>
                    }
                  </td>
                  <td class="r"><button class="btn btn--sm" type="button" (click)="$event.stopPropagation(); open(row.id)">{{ tab() === 'pending' ? 'Review' : 'View' }}</button></td>
                </tr>
              } @empty {
                <tr><td colspan="8" class="s-empty">{{ tab() === 'pending' ? 'Nothing waiting for approval.' : 'Nothing here.' }}</td></tr>
              }
            }
          </tbody>
        </table>
      </div>
      <div class="s-foot"><span>{{ rows().length }} {{ rows().length === 1 ? 'booking' : 'bookings' }}</span><span>· Click a row to review it</span></div>
    </section>

    <gggs-side-panel [(visible)]="panelOpen" [wide]="true" [title]="panelTitle()" [subtitle]="panelSubtitle()" saveLabel="" [error]="panelError()">
      @if (!reviewing()) {
        <p class="muted">Loading…</p>
      } @else {
        @let booking = reviewing()!.booking.booking;
        @let pendingReview = booking.status === 'Submitted';
        <div class="ap-wrap" [formGroup]="form">
          <div class="s-card s-card--pad">
            <div class="ap-rv">
              <div>
                <h2>{{ booking.customerName }}</h2>
                <p class="small muted">{{ booking.reference }} · booked {{ date(booking.bookingDate) }} by {{ booking.ownerName ?? 'the account owner' }}</p>
              </div>
              <div class="s-pills">
                <span [class]="'s-st s-st--' + booking.status">{{ statusLabel[booking.status] }}</span>
                <a class="btn btn--sm" [routerLink]="['/sales/bookings', booking.id]">{{ pendingReview ? 'Open the booking to edit' : 'Open the booking' }}</a>
              </div>
            </div>
            <div class="s-facts">
              <div><span>Project</span><b>{{ booking.projectTitle }}</b></div>
              <div><span>Category</span><b><span [class]="'s-cat s-cat--' + booking.category">{{ booking.category }}</span> {{ categoryText[booking.category] }}</b></div>
              <div><span>Booking type</span><b>{{ booking.typeCode }}</b></div>
              <div><span>Engagement model</span><b>{{ modelLabel[booking.model] }}</b></div>
              <div><span>Booked value</span><b class="num">{{ money(booking.bookedValue, booking.currency) }}</b></div>
              <div><span>Payment terms</span><b>{{ booking.paymentTermDays }} days</b></div>
              <div><span>Dates</span><b>{{ date(booking.startDate) }} – {{ date(booking.endDate) }}</b></div>
              <div><span>Contract signed with</span><b>{{ booking.partnerId ? 'A partner' : 'Our company' }}</b></div>
            </div>
            @if (booking.decisionComment) {
              <p class="s-note" [class.s-note--warn]="booking.status === 'Returned'" [class.s-note--crit]="booking.status === 'Rejected'"><b>{{ statusLabel[booking.status] }}:</b> {{ booking.decisionComment }}</p>
            }
          </div>

          <div class="s-card s-card--pad">
            <h3>Billing milestones</h3>
            <div class="s-gt">
              <table class="s-table">
                <thead><tr><th style="width: 48%">Milestone</th><th class="r">Share</th><th class="r">Value</th><th>Invoice due</th></tr></thead>
                <tbody>
                  @for (milestone of booking.milestones; track $index) {
                    <tr>
                      <td [title]="milestone.description">{{ milestone.description }}</td>
                      <td class="r num">{{ milestone.sharePercent !== null ? milestone.sharePercent + '%' : '—' }}</td>
                      <td class="r num">{{ milestone.sharePercent !== null ? money((booking.bookedValue * milestone.sharePercent) / 100, booking.currency) : 'As per actual' }}</td>
                      <td>{{ ruleLabel(milestone.dueRule) }}{{ milestone.dueDate ? ' · ' + date(milestone.dueDate) : '' }}</td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
          </div>

          <div class="ap-two">
            <div class="s-card s-card--pad">
              <h3>Checks</h3>
              <div class="s-checks">
                @for (problem of allProblems(); track problem) {
                  <div class="s-bad"><i class="pi pi-exclamation-triangle" aria-hidden="true"></i><span>{{ problem }}</span></div>
                } @empty {
                  <div class="s-good"><i class="pi pi-check" aria-hidden="true"></i><span>{{ booking.model === 'FixedPrice' ? 'Milestone shares add up to ' + shares(booking) + '%' : 'Billing milestones generated' }}</span></div>
                  <div class="s-good"><i class="pi pi-check" aria-hidden="true"></i><span>{{ booking.category === 'NN' ? 'MSA attached for the new customer' : 'Signed contract attached' }}</span></div>
                  <div class="s-good"><i class="pi pi-check" aria-hidden="true"></i><span>Delivery contact with an email</span></div>
                }
                @if (!booking.poNumber) {
                  <div class="s-soft"><i class="pi pi-info-circle" aria-hidden="true"></i><span>No PO number (optional)</span></div>
                }
              </div>
            </div>
            <div class="s-card s-card--pad">
              <h3>{{ booking.status === 'Approved' ? 'Approval created' : 'On approval' }}</h3>
              <div class="s-creates">
                <div><i class="pi pi-check" aria-hidden="true"></i><span>{{ booking.category === 'NN' ? 'Creates customer ' : 'Uses customer ' }}<b>{{ booking.customerName }}</b></span></div>
                <div><i class="pi pi-check" aria-hidden="true"></i><span>{{ booking.category === 'EE' ? 'Adds to project ' : 'Creates project ' }}<b>{{ booking.projectTitle }}</b></span></div>
                <div><i class="pi pi-check" aria-hidden="true"></i><span>Adds {{ booking.milestones.length }} billing milestones; the project manager then plans the delivery milestones</span></div>
                <div><i class="pi pi-check" aria-hidden="true"></i><span>Everyone named in the team is notified (in the app and by email)</span></div>
              </div>
            </div>
          </div>

          @if (pendingReview) {
            <!-- Customer set-up -->
            <div class="s-card s-card--pad">
              <div class="s-sec__h">
                <div>
                  <h3>Customer @if (booking.category === 'NN') {<span class="s-cat s-cat--NN">new</span>}</h3>
                  <p class="xs muted">{{ booking.category === 'NN' ? 'From the booking. Correct anything and fill in what sales did not provide; the customer is created with these details.' : 'Existing customer. Its record changes only if you edit it here.' }}</p>
                </div>
                @if (booking.category !== 'NN') {
                  <button class="btn btn--sm" type="button" (click)="toggleEditCustomer()">{{ editingCustomer() ? 'Stop editing' : 'Edit customer details' }}</button>
                }
              </div>
              <div class="s-grid">
                @if (booking.category === 'NN') {
                  <label class="s-f"><span>Customer code <b class="s-req">*</b></span><input type="text" formControlName="customerCode" maxlength="32" /><span class="s-hint">Short and unique; used on invoices.</span></label>
                } @else {
                  <label class="s-f"><span>Customer code</span><input type="text" readonly [value]="reviewing()!.booking.existingCustomer?.code ?? '—'" /></label>
                }
              </div>
              @if (editingCustomer()) {
                <div class="s-grid" formGroupName="customer">
                  <label class="s-f s-span2"><span>Customer name <b class="s-req">*</b></span><input type="text" formControlName="name" maxlength="200" /></label>
                  <label class="s-f"><span>Company website</span><input type="text" formControlName="website" maxlength="200" /></label>
                  <div class="s-f"><span>Geography <b class="s-req">*</b></span><gggs-lookup-select placeholder="Select" [list]="lists.customerGeography" formControlName="geographyCode" ariaLabel="Geography" /></div>
                  <div class="s-f"><span>Domain <b class="s-req">*</b></span><gggs-lookup-select placeholder="Select" [list]="lists.customerDomain" formControlName="domainCode" ariaLabel="Domain" /></div>
                  <div class="s-f"><span>Sub domain</span><gggs-lookup-select placeholder="Select" [list]="lists.customerSubDomain" [parent]="customerDomain() ?? ''" formControlName="subDomainCode" ariaLabel="Sub domain" /></div>
                  <div class="s-f"><span>Lead source</span><gggs-lookup-select placeholder="Select" [list]="lists.leadSource" formControlName="leadSourceCode" ariaLabel="Lead source" /></div>
                  <div class="s-f"><span>Lead processing type</span><gggs-lookup-select placeholder="Select" [list]="lists.leadProcessing" formControlName="leadProcessingCode" ariaLabel="Lead processing type" /></div>
                  <label class="s-f"><span>Phone</span><input type="text" formControlName="phone" maxlength="40" /></label>
                  <label class="s-f s-span2"><span>Street <b class="s-req">*</b></span><input type="text" formControlName="address" maxlength="500" /></label>
                  <label class="s-f"><span>City <b class="s-req">*</b></span><input type="text" formControlName="city" maxlength="100" /></label>
                  <div class="s-f"><span>Country <b class="s-req">*</b></span><gggs-lookup-select placeholder="Select" [list]="lists.country" formControlName="countryCode" ariaLabel="Country" /></div>
                  <div class="s-f"><span>State</span><gggs-lookup-select placeholder="Select" [list]="lists.state" [parent]="customerCountry() ?? ''" formControlName="stateCode" ariaLabel="State" /></div>
                  <label class="s-f"><span>Zip</span><input type="text" formControlName="postalCode" maxlength="20" /></label>
                </div>
              }
              <h3 class="ap-sub">Not on the booking form <span class="muted xs">· set here by the approver</span></h3>
              <div class="s-grid">
                <div class="s-f"><span>Account manager</span><gggs-employee-select everyone formControlName="accountManagerEmployeeId" ariaLabel="Account manager" /><span class="s-hint">Defaults to the account owner on the booking.</span></div>
                <label class="s-f">
                  <span>Billing company</span>
                  <select formControlName="billingCompanyId">
                    <option value="">Select</option>
                    @for (company of companies(); track company.id) {
                      <option [value]="company.id">{{ company.name }}</option>
                    }
                  </select>
                </label>
                <label class="s-f"><span>Customer since</span><input type="date" formControlName="customerSince" /></label>
              </div>
            </div>

            <!-- Project set-up -->
            <div class="s-card s-card--pad">
              <div>
                <h3>Project set-up @if (booking.category !== 'EE') {<span class="s-cat s-cat--EN">new</span>}</h3>
                <p class="xs muted">{{ booking.category !== 'EE' ? 'Sales gave the title, dates, unit, model and offering. Complete the rest; the project is created with it.' : 'Existing project: confirm or change its team. The billing milestones are added to it.' }}</p>
              </div>
              @if (booking.category !== 'EE') {
                <div class="s-grid">
                  <label class="s-f"><span>Project code</span><input type="text" formControlName="projectCode" maxlength="32" /><span class="s-hint">Given automatically; change it if you use your own codes.</span></label>
                  <label class="s-f s-span2"><span>Project title <b class="s-req">*</b></span><input type="text" formControlName="projectTitle" maxlength="200" /></label>
                  <div class="s-f"><span>Business unit</span><gggs-org-select kind="business-units" formControlName="businessUnitId" placeholder="Select" ariaLabel="Business unit" /></div>
                  <div class="s-f"><span>Department <b class="s-req">*</b></span><gggs-org-select kind="departments" [topLevelOnly]="true" [where]="deliveryOnly()" formControlName="departmentId" placeholder="Select" ariaLabel="Department" /></div>
                  <div class="s-f"><span>Project type</span><gggs-lookup-select placeholder="Select" [list]="lists.projectServiceType" formControlName="serviceTypeCode" ariaLabel="Project type" /></div>
                  <div class="s-f"><span>Project category <b class="s-req">*</b></span><gggs-lookup-select placeholder="Select" [list]="lists.projectCategory" formControlName="categoryCode" ariaLabel="Project category" /></div>
                  <div class="s-f s-span2"><span>Technology stack</span><gggs-lookup-multi-select [list]="lists.techStack" formControlName="techStackCodes" placeholder="Select" ariaLabel="Technology stack" /></div>
                  <div class="s-f s-span2">
                    <span>Sub technology stack</span>
                    <gggs-lookup-multi-select [list]="lists.subTechStack" [parents]="techStacks()" formControlName="subTechStackCodes" placeholder="Select" [emptyText]="techStacks().length ? 'No sub stacks for the stacks picked.' : 'Pick a technology stack first.'" ariaLabel="Sub technology stack" />
                    <span class="s-hint">Shows the options for the stacks you picked.</span>
                  </div>
                </div>
              }
              <h3 class="ap-sub">Team <span class="muted xs">· everyone named here is notified on approval</span></h3>
              <div class="s-grid">
                <div class="s-f">
                  <span>Project manager <b class="s-req">*</b></span>
                  <gggs-employee-select everyone formControlName="projectManagerEmployeeId" ariaLabel="Project manager" />
                  <span class="s-hint">Runs the project, plans its delivery milestones and builds its team.</span>
                </div>
              </div>
            </div>

            <!-- Decision -->
            <div class="s-card s-card--pad ap-decide">
              <label class="s-f"><span>Comment <span class="muted">(required to return or reject)</span></span><textarea formControlName="comment" maxlength="2000" placeholder="What needs to change, or a note with the approval"></textarea></label>
              <div class="ap-row">
                <button class="btn btn--ghost" type="button" [disabled]="!!busy()" (click)="saveSetup()">{{ busy() === 'setup' ? 'Saving…' : 'Save set-up' }}</button>
                <button class="btn" type="button" [disabled]="!!busy()" (click)="sendBack(true)">Reject</button>
                <button class="btn" type="button" [disabled]="!!busy()" (click)="sendBack(false)">Return for changes</button>
                <button class="btn btn--ok" type="button" [disabled]="!!busy()" (click)="approve()"><i class="pi pi-check" aria-hidden="true"></i> {{ busy() === 'approve' ? 'Approving…' : 'Approve and create' }}</button>
              </div>
            </div>
          }
        </div>
      }
    </gggs-side-panel>
  `,
})
export class ApprovalsPage {
  private readonly api = inject(SalesApi);
  private readonly deliveryDepartments = inject(DeliveryDepartments);
  /** Bookings name a delivery department; the dropdowns offer only those. */
  protected readonly deliveryOnly = this.deliveryDepartments.filter;
  private readonly router = inject(Router);

  /** `?review=<id>` opens that booking's review straight away (from the booking screen). */
  readonly review = input<string>();

  protected readonly lists = LOOKUP_LISTS;
  protected readonly statusLabel = STATUS_LABEL;
  protected readonly categoryText = CATEGORY_TEXT;
  protected readonly modelLabel = MODEL_LABEL;
  protected readonly money = money;
  protected readonly compact = compact;
  protected readonly initials = initials;
  protected readonly date = shortDate;
  protected readonly ruleLabel = dueRuleLabel;
  protected readonly tabs: readonly { value: Tab; label: string }[] = [
    { value: 'pending', label: 'Pending' },
    { value: 'returned', label: 'Returned' },
    { value: 'decided', label: 'Decided' },
  ];

  protected readonly form = setupForm();
  protected readonly tab = signal<Tab>('pending');
  protected readonly search = signal('');
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly bookings = signal<readonly BookingListItem[]>([]);
  protected readonly companies = signal<readonly BookingCompanyOption[]>([]);

  protected readonly panelOpen = signal(false);
  protected readonly reviewing = signal<ApprovalSetupView | null>(null);
  protected readonly panelError = signal<string | null>(null);
  protected readonly busy = signal<'' | 'setup' | 'approve' | 'return'>('');
  protected readonly editingCustomer = signal(false);
  protected readonly techStacks = signal<readonly string[]>([]);
  protected readonly customerDomain = signal<string | null>(null);
  protected readonly customerCountry = signal<string | null>(null);

  protected readonly pending = computed(() => this.bookings().filter((row) => row.status === 'Submitted'));
  protected readonly waitingValue = computed(() =>
    compact(this.pending().reduce((sum, row) => sum + (row.bookedUsd ?? (row.currency === 'USD' ? row.bookedValue : 0)), 0), 'USD'),
  );
  protected readonly oldest = computed(() => this.pending().reduce((max, row) => Math.max(max, this.waiting(row)), 0));
  protected readonly newCustomers = computed(() => this.pending().filter((row) => row.category === 'NN').length);
  protected readonly rows = computed(() => {
    const term = this.search().trim().toLowerCase();
    const statuses = TAB_STATUSES[this.tab()];
    return this.bookings()
      .filter((row) => statuses.includes(row.status))
      .filter((row) => !term || `${row.reference} ${row.customerName} ${row.projectTitle} ${row.ownerName ?? ''}`.toLowerCase().includes(term))
      .slice()
      .sort((a, b) => (this.tab() === 'pending' ? (a.submittedOn ?? a.bookingDate).localeCompare(b.submittedOn ?? b.bookingDate) : (b.decidedOn ?? b.bookingDate).localeCompare(a.decidedOn ?? a.bookingDate)));
  });
  protected readonly allProblems = computed(() => {
    const view = this.reviewing();
    return view ? [...new Set([...view.booking.problems, ...view.problems])] : [];
  });
  protected readonly panelTitle = computed(() => {
    const booking = this.reviewing()?.booking.booking;
    return booking ? (booking.status === 'Submitted' ? `Review ${booking.reference}` : booking.reference) : 'Review booking';
  });
  protected readonly panelSubtitle = computed(() => {
    const booking = this.reviewing()?.booking.booking;
    return booking ? `${booking.customerName} · ${booking.projectTitle}` : '';
  });

  constructor() {
    this.form.controls.techStackCodes.valueChanges.pipe(takeUntilDestroyed()).subscribe((codes) => this.techStacks.set(codes));
    this.form.controls.customer.controls.domainCode.valueChanges.pipe(takeUntilDestroyed()).subscribe((code) => this.customerDomain.set(code));
    this.form.controls.customer.controls.countryCode.valueChanges.pipe(takeUntilDestroyed()).subscribe((code) => this.customerCountry.set(code));
    void this.api.companies().then((rows) => this.companies.set(rows)).catch(() => undefined);
    void this.load();

    effect(() => {
      const id = this.review();
      if (id) {
        untracked(() => this.open(id));
      }
    });
  }

  protected count(tab: Tab): number {
    const statuses = TAB_STATUSES[tab];
    return this.bookings().filter((row) => statuses.includes(row.status)).length;
  }

  protected waiting(row: BookingListItem): number {
    return daysSince(row.submittedOn ?? row.bookingDate);
  }

  protected shares(booking: { milestones: readonly { sharePercent: number | null }[] }): string {
    return shareTotal(booking.milestones).toFixed(2);
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(null);
    try {
      this.bookings.set((await this.api.list({})).items.filter((row) => row.status !== 'Draft'));
    } catch (error) {
      this.error.set(message(error, 'The approvals could not be loaded.'));
    } finally {
      this.loading.set(false);
    }
  }

  protected async open(id: string): Promise<void> {
    this.reviewing.set(null);
    this.panelError.set(null);
    this.editingCustomer.set(false);
    this.panelOpen.set(true);
    try {
      this.fill(await this.api.setup(id));
    } catch (error) {
      this.panelError.set(message(error, 'The booking could not be loaded.'));
    }
  }

  private fill(view: ApprovalSetupView): void {
    this.reviewing.set(view);
    const booking = view.booking.booking;
    const setup = view.setup;
    const isNew = booking.category === 'NN';
    const customer: Partial<BookingCustomer> | CustomerProfile | null = setup.customerEdits ?? (isNew ? booking.customer : view.booking.existingCustomer);
    this.editingCustomer.set(isNew || !!setup.customerEdits);
    this.form.reset({
      customerCode: setup.customerCode ?? '',
      editCustomer: isNew || !!setup.customerEdits,
      customer: {
        name: customer?.name ?? booking.customerName,
        website: customer?.website ?? '',
        geographyCode: customer?.geographyCode ?? null,
        domainCode: customer?.domainCode ?? null,
        subDomainCode: customer?.subDomainCode ?? null,
        leadSourceCode: customer?.leadSourceCode ?? null,
        leadProcessingCode: customer?.leadProcessingCode ?? null,
        address: customer?.address ?? '',
        city: customer?.city ?? '',
        stateCode: customer?.stateCode ?? null,
        postalCode: customer?.postalCode ?? '',
        countryCode: customer?.countryCode ?? null,
        phone: customer?.phone ?? '',
        newsletterOptOut: (customer as Partial<BookingCustomer> | null)?.newsletterOptOut ?? false,
      },
      accountManagerEmployeeId: setup.accountManagerEmployeeId,
      billingCompanyId: setup.billingCompanyId ?? '',
      customerSince: setup.customerSince ?? '',
      projectCode: setup.projectCode ?? '',
      projectTitle: setup.projectTitle ?? booking.projectTitle,
      businessUnitId: setup.businessUnitId,
      departmentId: setup.departmentId,
      serviceTypeCode: setup.serviceTypeCode,
      categoryCode: setup.categoryCode,
      techStackCodes: [...setup.techStackCodes],
      subTechStackCodes: [...setup.subTechStackCodes],
      projectManagerEmployeeId: setup.team.projectManagerEmployeeId,
      comment: '',
    });
  }

  protected toggleEditCustomer(): void {
    this.editingCustomer.set(!this.editingCustomer());
    this.form.controls.editCustomer.setValue(this.editingCustomer());
  }

  private setup(): BookingSetup {
    const value = this.form.getRawValue();
    const booking = this.reviewing()!.booking.booking;
    const c = value.customer;
    return {
      customerCode: blank(value.customerCode)?.toUpperCase() ?? null,
      customerEdits: this.editingCustomer()
        ? {
            name: c.name.trim(),
            code: blank(value.customerCode)?.toUpperCase() ?? null,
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
            newsletterOptOut: c.newsletterOptOut,
          }
        : null,
      accountManagerEmployeeId: value.accountManagerEmployeeId,
      billingCompanyId: blank(value.billingCompanyId),
      customerSince: blank(value.customerSince),
      projectCode: booking.category === 'EE' ? null : blank(value.projectCode),
      projectTitle: booking.category === 'EE' ? null : blank(value.projectTitle),
      businessUnitId: value.businessUnitId,
      departmentId: value.departmentId,
      serviceTypeCode: value.serviceTypeCode,
      categoryCode: value.categoryCode,
      techStackCodes: value.techStackCodes,
      subTechStackCodes: value.subTechStackCodes,
      team: { projectManagerEmployeeId: value.projectManagerEmployeeId },
    };
  }

  protected async saveSetup(): Promise<void> {
    const booking = this.reviewing()?.booking.booking;
    if (!booking) {
      return;
    }

    this.busy.set('setup');
    this.panelError.set(null);
    try {
      const comment = this.form.controls.comment.value;
      this.fill(await this.api.saveSetup(booking.id, this.setup()));
      this.form.controls.comment.setValue(comment);
    } catch (error) {
      this.panelError.set(message(error, 'The set-up could not be saved.'));
    } finally {
      this.busy.set('');
    }
  }

  protected async approve(): Promise<void> {
    const booking = this.reviewing()?.booking.booking;
    if (!booking) {
      return;
    }

    this.busy.set('approve');
    this.panelError.set(null);
    try {
      const result = await this.api.approve(booking.id, blank(this.form.controls.comment.value), this.setup());
      this.panelOpen.set(false);
      this.notice.set(`Approved ${result.booking.reference}: ${result.booking.category === 'NN' ? 'customer and project created' : result.booking.category === 'EN' ? 'project created' : 'project extended'}, and the team has been told.`);
      this.clearReviewParam();
      await this.load();
    } catch (error) {
      this.panelError.set(message(error, 'The booking could not be approved.'));
    } finally {
      this.busy.set('');
    }
  }

  protected async sendBack(reject: boolean): Promise<void> {
    const booking = this.reviewing()?.booking.booking;
    const comment = blank(this.form.controls.comment.value);
    if (!booking) {
      return;
    }

    if (!comment) {
      this.panelError.set(reject ? 'Say why the booking is rejected.' : 'Say what needs to change.');
      return;
    }

    this.busy.set('return');
    this.panelError.set(null);
    try {
      const result = await this.api.sendBack(booking.id, comment, reject);
      this.panelOpen.set(false);
      this.notice.set(`${reject ? 'Rejected' : 'Returned'} ${result.booking.reference}. The account owner has been told.`);
      this.clearReviewParam();
      await this.load();
    } catch (error) {
      this.panelError.set(message(error, reject ? 'The booking could not be rejected.' : 'The booking could not be returned.'));
    } finally {
      this.busy.set('');
    }
  }

  private clearReviewParam(): void {
    if (this.review()) {
      void this.router.navigate([], { queryParams: { review: null }, queryParamsHandling: 'merge', replaceUrl: true });
    }
  }
}
