import type { FinanceInvoice, InvoiceLineKind, InvoiceStatus } from './money.models';

// ----- Billing from the plan: raise (project manager), approve (billing approver), invoice and send (accounts) -----

export type BillingTriggerState = 'NotDue' | 'Ready' | 'PendingApproval' | 'Returned' | 'Approved' | 'Invoiced' | 'Sent' | 'Paid';
export type BillingRequestStatus = 'PendingApproval' | 'Approved' | 'Returned' | 'Rejected' | 'Invoiced';

/** A billing milestone (fixed price) or billing period (time and material), and how far its billing has gone. */
export interface BillingTrigger {
  readonly projectId: string;
  readonly projectCode: string;
  readonly projectName: string;
  readonly customerName?: string;
  readonly billingType: string;
  readonly currency: string;
  readonly milestoneId: string;
  readonly milestoneName: string;
  readonly periodFrom: string;
  readonly periodTo: string;
  readonly dueDate: string;
  readonly deliveryStatus: string;
  readonly requiresAcceptance: boolean;
  readonly acceptedOn?: string;
  readonly amount?: number;
  readonly amountEstimated: boolean;
  readonly state: BillingTriggerState;
  readonly daysLate: number;
  readonly requestId?: string;
  readonly invoiceId?: string;
  readonly invoiceNumber?: string;
  readonly canRaise: boolean;
}

export interface BillingTriggerList {
  readonly items: readonly BillingTrigger[];
  readonly today: string;
}

export interface DraftPerson {
  readonly employeeId: string;
  readonly name: string;
  readonly allocationPercent?: number;
  readonly onFrom?: string;
  readonly onTo?: string;
  readonly rate?: number;
  readonly hours: number;
  readonly amount: number;
  readonly leftOut: boolean;
  /** Set when the person is billed per unit (server, environment) rather than per hour. */
  readonly unit?: string;
  readonly banked: number;
  readonly customerHours?: number;
  readonly billHours?: number;
  readonly addHours?: number;
  readonly units?: number;
}

export interface DraftRole {
  readonly role: string;
  readonly rate?: number;
  readonly hours: number;
  readonly amount: number;
  readonly people: readonly DraftPerson[];
}

export interface DraftReference {
  readonly kind: string;
  readonly label: string;
  readonly link?: string;
}

export interface BillingLine {
  readonly kind: InvoiceLineKind;
  readonly description: string;
  readonly role?: string;
  readonly employeeId?: string;
  readonly quantity: number;
  readonly rate: number;
  readonly amount: number;
  readonly customerHours?: number;
  readonly billedHours?: number;
  readonly addedHours?: number;
  readonly unit?: string;
}

export interface BillingCheck {
  readonly ok: boolean;
  readonly text: string;
}

export interface BillingRequest {
  readonly id: string;
  readonly projectId: string;
  readonly projectCode: string;
  readonly projectName: string;
  readonly customerName?: string;
  readonly billingType: string;
  readonly currency: string;
  readonly milestoneId: string;
  readonly title: string;
  readonly periodFrom?: string;
  readonly periodTo?: string;
  readonly amount: number;
  readonly hours?: number;
  readonly status: BillingRequestStatus;
  readonly raisedByEmployeeId?: string;
  readonly raisedByName?: string;
  readonly raisedOn: string;
  readonly note?: string;
  readonly decidedByEmployeeId?: string;
  readonly decidedByName?: string;
  readonly decidedOn?: string;
  readonly decisionComment?: string;
  readonly invoiceId?: string;
  readonly invoiceNumber?: string;
  readonly invoiceStatus?: InvoiceStatus;
  readonly invoiceDueDate?: string;
  readonly invoiceOverdue: boolean;
  readonly lines: readonly BillingLine[];
  readonly checks: readonly BillingCheck[];
  readonly noDocumentReason?: string;
  readonly files?: readonly BillingFile[];
}

/** Everything the raise-for-billing screen shows for one billing milestone or period. */
export interface BillingDraft {
  readonly projectId: string;
  readonly projectCode: string;
  readonly projectName: string;
  readonly customerName?: string;
  readonly billingType: string;
  readonly currency: string;
  readonly milestoneId: string;
  readonly milestoneName: string;
  readonly periodFrom: string;
  readonly periodTo: string;
  readonly dueDate: string;
  readonly deliveryStatus: string;
  readonly deliveredOn?: string;
  readonly requiresAcceptance: boolean;
  readonly acceptedOn?: string;
  readonly acceptedBy?: string;
  readonly acceptanceEvidence?: string;
  readonly contractValue?: number;
  readonly milestoneAmount?: number;
  readonly sharePercent?: number;
  readonly poNumber?: string;
  readonly poValue?: number;
  readonly notToExceed?: number;
  readonly invoicedSoFar: number;
  readonly roles: readonly DraftRole[];
  readonly amount: number;
  readonly hours: number;
  readonly warnings: readonly string[];
  readonly ready: boolean;
  readonly daysLate: number;
  readonly state: BillingTriggerState;
  readonly request?: BillingRequest;
  readonly references: readonly DraftReference[];
  readonly canRaise: boolean;
  readonly files?: readonly BillingFile[];
  readonly noDocumentReason?: string;
  readonly needsSupport: boolean;
}

export interface BillingFile {
  readonly id: string;
  readonly fileName: string;
  readonly contentType: string;
  readonly sizeBytes: number;
  readonly uploadedByName?: string;
  readonly uploadedOn: string;
}

/** What the project manager sets for one person on the trigger. */
export interface PersonAdjustment {
  readonly employeeId: string;
  readonly customerHours?: number | null;
  readonly billHours?: number | null;
  readonly addHours?: number | null;
  readonly units?: number | null;
}

export interface DeliveryProjectRow {
  readonly projectId: string;
  readonly code: string;
  readonly name: string;
  readonly customerId?: string;
  readonly customerName?: string;
  readonly billingType: string;
  readonly status: string;
  readonly currency: string;
  readonly startDate: string;
  readonly endDate: string;
  readonly projectManagerEmployeeId?: string;
  readonly projectManagerName?: string;
  readonly people: number;
  readonly allocatedFte: number;
  readonly billedFte: number;
  readonly contractValue: number;
  readonly billed: number;
  readonly unbilled: number;
  readonly marginPercent?: number;
  readonly health?: string;
}

export interface DeliveryDashboard {
  readonly projects: readonly DeliveryProjectRow[];
  readonly customers: number;
  readonly bodyCount: number;
  readonly allocatedFte: number;
  readonly billedFte: number;
}

export interface InvoiceListItem {
  readonly id: string;
  readonly number: string;
  readonly projectId: string;
  readonly projectCode: string;
  readonly projectName: string;
  readonly customerName?: string;
  readonly currency: string;
  readonly invoiceDate: string;
  readonly dueDate?: string;
  readonly amount: number;
  readonly taxAmount: number;
  readonly status: InvoiceStatus;
  readonly paidOn?: string;
  readonly isOverdue: boolean;
  readonly sentTo?: string;
  readonly sentOn?: string;
  readonly requestId?: string;
  readonly title?: string;
  readonly customerCode?: string;
  readonly companyName?: string;
  readonly departmentName?: string;
  readonly throughPartner?: boolean;
  readonly creditedAmount?: number;
  readonly issuedOn?: string;
  /** Settled by payments (received, TDS and bank charges). */
  readonly receivedAmount?: number;
  readonly writtenOffAmount?: number;
  /** Still to collect; below zero when more came in than was due. */
  readonly outstanding?: number;
  readonly isDisputed?: boolean;
}

export type DisputeOutcome = 'Accepted' | 'CreditNote' | 'WriteOff' | 'Reissue';

export interface InvoicePaymentItem {
  readonly id: string;
  readonly receivedOn: string;
  readonly mode: string;
  readonly amount: number;
  readonly tds: number;
  readonly bankCharges: number;
  readonly applied: number;
  readonly inrCredited?: number;
  readonly reference?: string;
  readonly note?: string;
  readonly recordedBy?: string;
}

export interface InvoiceWriteOffItem {
  readonly id: string;
  readonly on: string;
  readonly amount: number;
  readonly reason: string;
  readonly note?: string;
  readonly by?: string;
}

export interface InvoiceDisputeItem {
  readonly id: string;
  readonly raisedOn: string;
  readonly reason: string;
  readonly amount: number;
  readonly ownerEmployeeId?: string;
  readonly ownerName?: string;
  readonly note?: string;
  readonly resolvedOn?: string;
  readonly outcome?: DisputeOutcome;
  readonly resolvedAmount?: number;
  readonly resolutionNote?: string;
}

/** Collecting an invoice: payments, write-offs, disputes and what is outstanding. */
export interface InvoiceCollectionView {
  readonly invoiceId: string;
  readonly number: string;
  readonly currency: string;
  readonly status: InvoiceStatus;
  readonly invoiceDate: string;
  readonly dueDate?: string;
  readonly total: number;
  readonly credited: number;
  readonly received: number;
  readonly writtenOff: number;
  readonly outstanding: number;
  readonly disputed: boolean;
  readonly defaultOwnerEmployeeId?: string;
  readonly payments: readonly InvoicePaymentItem[];
  readonly writeOffs: readonly InvoiceWriteOffItem[];
  readonly disputes: readonly InvoiceDisputeItem[];
  readonly canManage: boolean;
}

export type InvoiceTaxMode = 'None' | 'Igst' | 'CgstSgst';

export interface InvoiceDraftLine {
  readonly id?: string | null;
  readonly description: string;
  readonly quantity: number;
  readonly unit?: string | null;
  readonly rate: number;
}

/** A draft invoice as accounts edit it before generating. */
export interface InvoiceDraftBody {
  readonly number: string;
  readonly invoiceDate: string;
  readonly payTermDays?: number | null;
  readonly dueDate?: string | null;
  readonly title?: string | null;
  readonly poNumber?: string | null;
  readonly poDate?: string | null;
  readonly taxMode: InvoiceTaxMode;
  readonly paymentInstructions?: string | null;
  readonly notes?: string | null;
  readonly lines: readonly InvoiceDraftLine[];
}

export interface InvoiceParty {
  readonly name: string;
  readonly legalName?: string;
  readonly addressLines: readonly string[];
  readonly taxId?: string;
  readonly pan?: string;
  readonly email?: string;
}

export interface InvoiceContact {
  readonly name: string;
  readonly email: string;
  readonly designation?: string;
  readonly isPrimary: boolean;
}

/** The invoice as it prints and goes to the customer. */
export interface InvoiceDocument {
  readonly invoice: FinanceInvoice;
  readonly projectId: string;
  readonly projectCode: string;
  readonly projectName: string;
  readonly billingType: string;
  readonly currency: string;
  readonly title?: string;
  readonly poNumber?: string;
  readonly from?: InvoiceParty;
  readonly to: InvoiceParty;
  readonly customerName?: string;
  readonly billedThroughPartner: boolean;
  readonly contacts: readonly InvoiceContact[];
  readonly sentTo?: string;
  readonly sentOn?: string;
  readonly requestId?: string;
  readonly defaultSubject: string;
  readonly defaultMessage: string;
  readonly canManage: boolean;
  readonly poDate?: string;
  readonly taxMode?: InvoiceTaxMode;
  readonly paymentInstructions?: string;
  /** What billing approved, to compare the edited lines with. */
  readonly approvedAmount?: number;
  /** The tax that fits where the customer is, to compare the chosen one with. */
  readonly taxAdvice?: InvoiceTaxAdvice;
}

/** The tax an invoice should carry and why; `needsCheck` when the customer's or our own details are missing. */
export interface InvoiceTaxAdvice {
  readonly mode: InvoiceTaxMode;
  readonly reason: string;
  readonly needsCheck: boolean;
}
