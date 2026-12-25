/** Delivery contracts (M5): clients, contracts and projects, as the API returns them. */

// ----- Clients -------------------------------------------------------------------------------

export type ClientStatus = 'Prospect' | 'Active' | 'Inactive';

/** Direct: we invoice the customer. Partner (B2B): we invoice the partner instead. */
export type CustomerBilling = 'Direct' | 'Partner';

export interface ClientItem {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly legalName?: string;
  readonly industryCode?: string;
  readonly industryName?: string;
  readonly countryCode?: string;
  readonly stateCode?: string;
  readonly city?: string;
  readonly address?: string;
  readonly postalCode?: string;
  readonly website?: string;
  readonly email?: string;
  readonly phone?: string;
  readonly taxId?: string;
  readonly accountManagerEmployeeId?: string;
  readonly accountManagerName?: string;
  readonly status: ClientStatus;
  readonly notes?: string;
  readonly primaryContactName?: string;
  readonly primaryContactEmail?: string;
  readonly contactCount: number;
  readonly createdDate: string;
  readonly geographyCode?: string;
  readonly geographyName?: string;
  readonly subDomainCode?: string;
  readonly subDomainName?: string;
  readonly leadSourceCode?: string;
  readonly leadProcessingCode?: string;
  readonly customerSince?: string;
  readonly newsletterOptOut?: boolean;
  readonly billing?: CustomerBilling;
  readonly partnerId?: string;
  readonly partnerName?: string;
  readonly billingCompanyId?: string;
  readonly billingCompanyName?: string;
  readonly currency?: string;
  readonly paymentTermDays?: number;
  readonly hasDeliveryContact?: boolean;
}

export interface ContactItem {
  readonly id: string;
  readonly clientId: string;
  readonly clientName?: string;
  readonly name: string;
  readonly designation?: string;
  readonly email?: string;
  readonly phone?: string;
  readonly department?: string;
  readonly isPrimary: boolean;
  readonly notes?: string;
  readonly salutation?: string;
  readonly relationshipCode?: string;
  readonly stakeholderRoleCode?: string;
  readonly linkedIn?: string;
  readonly isActive?: boolean;
}

export interface ClientDetail {
  readonly client: ClientItem;
  readonly contacts: readonly ContactItem[];
}

export interface ClientInput {
  readonly code: string;
  readonly name: string;
  readonly legalName?: string | null;
  readonly industryCode?: string | null;
  readonly countryCode?: string | null;
  readonly stateCode?: string | null;
  readonly city?: string | null;
  readonly address?: string | null;
  readonly postalCode?: string | null;
  readonly website?: string | null;
  readonly email?: string | null;
  readonly phone?: string | null;
  readonly taxId?: string | null;
  readonly accountManagerEmployeeId?: string | null;
  readonly notes?: string | null;
  readonly status?: ClientStatus | null;
  readonly primaryContact?: ContactInput | null;
  /** Sent by the customer form; left out by screens that only edit the profile. */
  readonly commercial?: CommercialInput | null;
  /** The full list of contacts: rows with an id are updated, new rows added, missing ones removed. */
  readonly contacts?: readonly ContactInput[] | null;
}

export interface CommercialInput {
  readonly geographyCode: string | null;
  readonly subDomainCode: string | null;
  readonly leadSourceCode: string | null;
  readonly leadProcessingCode: string | null;
  readonly customerSince: string | null;
  readonly newsletterOptOut: boolean;
  readonly billing: CustomerBilling;
  readonly partnerId: string | null;
  readonly billingCompanyId: string | null;
  readonly currency: string | null;
  readonly paymentTermDays: number | null;
}

export interface PartnerItem {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly billingCompanyId?: string;
  readonly billingCompanyName?: string;
  readonly currency: string;
  readonly paymentTermDays: number;
  readonly address?: string;
  readonly city?: string;
  readonly state?: string;
  readonly country?: string;
  readonly contactName?: string;
  readonly contactEmail?: string;
  readonly contactPhone?: string;
  readonly isActive: boolean;
  readonly activeCustomers: number;
  readonly inactiveCustomers: number;
}

export interface PartnerInput {
  readonly code: string;
  readonly name: string;
  readonly billingCompanyId: string | null;
  readonly currency: string;
  readonly paymentTermDays: number;
  readonly address: string | null;
  readonly city: string | null;
  readonly state: string | null;
  readonly country: string | null;
  readonly contactName: string | null;
  readonly contactEmail: string | null;
  readonly contactPhone: string | null;
  readonly isActive: boolean;
}

/** One of our own companies that raises invoices. */
export interface BillingCompanyItem {
  readonly id: string;
  readonly name: string;
}

export interface ContactInput {
  readonly name: string;
  readonly designation?: string | null;
  readonly email?: string | null;
  readonly phone?: string | null;
  readonly department?: string | null;
  readonly notes?: string | null;
  readonly isPrimary?: boolean | null;
  readonly id?: string | null;
  readonly salutation?: string | null;
  readonly relationshipCode?: string | null;
  readonly stakeholderRoleCode?: string | null;
  readonly linkedIn?: string | null;
  readonly isActive?: boolean | null;
}

// ----- Contracts -----------------------------------------------------------------------------

export type ContractType = 'Msa' | 'Sow' | 'PurchaseOrder' | 'Sla' | 'Retainer' | 'TimeAndMaterial';
export type BillingModel = 'FixedPrice' | 'TimeAndMaterial' | 'Retainer' | 'NonBillable' | 'ManagedService';
export type ContractStatus = 'Draft' | 'PendingApproval' | 'Active' | 'Expired' | 'Terminated';

export const CONTRACT_TYPE_LABELS: Readonly<Record<ContractType, string>> = {
  Msa: 'MSA',
  Sow: 'SOW',
  PurchaseOrder: 'Purchase order',
  Sla: 'SLA',
  Retainer: 'Retainer',
  TimeAndMaterial: 'Time & material',
};

export const BILLING_MODEL_LABELS: Readonly<Record<BillingModel, string>> = {
  FixedPrice: 'Fixed price',
  TimeAndMaterial: 'Time & material',
  Retainer: 'Retainer',
  NonBillable: 'Non-billable',
  ManagedService: 'Managed service',
};

export interface ContractItem {
  readonly id: string;
  readonly number: string;
  readonly clientId: string;
  readonly clientName?: string;
  readonly title: string;
  readonly type: ContractType;
  readonly parentContractId?: string;
  readonly parentNumber?: string;
  readonly startDate: string;
  readonly endDate?: string;
  readonly currency: string;
  readonly value?: number;
  readonly billingModel: BillingModel;
  readonly paymentTermsDays?: number;
  readonly paymentTerms?: string;
  readonly taxTerms?: string;
  readonly renewalDate?: string;
  readonly autoRenew: boolean;
  readonly ownerEmployeeId?: string;
  readonly ownerName?: string;
  readonly clientContactId?: string;
  readonly notes?: string;
  readonly status: ContractStatus;
  readonly workflowInstanceId?: string;
  readonly terminatedOn?: string;
  readonly terminationReason?: string;
  readonly daysToRenewal?: number;
}

export interface ContractDetail {
  readonly contract: ContractItem;
  readonly children: readonly ContractItem[];
}

export interface ContractInput {
  readonly number?: string | null;
  readonly clientId: string;
  readonly title: string;
  readonly type: ContractType;
  readonly parentContractId?: string | null;
  readonly startDate: string;
  readonly endDate?: string | null;
  readonly currency: string;
  readonly value?: number | null;
  readonly billingModel: BillingModel;
  readonly paymentTermsDays?: number | null;
  readonly paymentTerms?: string | null;
  readonly taxTerms?: string | null;
  readonly renewalDate?: string | null;
  readonly autoRenew: boolean;
  readonly ownerEmployeeId?: string | null;
  readonly clientContactId?: string | null;
  readonly notes?: string | null;
}

// ----- Projects ------------------------------------------------------------------------------

export type ProjectType = 'FixedPrice' | 'TimeAndMaterial' | 'Retainer' | 'Internal' | 'RnD' | 'Support' | 'ManagedService' | 'Implementation' | 'Consulting' | 'DepartmentDefault';
export type ProjectStage = 'Opportunity' | 'Proposal' | 'Won' | 'Planning' | 'Kickoff' | 'Execution' | 'Testing' | 'Uat' | 'Deployment' | 'Support' | 'Closure';
export type ProjectStatus = 'Active' | 'OnHold' | 'Completed' | 'Cancelled';
export type WorkPriority = 'Low' | 'Medium' | 'High' | 'Critical';
export type ProjectBillingType = BillingModel;

export type BoardColumnCategory = 'Backlog' | 'Todo' | 'InProgress' | 'Done';

export interface ProjectTemplateColumn {
  readonly name: string;
  readonly category: BoardColumnCategory;
}

export interface ProjectTemplateActivity {
  readonly name: string;
  readonly tasks: readonly string[];
}

/** A starting point for projects under one engagement model. */
export interface ProjectTemplate {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly billingType: ProjectBillingType;
  readonly definition: {
    readonly phases: readonly string[];
    readonly columns: readonly ProjectTemplateColumn[];
    readonly activities: readonly ProjectTemplateActivity[];
  };
}

export interface ProjectTemplateInput {
  readonly name: string;
  readonly phases: readonly string[];
  readonly columns: readonly ProjectTemplateColumn[];
  readonly activities: readonly ProjectTemplateActivity[];
}

/** The scope baseline, moved by approved change requests, against where the project stands now. */
export interface ProjectBaseline {
  readonly baselinedOn: string;
  readonly baselineEndDate: string;
  readonly agreedEndDate: string;
  readonly currentEndDate: string;
  readonly scheduleVarianceDays: number;
  readonly baselineHours: number;
  readonly agreedHours: number;
  readonly estimatedHours: number;
  readonly actualHours: number;
  readonly effortVarianceHours: number;
  readonly approvedChanges: number;
  readonly approvedChangeCost: number;
}
export type Confidentiality = 'Public' | 'Internal' | 'Confidential' | 'Restricted';
export type DeliveryMethodology = 'Waterfall' | 'Agile' | 'Hybrid';
export type HealthRating = 'NotAssessed' | 'Green' | 'Amber' | 'Red';

export const PROJECT_STAGES: readonly ProjectStage[] = ['Opportunity', 'Proposal', 'Won', 'Planning', 'Kickoff', 'Execution', 'Testing', 'Uat', 'Deployment', 'Support', 'Closure'];

export const PROJECT_TYPE_LABELS: Readonly<Record<ProjectType, string>> = {
  FixedPrice: 'Fixed price',
  TimeAndMaterial: 'Time & material',
  Retainer: 'Retainer',
  Internal: 'Internal',
  RnD: 'R&D',
  Support: 'Support',
  ManagedService: 'Managed service',
  Implementation: 'Implementation',
  Consulting: 'Consulting',
  DepartmentDefault: 'Department default',
};

export const STAGE_LABELS: Readonly<Record<ProjectStage, string>> = {
  Opportunity: 'Opportunity',
  Proposal: 'Proposal',
  Won: 'Won',
  Planning: 'Planning',
  Kickoff: 'Kick-off',
  Execution: 'Execution',
  Testing: 'Testing',
  Uat: 'UAT',
  Deployment: 'Deployment',
  Support: 'Support',
  Closure: 'Closure',
};

export interface ProjectItem {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly type: ProjectType;
  readonly category?: string;
  readonly clientId?: string;
  readonly clientName?: string;
  readonly contractId?: string;
  readonly contractNumber?: string;
  readonly businessUnitId?: string;
  readonly businessUnitName?: string;
  readonly departmentId?: string;
  readonly departmentName?: string;
  readonly projectManagerEmployeeId?: string;
  readonly projectManagerName?: string;
  readonly deliveryManagerEmployeeId?: string;
  readonly deliveryManagerName?: string;
  readonly accountManagerEmployeeId?: string;
  readonly accountManagerName?: string;
  readonly startDate: string;
  readonly endDate: string;
  readonly plannedEndDate?: string;
  readonly actualEndDate?: string;
  readonly priority: WorkPriority;
  readonly status: ProjectStatus;
  readonly stage: ProjectStage;
  readonly healthStatus: HealthRating;
  readonly healthAssessedOn?: string;
  readonly billingType: ProjectBillingType;
  readonly currency: string;
  readonly budget?: number;
  readonly revenueTarget?: number;
  readonly costBudget?: number;
  readonly description?: string;
  readonly locationId?: string;
  readonly locationName?: string;
  readonly workModeCode?: string;
  readonly confidentiality: Confidentiality;
  readonly methodology: DeliveryMethodology;
  readonly clientSatisfaction?: number;
  readonly progressPercent: number;
  readonly teamSize: number;
  readonly openTasks: number;
  readonly techStackCodes?: readonly string[];
  readonly subTechStackCodes?: readonly string[];
  readonly offeringCodes?: readonly string[];
  readonly serviceTypeCode?: string;
  readonly programManagerEmployeeId?: string;
  readonly programManagerName?: string;
  readonly onsiteManagerEmployeeId?: string;
  readonly onsiteManagerName?: string;
  readonly projectLeadEmployeeId?: string;
  readonly projectLeadName?: string;
}

export interface ProjectAbilities {
  readonly manage: boolean;
  readonly manageTasks: boolean;
  readonly manageMilestones: boolean;
  readonly manageSprints: boolean;
  readonly manageChangeRequests: boolean;
  readonly manageRaid: boolean;
  readonly seeRates: boolean;
}

export interface ProjectDetail {
  readonly project: ProjectItem;
  readonly can: ProjectAbilities;
}

export interface ProjectInput {
  readonly templateId?: string | null;
  readonly code: string;
  readonly name: string;
  readonly type: ProjectType;
  readonly category?: string | null;
  readonly clientId?: string | null;
  readonly contractId?: string | null;
  readonly businessUnitId?: string | null;
  readonly departmentId?: string | null;
  readonly projectManagerEmployeeId?: string | null;
  readonly deliveryManagerEmployeeId?: string | null;
  readonly accountManagerEmployeeId?: string | null;
  readonly startDate: string;
  readonly endDate: string;
  readonly plannedEndDate?: string | null;
  readonly priority: WorkPriority;
  readonly billingType: ProjectBillingType;
  readonly currency: string;
  readonly budget?: number | null;
  readonly revenueTarget?: number | null;
  readonly costBudget?: number | null;
  readonly description?: string | null;
  readonly locationId?: string | null;
  readonly workModeCode?: string | null;
  readonly confidentiality: Confidentiality;
  readonly methodology: DeliveryMethodology;
  readonly stage?: ProjectStage | null;
  /** Sent by the customer-side project form; left out elsewhere so what is there is kept. */
  readonly classification?: ProjectClassification | null;
}

export interface ProjectClassification {
  readonly techStackCodes: readonly string[];
  readonly subTechStackCodes: readonly string[];
  readonly offeringCodes: readonly string[];
  readonly serviceTypeCode: string | null;
  readonly programManagerEmployeeId: string | null;
  readonly onsiteManagerEmployeeId: string | null;
  readonly projectLeadEmployeeId: string | null;
}

export interface HistoryItem {
  readonly id: string;
  readonly kind: string;
  readonly fromValue: string;
  readonly toValue: string;
  readonly comment?: string;
  readonly changedByEmployeeId?: string;
  readonly changedByName?: string;
  readonly changedDate: string;
}

export type TeamMemberStatus = 'Active' | 'Released';

export interface TeamMember {
  /** What the rate is per when not per hour: "Per server", "Per environment". */
  readonly billingUnit?: string;
  readonly id: string;
  readonly employeeId: string;
  readonly employeeName?: string;
  readonly employeeCode?: string;
  readonly designation?: string;
  readonly projectRoleId: string;
  readonly roleName?: string;
  readonly startDate: string;
  readonly endDate?: string;
  readonly allocationPercent: number;
  readonly billable: boolean;
  readonly billingRate?: number;
  readonly costRate?: number;
  readonly status: TeamMemberStatus;
  readonly notes?: string;
  readonly totalAllocationPercent: number;
  readonly overAllocated: boolean;
}

export interface TeamMemberInput {
  readonly billingUnit?: string | null;
  readonly employeeId: string;
  readonly projectRoleId: string;
  readonly startDate: string;
  readonly endDate?: string | null;
  readonly allocationPercent: number;
  readonly billable: boolean;
  readonly billingRate?: number | null;
  readonly costRate?: number | null;
  readonly notes?: string | null;
}

export interface ProjectMembership {
  readonly memberId: string;
  readonly projectId: string;
  readonly projectCode: string;
  readonly projectName: string;
  readonly projectStatus: ProjectStatus;
  readonly employeeId: string;
  readonly roleName: string;
  readonly allocationPercent: number;
  readonly startDate: string;
  readonly endDate?: string;
  readonly billable: boolean;
  readonly isActive: boolean;
  /** Theirs through their department rather than a place on the team, so no share of their time. */
  readonly isDefault?: boolean;
}

export type PhaseStatus = 'NotStarted' | 'InProgress' | 'Completed' | 'OnHold';

export interface Phase {
  readonly id: string;
  readonly name: string;
  readonly sortOrder: number;
  readonly startDate?: string;
  readonly endDate?: string;
  readonly ownerEmployeeId?: string;
  readonly ownerName?: string;
  readonly budget?: number;
  readonly status: PhaseStatus;
  readonly progress: number;
  readonly measuredProgress: number;
  readonly taskCount: number;
}

export interface PhaseInput {
  readonly name: string;
  readonly sortOrder?: number | null;
  readonly startDate?: string | null;
  readonly endDate?: string | null;
  readonly ownerEmployeeId?: string | null;
  readonly budget?: number | null;
  readonly status: PhaseStatus;
  readonly progress: number;
}

export type ColumnCategory = 'Backlog' | 'Todo' | 'InProgress' | 'Done';

export interface BoardColumn {
  readonly id: string;
  readonly name: string;
  readonly sortOrder: number;
  readonly category: ColumnCategory;
  readonly wipLimit?: number;
  readonly taskCount: number;
}

export interface ColumnInput {
  readonly id?: string | null;
  readonly name: string;
  readonly category: ColumnCategory;
  readonly wipLimit?: number | null;
}

export type TaskType = 'Epic' | 'Story' | 'Task' | 'Subtask' | 'Bug' | 'ChangeRequest' | 'Incident' | 'ServiceRequest' | 'Experiment';

export const TASK_TYPES: readonly TaskType[] = ['Epic', 'Story', 'Task', 'Subtask', 'Bug', 'ChangeRequest', 'Incident', 'ServiceRequest', 'Experiment'];

export interface MentionablePerson {
  readonly employeeId: string;
  readonly name: string;
}

export interface TaskComment {
  readonly id: string;
  readonly authorEmployeeId: string;
  readonly authorName?: string;
  readonly body: string;
  readonly postedAt: string;
  readonly editedAt?: string;
  readonly canEdit: boolean;
  readonly canDelete: boolean;
}

export interface ActivityEntry {
  readonly id: string;
  readonly field: string;
  readonly oldValue?: string;
  readonly newValue?: string;
  readonly actorName?: string;
  readonly at: string;
}

export interface CodeLink {
  readonly provider: string;
  readonly kind: 'Commit' | 'PullRequest';
  readonly externalId: string;
  readonly title: string;
  readonly url?: string;
  readonly author?: string;
  readonly state?: string;
  readonly occurredAt: string;
}

export interface CodeLinkSetup {
  readonly connectionId: string;
  readonly name: string;
  readonly adapterKey: string;
  readonly isActive: boolean;
  readonly webhookPath: string;
}

export interface TaskConversationView {
  readonly comments: readonly TaskComment[];
  readonly activity: readonly ActivityEntry[];
  readonly watchers: readonly { readonly employeeId: string; readonly name?: string }[];
  readonly people: readonly MentionablePerson[];
  readonly codeLinks: readonly CodeLink[];
  readonly isWatching: boolean;
  readonly canComment: boolean;
  readonly canAttach: boolean;
}

export interface TaskViewFilters {
  readonly search?: string | null;
  readonly type?: TaskType | null;
  readonly assigneeEmployeeId?: string | null;
  readonly unassigned?: boolean | null;
  readonly priority?: WorkPriority | null;
  readonly sprintId?: string | null;
  readonly backlog?: boolean | null;
  readonly overdue?: boolean | null;
  readonly includeDone?: boolean | null;
}

export interface SavedTaskView {
  readonly id: string;
  readonly name: string;
  readonly filters: TaskViewFilters;
  readonly isShared: boolean;
  readonly canDelete: boolean;
}

export interface BulkTaskInput {
  readonly taskIds: readonly string[];
  readonly columnId?: string | null;
  readonly assigneeEmployeeId?: string | null;
  readonly clearAssignee?: boolean;
  readonly priority?: WorkPriority | null;
  readonly sprintId?: string | null;
  readonly clearSprint?: boolean;
  readonly dueDate?: string | null;
}

export interface TaskImportRow {
  readonly line: number;
  readonly key?: string;
  readonly title: string;
  readonly type: TaskType;
  readonly priority: WorkPriority;
  readonly assigneeName?: string;
  readonly columnName: string;
  readonly parentKey?: string;
  readonly dueDate?: string;
  readonly alreadyImported: boolean;
  readonly warnings: readonly string[];
  readonly errors: readonly string[];
}

export interface TaskImportPreview {
  readonly rows: readonly TaskImportRow[];
  readonly willCreate: number;
  readonly alreadyImported: number;
  readonly withErrors: number;
}

export interface ProjectWorkload {
  readonly weeks: readonly string[];
  readonly people: readonly {
    readonly employeeId: string;
    readonly employeeName?: string;
    readonly openTasks: number;
    readonly overdue: number;
    readonly unestimated: number;
    readonly remainingHours: number;
    readonly unscheduledHours: number;
    readonly weeks: readonly { readonly weekStart: string; readonly plannedHours: number; readonly capacityHours: number }[];
  }[];
  readonly unassignedTasks: number;
}

export type SlaWeekday = 'Monday' | 'Tuesday' | 'Wednesday' | 'Thursday' | 'Friday' | 'Saturday' | 'Sunday';

export interface SlaCalendar {
  readonly alwaysOn: boolean;
  readonly dayStart: string;
  readonly dayEnd: string;
  readonly workingDays: readonly SlaWeekday[];
}

export interface SlaTarget {
  readonly priority: WorkPriority;
  readonly responseMinutes: number;
  readonly resolutionMinutes: number;
  readonly creditPercent: number;
}

export interface SlaPolicy {
  readonly calendar: SlaCalendar;
  readonly targets: readonly SlaTarget[];
  readonly pausedColumnIds: readonly string[];
  readonly monthlyCreditCapPercent: number;
}

export interface SlaTicket {
  readonly taskId: string;
  readonly code: string;
  readonly title: string;
  readonly type: TaskType;
  readonly priority: WorkPriority;
  readonly columnName?: string;
  readonly assigneeEmployeeId?: string;
  readonly assigneeName?: string;
  readonly openedAt: string;
  readonly responseDueAt: string;
  readonly resolutionDueAt: string;
  readonly respondedAt?: string;
  readonly resolvedAt?: string;
  readonly isPaused: boolean;
  readonly responseBreached: boolean;
  readonly resolutionBreached: boolean;
  readonly excludedReason?: string;
}

export interface SlaPriorityLine {
  readonly priority: WorkPriority;
  readonly opened: number;
  readonly resolved: number;
  readonly responseMeasured: number;
  readonly responseMet: number;
  readonly resolutionMeasured: number;
  readonly resolutionMet: number;
}

export interface SlaMonthReport {
  readonly month: string;
  readonly opened: number;
  readonly resolved: number;
  readonly responseMeasured: number;
  readonly responseMet: number;
  readonly resolutionMeasured: number;
  readonly resolutionMet: number;
  readonly breaches: number;
  readonly excluded: number;
  readonly creditPercent: number;
  readonly priorities: readonly SlaPriorityLine[];
  readonly responseMetPercent?: number;
  readonly resolutionMetPercent?: number;
}

export interface ServiceLevelView {
  readonly projectId: string;
  readonly policy?: SlaPolicy;
  readonly defaults: SlaPolicy;
  readonly columns: readonly { readonly id: string; readonly name: string }[];
  readonly tickets: readonly SlaTicket[];
  readonly report: SlaMonthReport;
  readonly canManage: boolean;
  readonly canManageTickets: boolean;
  readonly canManageCredits: boolean;
}

export interface ServiceLevelRow {
  readonly projectId: string;
  readonly code: string;
  readonly name: string;
  readonly clientId?: string;
  readonly clientName?: string;
  readonly report: SlaMonthReport;
}

export const TASK_TYPE_ICONS: Readonly<Record<TaskType, string>> = {
  Epic: 'pi pi-bolt',
  Story: 'pi pi-bookmark',
  Task: 'pi pi-check-square',
  Subtask: 'pi pi-minus',
  Bug: 'pi pi-exclamation-circle',
  ChangeRequest: 'pi pi-arrow-right-arrow-left',
  Incident: 'pi pi-exclamation-triangle',
  ServiceRequest: 'pi pi-inbox',
  Experiment: 'pi pi-sparkles',
};

export interface ProjectTask {
  readonly id: string;
  readonly projectId: string;
  readonly projectCode?: string;
  readonly projectName?: string;
  readonly number: number;
  readonly code: string;
  readonly type: TaskType;
  readonly parentTaskId?: string;
  readonly parentCode?: string;
  readonly phaseId?: string;
  readonly milestoneId?: string;
  readonly sprintId?: string;
  readonly requirementId?: string;
  readonly title: string;
  readonly description?: string;
  readonly assigneeEmployeeId?: string;
  readonly assigneeName?: string;
  readonly reporterEmployeeId?: string;
  readonly reporterName?: string;
  readonly priority: WorkPriority;
  readonly columnId: string;
  readonly columnName?: string;
  readonly category: ColumnCategory;
  readonly startDate?: string;
  readonly dueDate?: string;
  readonly estimatedHours?: number;
  readonly actualHours?: number;
  readonly storyPoints?: number;
  readonly progress: number;
  readonly billable: boolean;
  readonly openToTeam: boolean;
  readonly rank: number;
  readonly completedDate?: string;
  readonly isOverdue: boolean;
  readonly childCount: number;
  readonly openPredecessors: number;
}

export interface TaskInput {
  readonly type: TaskType;
  readonly parentTaskId?: string | null;
  readonly phaseId?: string | null;
  readonly milestoneId?: string | null;
  readonly sprintId?: string | null;
  readonly requirementId?: string | null;
  readonly columnId?: string | null;
  readonly title: string;
  readonly description?: string | null;
  readonly assigneeEmployeeId?: string | null;
  readonly priority: WorkPriority;
  readonly startDate?: string | null;
  readonly dueDate?: string | null;
  readonly estimatedHours?: number | null;
  readonly actualHours?: number | null;
  readonly storyPoints?: number | null;
  readonly progress?: number | null;
  readonly billable?: boolean | null;
  readonly openToTeam?: boolean | null;
}

/** The organisation or a department, and the default project its people book to. */
export interface DefaultProjectRow {
  readonly departmentId?: string;
  readonly name: string;
  readonly departmentCode?: string;
  /** Set in the department form. Functions are not listed: they book to their department's project. */
  readonly hasDefaultProject?: boolean;
  readonly projectId?: string;
  readonly projectCode?: string;
  readonly projectName?: string;
  /** Its own project is missing or closed, so its people use one from further up the tree. */
  readonly isInherited: boolean;
  readonly managerEmployeeId?: string;
  readonly managerName?: string;
}

export interface BoardView {
  readonly columns: readonly BoardColumn[];
  readonly tasks: readonly ProjectTask[];
}

export type DependencyType = 'FinishToStart' | 'StartToStart' | 'FinishToFinish' | 'StartToFinish';

export const DEPENDENCY_LABELS: Readonly<Record<DependencyType, string>> = {
  FinishToStart: 'Finish to start',
  StartToStart: 'Start to start',
  FinishToFinish: 'Finish to finish',
  StartToFinish: 'Start to finish',
};

export interface Dependency {
  readonly id: string;
  readonly predecessorTaskId: string;
  readonly predecessorCode?: string;
  readonly predecessorTitle?: string;
  readonly predecessorDone: boolean;
  readonly successorTaskId: string;
  readonly successorCode?: string;
  readonly successorTitle?: string;
  readonly type: DependencyType;
  readonly lagDays: number;
}

export type RequirementType = 'Business' | 'Functional' | 'NonFunctional' | 'Technical' | 'Compliance';
export type RequirementPriority = 'Must' | 'Should' | 'Could' | 'Wont';
export type RequirementStatus = 'Draft' | 'Approved' | 'InProgress' | 'Implemented' | 'Verified' | 'Rejected' | 'Deferred';

export interface Requirement {
  readonly id: string;
  readonly code: string;
  readonly title: string;
  readonly description?: string;
  readonly type: RequirementType;
  readonly priority: RequirementPriority;
  readonly source?: string;
  readonly ownerEmployeeId?: string;
  readonly ownerName?: string;
  readonly status: RequirementStatus;
  readonly acceptanceCriteria?: string;
  readonly taskCount: number;
  readonly doneTaskCount: number;
}

export type MilestoneStatus = 'Planned' | 'InProgress' | 'Achieved' | 'Cancelled';

export interface Milestone {
  readonly requiresAcceptance: boolean;
  readonly acceptedOn?: string;
  readonly acceptedBy?: string;
  readonly acceptanceEvidence?: string;
  readonly id: string;
  readonly projectId: string;
  readonly projectCode?: string;
  readonly projectName?: string;
  readonly name: string;
  readonly description?: string;
  readonly plannedDate: string;
  readonly actualDate?: string;
  readonly ownerEmployeeId?: string;
  readonly ownerName?: string;
  readonly phaseId?: string;
  readonly status: MilestoneStatus;
  readonly percentComplete: number;
  readonly measuredPercent: number;
  readonly taskCount: number;
  readonly isBillable: boolean;
  readonly daysOverdue: number;
  /** The project's customer, on the register across projects. */
  readonly clientId?: string;
  readonly clientName?: string;
}

export interface MilestoneInput {
  readonly name: string;
  readonly description?: string | null;
  readonly plannedDate: string;
  readonly ownerEmployeeId?: string | null;
  readonly phaseId?: string | null;
  readonly status?: MilestoneStatus | null;
  readonly percentComplete?: number | null;
  readonly isBillable?: boolean | null;
  readonly requiresAcceptance?: boolean | null;
}

export type SprintStatus = 'Planned' | 'Active' | 'Completed' | 'Cancelled';

export interface Sprint {
  readonly id: string;
  readonly projectId: string;
  readonly projectCode?: string;
  readonly projectName?: string;
  readonly name: string;
  readonly startDate: string;
  readonly endDate: string;
  readonly goal?: string;
  readonly capacityPoints?: number;
  readonly status: SprintStatus;
  readonly committedPoints?: number;
  readonly completedPoints?: number;
  readonly plannedPoints: number;
  readonly donePoints: number;
  readonly taskCount: number;
  readonly doneTaskCount: number;
  readonly reviewNotes?: string;
  readonly retrospectiveNotes?: string;
}

export interface SprintInput {
  readonly name: string;
  readonly startDate: string;
  readonly endDate: string;
  readonly goal?: string | null;
  readonly capacityPoints?: number | null;
  readonly reviewNotes?: string | null;
  readonly retrospectiveNotes?: string | null;
}

export interface BurndownPoint {
  readonly date: string;
  readonly ideal: number;
  readonly remaining?: number;
}

export interface VelocityPoint {
  readonly sprintId: string;
  readonly name: string;
  readonly endDate: string;
  readonly committed: number;
  readonly completed: number;
}

export interface CalendarEvent {
  readonly kind: 'Phase' | 'Milestone' | 'Sprint' | 'Meeting' | 'Task';
  readonly id: string;
  readonly title: string;
  readonly start: string;
  readonly end: string;
  readonly status?: string;
  readonly detail?: string;
}

export type MeetingType = 'Kickoff' | 'StatusReview' | 'SprintPlanning' | 'SprintReview' | 'Retrospective' | 'Steering' | 'Client' | 'Other';
export type MeetingStatus = 'Scheduled' | 'Held' | 'Cancelled';
export type ActionStatus = 'Open' | 'Done' | 'Cancelled';

export interface MeetingAction {
  readonly id: string;
  readonly meetingId: string;
  readonly description: string;
  readonly ownerEmployeeId?: string;
  readonly ownerName?: string;
  readonly dueDate?: string;
  readonly status: ActionStatus;
  readonly completedOn?: string;
  readonly isOverdue: boolean;
}

export interface Meeting {
  readonly id: string;
  readonly title: string;
  readonly type: MeetingType;
  readonly date: string;
  readonly startTime?: string;
  readonly durationMinutes?: number;
  readonly location?: string;
  readonly participantEmployeeIds: readonly string[];
  readonly participantNames: readonly string[];
  readonly externalParticipants?: string;
  readonly agenda?: string;
  readonly minutes?: string;
  readonly ownerEmployeeId?: string;
  readonly ownerName?: string;
  readonly status: MeetingStatus;
  readonly actions: readonly MeetingAction[];
}

export interface MeetingInput {
  readonly title: string;
  readonly type: MeetingType;
  readonly date: string;
  readonly startTime?: string | null;
  readonly durationMinutes?: number | null;
  readonly location?: string | null;
  readonly participantEmployeeIds?: readonly string[] | null;
  readonly externalParticipants?: string | null;
  readonly agenda?: string | null;
  readonly minutes?: string | null;
  readonly ownerEmployeeId?: string | null;
  readonly status?: MeetingStatus | null;
}

export interface HealthResult {
  readonly schedule: HealthRating;
  readonly budget: HealthRating;
  readonly resources: HealthRating;
  readonly scope: HealthRating;
  readonly quality: HealthRating;
  readonly risk: HealthRating;
  readonly issues: HealthRating;
  readonly clientSatisfaction: HealthRating;
  readonly overall: HealthRating;
  readonly score: number;
  readonly progressPercent: number;
  readonly reasons: readonly string[];
}

export interface HealthTrendPoint {
  readonly assessedOn: string;
  readonly overall: HealthRating;
  readonly score: number;
  readonly progressPercent: number;
}

export interface HealthView {
  readonly current: HealthResult;
  readonly assessedOn: string;
  readonly trend: readonly HealthTrendPoint[];
}

export interface ProjectDashboard {
  readonly project: ProjectItem;
  readonly health: HealthView;
  readonly elapsedPercent: number;
  readonly tasks: {
    readonly total: number;
    readonly open: number;
    readonly done: number;
    readonly overdue: number;
    readonly byCategory: Readonly<Record<string, number>>;
    readonly byType: Readonly<Record<string, number>>;
  };
  readonly milestones: readonly Milestone[];
  readonly baseline?: ProjectBaseline;
  readonly milestonesAchieved: number;
  readonly milestonesTotal: number;
  readonly raid: {
    readonly openRisks: number;
    readonly highRisks: number;
    readonly openIssues: number;
    readonly criticalIssues: number;
    readonly openAssumptions: number;
    readonly openDependencies: number;
  };
  readonly pendingChangeRequests: number;
  readonly openActions: number;
  readonly activeSprint?: Sprint;
  readonly burndown: readonly BurndownPoint[];
  readonly velocity: readonly VelocityPoint[];
  readonly phases: readonly Phase[];
}

export interface ProjectRole {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly description?: string;
  readonly skills: readonly string[];
  readonly isSystem: boolean;
  readonly isActive: boolean;
  readonly sortOrder: number;
}

export interface ProjectHealthThresholds {
  readonly scheduleAmberGap: number;
  readonly scheduleRedGap: number;
  readonly milestoneRedOverdueDays: number;
  readonly resourceEndingSoonDays: number;
  readonly scopeAmberPendingChanges: number;
  readonly scopeRedPendingChanges: number;
  readonly scopeRedScheduleImpactDays: number;
  readonly qualityAmberOpenBugs: number;
  readonly qualityRedOpenBugs: number;
  readonly riskAmberScore: number;
  readonly riskRedScore: number;
  readonly issueRedOverdueCount: number;
  readonly overallAmberScore: number;
  readonly overallRedScore: number;
}

/** "TimeAndMaterial" -> "Time and material": enum values as words, for places without a label map. */
export function humanize(value: string | undefined | null): string {
  if (!value) {
    return '';
  }

  const spaced = value.replace(/([a-z])([A-Z])/g, '$1 $2').toLowerCase();
  return spaced.charAt(0).toUpperCase() + spaced.slice(1);
}

// ----- Plan activities: who works on each milestone, their planned hours and tasks -----

export type ActivityStatus = 'New' | 'InProgress' | 'Closed';

export interface ActivityTaskGroup {
  readonly category: string;
  readonly tasks: readonly string[];
}

export interface ActivityTeamOption {
  readonly employeeId: string;
  readonly name: string;
  readonly roleName?: string;
  readonly allocationPercent: number;
}

export interface MilestoneActivityItem {
  readonly id: string;
  readonly employeeId: string;
  readonly employeeName?: string;
  readonly roleName?: string;
  readonly plannedHours: number;
  readonly startDate: string;
  readonly endDate: string;
  readonly status: ActivityStatus;
  readonly tasks: readonly string[];
}

export interface MilestoneActivities {
  readonly milestoneId: string;
  readonly periodFrom: string;
  readonly periodTo: string;
  readonly activities: readonly MilestoneActivityItem[];
}

export interface ProjectActivities {
  readonly milestones: readonly MilestoneActivities[];
  readonly team: readonly ActivityTeamOption[];
  readonly catalog: readonly ActivityTaskGroup[];
}

export interface ActivityInput {
  readonly employeeId: string;
  readonly plannedHours: number;
  readonly status?: ActivityStatus | null;
  readonly tasks: readonly string[];
}
