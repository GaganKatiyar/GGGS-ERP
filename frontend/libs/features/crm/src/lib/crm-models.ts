/** The CRM's API shapes (backend: Gggs.Modules.Crm.Application.CrmDtos). */

export type StageKind = 'Open' | 'Won' | 'Lost';
export type LifecycleStage = 'Raw' | 'Verified' | 'Targeted' | 'Lead' | 'Opportunity' | 'Customer' | 'Churned' | 'Disqualified';
export type LeadStatus = 'New' | 'AttemptedContact' | 'Contacted' | 'Interested' | 'Qualified' | 'Nurturing' | 'Converted' | 'Disqualified';
export type ActivityKind = 'Call' | 'Email' | 'Meeting' | 'Note' | 'Task' | 'Update';
export type ScoringRuleKind = 'TitleContains' | 'CompanySizeAtLeast' | 'SourceIs' | 'FreeEmailDomain' | 'InTerritory' | 'Signal';
export type TicketPriority = 'Low' | 'Normal' | 'High' | 'Urgent';
export type TicketStatus = 'New' | 'Open' | 'WaitingOnCustomer' | 'Resolved' | 'Closed';
export type PresalesStatus = 'New' | 'Assigned' | 'InAnalysis' | 'WaitingOnCustomer' | 'SolutionDesign' | 'Estimation' | 'DemoOrPoc' | 'Completed' | 'Cancelled';
export type EstimateStatus = 'Draft' | 'Submitted' | 'Approved' | 'Rejected' | 'Superseded';
export type ProposalStatus = 'Draft' | 'InReview' | 'Approved' | 'Sent' | 'Accepted' | 'Declined' | 'Expired';
export type HandoverStatus = 'Draft' | 'InProgress' | 'Accepted';
export type CampaignType = 'Email' | 'ColdCall' | 'Event' | 'Webinar' | 'Advertising' | 'Content' | 'Partner' | 'Other';
export type CampaignStatus = 'Planned' | 'Active' | 'Paused' | 'Completed';
export type SequenceStepKind = 'Email' | 'Call' | 'LinkedIn' | 'Task';
export type EnrollmentStatus = 'Active' | 'Replied' | 'Finished' | 'Stopped';

export interface NamedItem { readonly id: string; readonly name: string }
export interface CountOf<T> { readonly key: T; readonly count: number }
export interface ScoreLine { readonly label: string; readonly points: number }
export interface SignalOption { readonly code: string; readonly label: string }

export interface CrmSettings { readonly hotThreshold: number; readonly discountLimitPercent: number; readonly currency: string; readonly fiscalYearStartMonth: number }
export interface StageItem { readonly id: string; readonly name: string; readonly probability: number; readonly colour: string; readonly sortOrder: number; readonly kind: StageKind; readonly dealCount: number }
export interface StageInput { readonly id: string | null; readonly name: string; readonly probability: number; readonly colour: string; readonly kind: StageKind }
export interface TerritoryItem { readonly id: string; readonly name: string; readonly covers: string; readonly ownerEmployeeId: string | null; readonly ownerName: string | null; readonly companyCount: number }
export interface TerritoryInput { readonly name: string; readonly covers: string | null; readonly ownerEmployeeId: string | null }
export interface ScoringRule { readonly id: string | null; readonly kind: ScoringRuleKind; readonly label: string; readonly value: string | null; readonly points: number; readonly enabled: boolean }
export interface ScoringView { readonly hotThreshold: number; readonly rules: readonly ScoringRule[] }
export interface SlaItem { readonly priority: TicketPriority; readonly firstResponseMinutes: number; readonly resolutionMinutes: number; readonly businessHoursOnly: boolean }

export interface CrmOptions {
  readonly settings: CrmSettings;
  readonly stages: readonly StageItem[];
  readonly competitors: readonly NamedItem[];
  readonly campaigns: readonly NamedItem[];
  readonly sequences: readonly NamedItem[];
  readonly territories: readonly TerritoryItem[];
  readonly signals: readonly SignalOption[];
  readonly industries: readonly string[];
  readonly sources: readonly string[];
  readonly lostReasons: readonly string[];
}

export interface CompanyRow {
  readonly id: string;
  readonly name: string;
  readonly domain: string | null;
  readonly industry: string | null;
  readonly city: string | null;
  readonly lifecycle: LifecycleStage;
  readonly ownerEmployeeId: string | null;
  readonly ownerName: string | null;
  readonly territoryId: string | null;
  readonly territoryName: string | null;
  readonly contacts: number;
  readonly openDeals: number;
  readonly openAmount: number;
  readonly clientId: string | null;
}
export interface CompanyList { readonly items: readonly CompanyRow[]; readonly counts: readonly CountOf<LifecycleStage>[]; readonly total: number; readonly currency: string }
export interface ContactItem { readonly id: string; readonly companyId: string; readonly name: string; readonly title: string | null; readonly email: string | null; readonly phone: string | null; readonly linkedIn: string | null }
export interface ContactInput { readonly name: string; readonly title: string | null; readonly email: string | null; readonly phone: string | null; readonly linkedIn: string | null }
export interface HealthItem {
  readonly companyId: string;
  readonly name: string;
  readonly score: number;
  readonly arr: number;
  readonly currency: string;
  readonly renewalOn: string | null;
  readonly openTickets: number;
  readonly breaches: number;
  readonly lastActivityOn: string | null;
  readonly signals: readonly string[];
  readonly ownerEmployeeId: string | null;
  readonly ownerName: string | null;
}
export interface CompanyDetail {
  readonly row: CompanyRow;
  readonly country: string | null;
  readonly employeeCount: number | null;
  readonly phone: string | null;
  readonly linkedIn: string | null;
  readonly source: string | null;
  readonly notes: string | null;
  readonly renewalOn: string | null;
  readonly contacts: readonly ContactItem[];
  readonly deals: readonly DealRow[];
  readonly leads: readonly LeadRow[];
  readonly tickets: readonly TicketRow[];
  readonly activities: readonly ActivityItem[];
  readonly health: HealthItem | null;
}
export interface CompanyInput {
  readonly name: string;
  readonly website: string | null;
  readonly industry: string | null;
  readonly city: string | null;
  readonly country: string | null;
  readonly employeeCount: number | null;
  readonly phone: string | null;
  readonly linkedIn: string | null;
  readonly source: string | null;
  readonly notes: string | null;
  readonly renewalOn: string | null;
  readonly lifecycle: LifecycleStage;
  readonly ownerEmployeeId: string | null;
  readonly territoryId: string | null;
}
export interface DuplicatePair { readonly reason: string; readonly first: CompanyRow; readonly second: CompanyRow }
export interface ImportColumn { readonly header: string; readonly field: string | null; readonly sample: string | null }
export interface NamedField { readonly key: string; readonly label: string }
export interface ImportPreview { readonly rows: number; readonly columns: readonly ImportColumn[]; readonly fields: readonly NamedField[] }
export interface ImportRowReport { readonly line: number; readonly outcome: string; readonly detail: string }
export interface ImportResult {
  readonly applied: boolean;
  readonly rows: number;
  readonly created: number;
  readonly matched: number;
  readonly repeated: number;
  readonly errors: number;
  readonly contactsAdded: number;
  readonly report: readonly ImportRowReport[];
}

export interface LeadRow {
  readonly id: string;
  readonly name: string;
  readonly title: string | null;
  readonly email: string | null;
  readonly companyId: string | null;
  readonly companyName: string | null;
  readonly status: LeadStatus;
  readonly score: number;
  readonly hot: boolean;
  readonly source: string | null;
  readonly campaignId: string | null;
  readonly campaignName: string | null;
  readonly ownerEmployeeId: string | null;
  readonly ownerName: string | null;
  readonly createdAt: string;
  readonly message: string | null;
  readonly dealId: string | null;
}
export interface LeadList { readonly items: readonly LeadRow[]; readonly counts: readonly CountOf<LeadStatus>[]; readonly inbound: number; readonly hotThreshold: number }
export interface EnrollmentItem { readonly id: string; readonly sequenceId: string; readonly sequenceName: string; readonly status: EnrollmentStatus; readonly nextStep: number; readonly steps: number; readonly startedOn: string }
export interface LeadDetail {
  readonly row: LeadRow;
  readonly phone: string | null;
  readonly signals: readonly string[];
  readonly scoreLines: readonly ScoreLine[];
  readonly activities: readonly ActivityItem[];
  readonly sequences: readonly EnrollmentItem[];
  readonly disqualifyReason: string | null;
  readonly dealName: string | null;
  readonly suppressed: boolean;
}
export interface LeadInput {
  readonly name: string;
  readonly title: string | null;
  readonly email: string | null;
  readonly phone: string | null;
  readonly companyId: string | null;
  readonly companyName: string | null;
  readonly source: string | null;
  readonly campaignId: string | null;
  readonly message: string | null;
  readonly ownerEmployeeId: string | null;
}

export interface DealRow {
  readonly id: string;
  readonly name: string;
  readonly companyId: string;
  readonly companyName: string;
  readonly stageId: string;
  readonly stageName: string;
  readonly stageKind: StageKind;
  readonly probability: number;
  readonly amount: number;
  readonly currency: string;
  readonly closeOn: string;
  readonly ownerEmployeeId: string;
  readonly ownerName: string | null;
  readonly daysInStage: number;
  readonly lostReason: string | null;
  readonly bookingId: string | null;
  readonly bookingReference: string | null;
}
export interface DealList { readonly items: readonly DealRow[]; readonly stages: readonly StageItem[]; readonly currency: string }
export interface CompetitorCard { readonly id: string; readonly name: string; readonly howToWin: string | null }
export interface DealDetail {
  readonly row: DealRow;
  readonly contactId: string | null;
  readonly nextStep: string | null;
  readonly source: string | null;
  readonly description: string | null;
  readonly campaignId: string | null;
  readonly campaignName: string | null;
  readonly leadId: string | null;
  readonly competitors: readonly CompetitorCard[];
  readonly lostToCompetitorId: string | null;
  readonly closedOn: string | null;
  readonly clientId: string | null;
  readonly projectId: string | null;
  readonly companyLifecycle: LifecycleStage;
  readonly territoryName: string | null;
  readonly contacts: readonly ContactItem[];
  readonly activities: readonly ActivityItem[];
  readonly presales: readonly PresalesRow[];
  readonly estimates: readonly EstimateRow[];
  readonly proposals: readonly ProposalRow[];
  readonly handover: HandoverRow | null;
}
export interface DealInput {
  readonly name: string;
  readonly companyId: string;
  readonly contactId: string | null;
  readonly amount: number;
  readonly currency: string | null;
  readonly closeOn: string;
  readonly nextStep: string | null;
  readonly source: string | null;
  readonly description: string | null;
  readonly campaignId: string | null;
  readonly competitorIds: readonly string[];
  readonly ownerEmployeeId: string | null;
  readonly stageId: string | null;
}

export interface ActivityItem {
  readonly id: string;
  readonly kind: ActivityKind;
  readonly text: string;
  readonly dealId: string | null;
  readonly dealName: string | null;
  readonly leadId: string | null;
  readonly leadName: string | null;
  readonly companyId: string | null;
  readonly companyName: string | null;
  readonly byEmployeeId: string | null;
  readonly byName: string | null;
  readonly at: string;
  readonly assigneeEmployeeId: string | null;
  readonly assigneeName: string | null;
  readonly dueOn: string | null;
  readonly done: boolean;
}
export interface ActivityInput {
  readonly kind: ActivityKind;
  readonly text: string;
  readonly dealId: string | null;
  readonly leadId: string | null;
  readonly companyId: string | null;
  readonly assigneeEmployeeId: string | null;
  readonly dueOn: string | null;
}

export interface StageTotal { readonly stageId: string; readonly name: string; readonly colour: string; readonly probability: number; readonly count: number; readonly amount: number }
export interface CrmHome {
  readonly currency: string;
  readonly quarterLabel: string;
  readonly openAmount: number;
  readonly openDeals: number;
  readonly weighted: number;
  readonly wonThisQuarter: number;
  readonly wonCountThisQuarter: number;
  readonly winRate: number;
  readonly leadsToWork: number;
  readonly inbound: number;
  readonly stages: readonly StageTotal[];
  readonly tasks: readonly ActivityItem[];
  readonly closing: readonly DealRow[];
  readonly recent: readonly ActivityItem[];
}
export interface ForecastRow { readonly ownerEmployeeId: string; readonly name: string; readonly target: number; readonly won: number; readonly commit: number; readonly bestCase: number; readonly pipeline: number }
export interface ForecastView { readonly year: number; readonly quarter: number; readonly label: string; readonly from: string; readonly to: string; readonly currency: string; readonly rows: readonly ForecastRow[] }
export interface ScoreboardRow { readonly ownerEmployeeId: string; readonly name: string; readonly won: number; readonly wonAmount: number; readonly lost: number; readonly winRate: number; readonly openAmount: number; readonly activities: number }
export interface Scoreboard { readonly label: string; readonly currency: string; readonly rows: readonly ScoreboardRow[] }

export interface PresalesRow {
  readonly id: string;
  readonly dealId: string;
  readonly dealName: string;
  readonly companyName: string;
  readonly title: string;
  readonly status: PresalesStatus;
  readonly priority: TicketPriority;
  readonly ownerEmployeeId: string | null;
  readonly ownerName: string | null;
  readonly dueOn: string | null;
  readonly estimateId: string | null;
}
export interface PresalesDetail { readonly row: PresalesRow; readonly requirements: string | null; readonly requestedByEmployeeId: string | null; readonly requestedByName: string | null; readonly estimates: readonly EstimateRow[] }
export interface PresalesInput { readonly dealId: string; readonly title: string; readonly requirements: string | null; readonly priority: TicketPriority; readonly ownerEmployeeId: string | null; readonly dueOn: string | null }

export interface EstimateLine { readonly role: string; readonly hours: number; readonly rate: number }
export interface EstimateRow {
  readonly id: string;
  readonly dealId: string;
  readonly dealName: string;
  readonly companyName: string;
  readonly version: number;
  readonly status: EstimateStatus;
  readonly hours: number;
  readonly price: number;
  readonly currency: string;
  readonly workflowInstanceId: string | null;
  readonly updatedAt: string;
}
export interface EstimateDetail { readonly row: EstimateRow; readonly lines: readonly EstimateLine[]; readonly cost: number; readonly contingencyPercent: number; readonly marginPercent: number; readonly assumptions: string | null }
export interface EstimateInput { readonly dealId: string; readonly lines: readonly EstimateLine[]; readonly contingencyPercent: number; readonly marginPercent: number; readonly assumptions: string | null }

export interface ProposalRow {
  readonly id: string;
  readonly dealId: string;
  readonly dealName: string;
  readonly companyName: string;
  readonly version: number;
  readonly title: string;
  readonly status: ProposalStatus;
  readonly gross: number;
  readonly discountPercent: number;
  readonly net: number;
  readonly currency: string;
  readonly validUntil: string;
  readonly workflowInstanceId: string | null;
  readonly needsApproval: boolean;
}
export interface ProposalDetail {
  readonly row: ProposalRow;
  readonly estimateId: string | null;
  readonly scope: string | null;
  readonly terms: string | null;
  readonly lines: readonly EstimateLine[];
  readonly discountLimitPercent: number;
  readonly sentOn: string | null;
  readonly companyCity: string | null;
  readonly contacts: readonly ContactItem[];
  readonly estimates: readonly EstimateRow[];
}
export interface ProposalInput {
  readonly dealId: string;
  readonly title: string;
  readonly estimateId: string | null;
  readonly grossAmount: number;
  readonly currency: string | null;
  readonly discountPercent: number;
  readonly validUntil: string;
  readonly scope: string | null;
  readonly terms: string | null;
}

export interface HandoverItem { readonly text: string; readonly done: boolean; readonly note: string | null }
export interface HandoverRow {
  readonly id: string;
  readonly dealId: string;
  readonly dealName: string;
  readonly companyName: string;
  readonly status: HandoverStatus;
  readonly done: number;
  readonly total: number;
  readonly kickoffOn: string | null;
  readonly bookingId: string | null;
  readonly bookingReference: string | null;
  readonly projectId: string | null;
  readonly amount: number;
  readonly currency: string;
}
export interface HandoverDetail { readonly row: HandoverRow; readonly items: readonly HandoverItem[]; readonly notesToDelivery: string | null; readonly acceptedByName: string | null; readonly acceptedAt: string | null; readonly ownerEmployeeId: string }
export interface HandoverInput { readonly items: readonly HandoverItem[]; readonly kickoffOn: string | null; readonly notesToDelivery: string | null }

export interface CampaignRow {
  readonly id: string;
  readonly name: string;
  readonly type: CampaignType;
  readonly status: CampaignStatus;
  readonly ownerEmployeeId: string | null;
  readonly ownerName: string | null;
  readonly startOn: string | null;
  readonly endOn: string | null;
  readonly budget: number;
  readonly reached: number;
  readonly opened: number;
  readonly clicked: number;
  readonly leads: number;
  readonly deals: number;
  readonly wonDeals: number;
  readonly pipeline: number;
  readonly wonAmount: number;
  readonly description: string | null;
}
export interface CampaignList { readonly items: readonly CampaignRow[]; readonly currency: string }
export interface CampaignDetail { readonly row: CampaignRow; readonly leads: readonly LeadRow[]; readonly deals: readonly DealRow[]; readonly currency: string }
export interface CampaignInput {
  readonly name: string;
  readonly type: CampaignType;
  readonly status: CampaignStatus;
  readonly ownerEmployeeId: string | null;
  readonly startOn: string | null;
  readonly endOn: string | null;
  readonly budget: number;
  readonly reached: number;
  readonly opened: number;
  readonly clicked: number;
  readonly description: string | null;
}
export interface AudienceFilter {
  readonly industries: readonly string[];
  readonly lifecycles: readonly LifecycleStage[];
  readonly territoryIds: readonly string[];
  readonly titleContains: string | null;
  readonly city: string | null;
}
export interface AudienceItem { readonly id: string; readonly name: string; readonly description: string | null; readonly filter: AudienceFilter; readonly count: number }
export interface AudienceInput { readonly name: string; readonly description: string | null; readonly filter: AudienceFilter }
export interface AudienceMember { readonly contactId: string; readonly name: string; readonly title: string | null; readonly email: string | null; readonly companyId: string; readonly companyName: string }
export interface SequenceStep { readonly day: number; readonly kind: SequenceStepKind; readonly text: string }
export interface SequenceItem {
  readonly id: string;
  readonly name: string;
  readonly description: string | null;
  readonly steps: readonly SequenceStep[];
  readonly active: boolean;
  readonly enrolled: number;
  readonly replied: number;
  readonly finished: number;
  readonly replyRate: number;
}
export interface SequenceInput { readonly name: string; readonly description: string | null; readonly steps: readonly SequenceStep[]; readonly active: boolean }
export interface SuppressionItem { readonly id: string; readonly value: string; readonly reason: string; readonly addedAt: string }

export interface TicketRow {
  readonly id: string;
  readonly number: number;
  readonly code: string;
  readonly companyId: string;
  readonly companyName: string;
  readonly contactName: string | null;
  readonly subject: string;
  readonly description: string | null;
  readonly priority: TicketPriority;
  readonly status: TicketStatus;
  readonly assigneeEmployeeId: string | null;
  readonly assigneeName: string | null;
  readonly openedAt: string;
  readonly responseDueAt: string;
  readonly resolveDueAt: string;
  readonly firstResponseAt: string | null;
  readonly resolvedAt: string | null;
  readonly breached: boolean;
}
export interface TicketInput { readonly companyId: string; readonly subject: string; readonly description: string | null; readonly contactName: string | null; readonly priority: TicketPriority; readonly assigneeEmployeeId: string | null }
export interface CompetitorItem {
  readonly id: string;
  readonly name: string;
  readonly website: string | null;
  readonly strengths: string | null;
  readonly weaknesses: string | null;
  readonly howToWin: string | null;
  readonly won: number;
  readonly lost: number;
  readonly openDeals: readonly NamedItem[];
}
export interface CompetitorInput { readonly name: string; readonly website: string | null; readonly strengths: string | null; readonly weaknesses: string | null; readonly howToWin: string | null }

/** What Add booking fills in from a won deal. */
export interface BookingPrefill {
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
