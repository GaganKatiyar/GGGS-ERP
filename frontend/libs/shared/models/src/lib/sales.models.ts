// Sales bookings (`/api/v1/sales`): what sales books, what the approver completes, and the form's fields.

export type BookingStatus = 'Draft' | 'Submitted' | 'Returned' | 'Approved' | 'Rejected';
export type EngagementModel = 'FixedPrice' | 'TimeAndMaterial';
export type MilestoneDueRule = 'Immediate' | 'MilestoneStart' | 'MilestoneCompletion' | 'SpecificDate';
export type BillingPeriod = 'Monthly' | 'Weekly' | 'Fortnightly' | 'OneTime';
export type BillingUnit = 'PerHour' | 'PerDay' | 'PerMonth';
export type AttachmentPurpose = 'Contract' | 'Delivery';
/** NN new customer and project, EN existing customer with a new project, EE existing both. */
export type BookingCategory = 'NN' | 'EN' | 'EE';

export interface BookingCustomer {
  readonly name: string;
  readonly code: string | null;
  readonly website: string | null;
  readonly geographyCode: string | null;
  readonly domainCode: string | null;
  readonly subDomainCode: string | null;
  readonly leadSourceCode: string | null;
  readonly leadProcessingCode: string | null;
  readonly address: string | null;
  readonly city: string | null;
  readonly stateCode: string | null;
  readonly postalCode: string | null;
  readonly countryCode: string | null;
  readonly phone: string | null;
  readonly newsletterOptOut: boolean;
}

export interface BookingContact {
  readonly salutation: string | null;
  readonly name: string;
  readonly jobTitle: string | null;
  readonly email: string | null;
  readonly relationshipCode: string | null;
  readonly stakeholderRoleCode: string | null;
}

export interface BookingMilestone {
  readonly description: string;
  /** Share of a fixed-price value; null for T&M (billed as per actual). */
  readonly sharePercent: number | null;
  readonly dueRule: MilestoneDueRule;
  readonly dueDate: string | null;
  readonly projectMilestoneId?: string | null;
}

export interface BookingRate {
  readonly role: string;
  readonly unit: BillingUnit;
  readonly rate: number;
  readonly unitsPerMonth: number | null;
  readonly minimumAssured: number | null;
  readonly contractUnits: number;
}

/** What the booking form sends. No booking date: the server sets it to today on the first save. */
export interface BookingInput {
  readonly typeCode: string;
  readonly ownerEmployeeId: string | null;
  readonly supportingOwnerEmployeeId: string | null;
  readonly partnerId: string | null;
  readonly contractCompanyId: string | null;
  readonly existingClientId: string | null;
  readonly customer: BookingCustomer | null;
  readonly contacts: readonly BookingContact[];
  readonly existingProjectId: string | null;
  readonly projectTitle: string | null;
  readonly startDate: string | null;
  readonly endDate: string | null;
  readonly poNumber: string | null;
  readonly poDate: string | null;
  readonly departmentId: string | null;
  readonly model: EngagementModel;
  readonly deliveryLocationCode: string | null;
  readonly offeringCodes: readonly string[];
  readonly currency: string;
  readonly paymentTermDays: number;
  readonly bookedValue: number | null;
  readonly budgetedHours: number | null;
  readonly billingPeriod: BillingPeriod | null;
  readonly milestones: readonly BookingMilestone[];
  readonly rates: readonly BookingRate[];
  readonly notesToDelivery: string | null;
  readonly notesToAccounts: string | null;
  readonly customValues: Readonly<Record<string, string>>;
  /** On a new booking: the won CRM deal it is raised from, which then follows the booking. */
  readonly sourceDealId?: string | null;
}

/** What Add booking fills in from a won CRM deal (`/api/v1/crm/deals/{id}/booking-prefill`). */
export interface DealBookingPrefill {
  readonly dealId: string;
  readonly dealName: string;
  readonly clientId: string | null;
  readonly customerName: string;
  readonly website: string | null;
  readonly city: string | null;
  readonly phone: string | null;
  readonly contacts: readonly { readonly name: string; readonly title: string | null; readonly email: string | null }[];
  readonly projectTitle: string;
  readonly value: number;
  readonly currency: string;
  readonly ownerEmployeeId: string;
  readonly notesToDelivery: string | null;
  readonly rates: readonly { readonly role: string; readonly rate: number; readonly hours: number }[];
}

export interface BookingQuery {
  readonly search?: string;
  readonly status?: BookingStatus | '';
  readonly model?: EngagementModel | '';
  readonly ownerEmployeeId?: string;
  readonly fiscalYear?: number | null;
  readonly quarter?: number | null;
  readonly category?: BookingCategory | '';
  readonly typeCode?: string;
  readonly departmentId?: string;
  readonly partnerId?: string;
  readonly customer?: string;
  readonly from?: string;
  readonly to?: string;
  readonly minUsd?: number | null;
  /** "mine", "pending" or "in-hand". */
  readonly view?: string;
}

export interface BookingListItem {
  readonly id: string;
  readonly reference: string;
  readonly bookingDate: string;
  readonly fiscalYear: number;
  readonly quarter: number;
  readonly typeCode: string;
  readonly typeLabel: string | null;
  readonly status: BookingStatus;
  readonly category: BookingCategory;
  readonly ownerEmployeeId: string;
  readonly ownerName: string | null;
  readonly partnerId: string | null;
  readonly partnerName: string | null;
  readonly customerName: string;
  readonly clientId: string | null;
  readonly projectTitle: string;
  readonly projectId: string | null;
  readonly departmentId: string | null;
  readonly departmentName: string | null;
  readonly model: EngagementModel;
  readonly currency: string;
  readonly bookedValue: number;
  readonly invoiced: number;
  readonly inHand: number;
  readonly bookedUsd: number | null;
  readonly bookedInr: number | null;
  readonly invoicedUsd: number | null;
  readonly invoicedInr: number | null;
  readonly submittedOn: string | null;
  readonly decidedOn: string | null;
  /** A draft the signed-in user may delete: a tenant administrator, or its own sales owner. */
  readonly canDelete: boolean;
}

export interface BookingTotals {
  readonly booked: number;
  readonly invoiced: number;
  readonly inHand: number;
  readonly pending: number;
}

export interface BookingList {
  readonly items: readonly BookingListItem[];
  readonly usd: BookingTotals;
  readonly inr: BookingTotals;
  /** Bookings whose month has no exchange rate yet, left out of the converted totals. */
  readonly missingRates: number;
}

export interface BookingAttachment {
  readonly id: string;
  readonly purpose: AttachmentPurpose;
  readonly documentTypeCode: string | null;
  readonly fileName: string;
  readonly contentType: string;
  readonly sizeBytes: number;
  readonly uploadedByName: string | null;
  readonly uploadedOn: string;
}

export interface BookingAbilities {
  readonly edit: boolean;
  readonly submit: boolean;
  readonly withdraw: boolean;
  readonly delete: boolean;
  readonly review: boolean;
  readonly attach: boolean;
}

/** The approver names the project manager; they build the rest of the team in the project. */
export interface BookingTeam {
  readonly projectManagerEmployeeId: string | null;
}

export interface BookingSetup {
  readonly customerCode: string | null;
  readonly customerEdits: BookingCustomer | null;
  readonly accountManagerEmployeeId: string | null;
  readonly billingCompanyId: string | null;
  readonly customerSince: string | null;
  readonly projectCode: string | null;
  readonly projectTitle: string | null;
  readonly businessUnitId: string | null;
  readonly departmentId: string | null;
  readonly serviceTypeCode: string | null;
  readonly categoryCode: string | null;
  readonly techStackCodes: readonly string[];
  readonly subTechStackCodes: readonly string[];
  readonly team: BookingTeam;
}

export interface BookingDetail {
  readonly id: string;
  readonly reference: string;
  readonly status: BookingStatus;
  readonly category: BookingCategory;
  readonly bookingDate: string;
  readonly fiscalYear: number;
  readonly quarter: number;
  readonly typeCode: string;
  readonly ownerEmployeeId: string;
  readonly ownerName: string | null;
  readonly supportingOwnerEmployeeId: string | null;
  readonly supportingOwnerName: string | null;
  readonly partnerId: string | null;
  readonly contractCompanyId: string | null;
  readonly existingClientId: string | null;
  readonly clientId: string | null;
  readonly customerName: string;
  readonly customer: BookingCustomer | null;
  readonly contacts: readonly BookingContact[];
  readonly existingProjectId: string | null;
  readonly projectId: string | null;
  readonly projectTitle: string;
  readonly startDate: string | null;
  readonly endDate: string | null;
  readonly poNumber: string | null;
  readonly poDate: string | null;
  readonly departmentId: string | null;
  readonly model: EngagementModel;
  readonly deliveryLocationCode: string | null;
  readonly offeringCodes: readonly string[];
  readonly currency: string;
  readonly paymentTermDays: number;
  readonly bookedValue: number;
  readonly budgetedHours: number | null;
  readonly billingPeriod: BillingPeriod | null;
  readonly milestones: readonly BookingMilestone[];
  readonly rates: readonly BookingRate[];
  readonly notesToDelivery: string | null;
  readonly notesToAccounts: string | null;
  readonly customValues: Readonly<Record<string, string>>;
  readonly setup: BookingSetup | null;
  readonly submittedOn: string | null;
  readonly decidedOn: string | null;
  readonly deciderName: string | null;
  readonly decisionComment: string | null;
  readonly valueUsd: number | null;
  readonly valueInr: number | null;
}

export interface CustomerProfile {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly website: string | null;
  readonly geographyCode: string | null;
  readonly domainCode: string | null;
  readonly subDomainCode: string | null;
  readonly leadSourceCode: string | null;
  readonly leadProcessingCode: string | null;
  readonly address: string | null;
  readonly city: string | null;
  readonly stateCode: string | null;
  readonly postalCode: string | null;
  readonly countryCode: string | null;
  readonly phone: string | null;
  readonly customerSince: string | null;
  readonly accountManagerEmployeeId: string | null;
  readonly billingCompanyId: string | null;
  readonly partnerId: string | null;
  readonly currency: string | null;
  readonly paymentTermDays: number | null;
}

export interface CustomerProjectTeam {
  readonly projectManagerEmployeeId: string | null;
  readonly deliveryManagerEmployeeId: string | null;
  readonly accountManagerEmployeeId: string | null;
  readonly programManagerEmployeeId: string | null;
  readonly onsiteManagerEmployeeId: string | null;
  readonly projectLeadEmployeeId: string | null;
}

export interface CustomerProjectOption {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  /** "FixedPrice" or "TimeAndMaterial". */
  readonly billingModel: string;
  readonly currency: string;
  readonly team: CustomerProjectTeam;
}

export interface BookingView {
  readonly booking: BookingDetail;
  readonly attachments: readonly BookingAttachment[];
  readonly can: BookingAbilities;
  /** What is still missing before the booking can be submitted (or approved). */
  readonly problems: readonly string[];
  readonly existingCustomer: CustomerProfile | null;
  readonly existingProject: CustomerProjectOption | null;
}

export interface ApprovalSetupView {
  readonly booking: BookingView;
  readonly setup: BookingSetup;
  readonly problems: readonly string[];
}

export interface BookingCustomerOption {
  readonly id: string;
  readonly code: string;
  readonly name: string;
}

export interface BookingCustomerContext {
  readonly profile: CustomerProfile;
  readonly projects: readonly CustomerProjectOption[];
}

export interface BookingPartnerOption {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly currency: string;
  readonly paymentTermDays: number;
  readonly billingCompanyId: string | null;
  readonly isActive: boolean;
}

export interface BookingCompanyOption {
  readonly id: string;
  readonly name: string;
}

export type FormFieldKind = 'Core' | 'Standard' | 'Custom';
export type FormFieldType = 'Text' | 'LongText' | 'Number' | 'Money' | 'Date' | 'Dropdown' | 'MultiSelect' | 'YesNo' | 'Person';

export interface FormFieldItem {
  readonly id: string;
  readonly key: string;
  readonly section: string;
  readonly label: string;
  readonly kind: FormFieldKind;
  readonly type: FormFieldType;
  readonly required: boolean;
  readonly visible: boolean;
  readonly sortOrder: number;
  readonly help: string | null;
  readonly listCode: string | null;
  readonly options: readonly string[];
  readonly isRemoved: boolean;
}

export interface FormFieldInput {
  readonly section: string;
  readonly label: string;
  readonly type: FormFieldType;
  readonly required: boolean;
  readonly help: string | null;
  readonly listCode: string | null;
  readonly options: readonly string[];
}

/** Where a billing milestone stands for invoicing. */
export type BillingState = 'Overdue' | 'ReadyToBill' | 'Upcoming' | 'Invoiced' | 'Paid' | 'NotApproved';

/** One billing milestone across customers (Sales âº Billing milestones). T&M amounts are estimates. */
export interface BillingMilestoneItem {
  readonly bookingId: string;
  readonly reference: string;
  readonly bookingStatus: BookingStatus;
  readonly model: EngagementModel;
  readonly customerName: string;
  readonly clientId: string | null;
  readonly projectTitle: string;
  readonly projectId: string | null;
  readonly milestoneId: string | null;
  readonly name: string;
  readonly sharePercent: number | null;
  readonly dueRule: MilestoneDueRule;
  readonly dueDate: string;
  readonly currency: string;
  readonly amount: number;
  readonly estimated: boolean;
  readonly amountUsd: number | null;
  readonly amountInr: number | null;
  readonly billing: BillingState;
  /** The project milestone's delivery status: Planned, InProgress or Achieved. */
  readonly delivery: string | null;
  readonly achievedOn: string | null;
  readonly requiresAcceptance: boolean;
  readonly acceptedOn: string | null;
  readonly invoiceNumber: string | null;
  readonly invoiceDate: string | null;
  readonly paidOn: string | null;
}

export interface BillingMilestoneList {
  readonly items: readonly BillingMilestoneItem[];
  /** The organisation's today the states were worked out on. */
  readonly today: string;
}
