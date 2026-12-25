/** Project check-ins (`/api/v1/me/check-ins`, `/api/v1/projects/check-ins`). */

export type CheckInCadence = 'Daily' | 'Weekly';
export type CheckInRatingRule = 'EveryCheckIn' | 'Weekly' | 'Never';
export type CheckInReviewer = 'ProjectManager' | 'DeliveryManager' | 'ReportingManager';
export type CheckInWorkload = 'TooLight' | 'AboutRight' | 'TooMuch';
export type ProjectFit = 'StrongFit' | 'GoodFit' | 'NeedsSupport' | 'NotAFit';
export type CheckInSignal = 'PerceptionGap' | 'LowSatisfaction' | 'FitRisk' | 'NeedsSupport' | 'IrregularCheckIns';
export type WeekDay = 'Monday' | 'Tuesday' | 'Wednesday' | 'Thursday' | 'Friday' | 'Saturday' | 'Sunday';

export interface CheckInRules {
  readonly defaultCadence: CheckInCadence;
  readonly weeklyDueDay: WeekDay;
  /** "18:00:00". */
  readonly dueTime: string;
  readonly reminderHoursBefore: number;
  readonly flagAfterMissed: number;
  readonly projectsCanOverride: boolean;
  readonly reviewer: CheckInReviewer;
  readonly reviewWithinDays: number;
  readonly ratingRule: CheckInRatingRule;
  readonly askFit: boolean;
  readonly feedbackVisible: boolean;
  readonly privateNotes: boolean;
  readonly askNext: boolean;
  readonly askBlockers: boolean;
  readonly askMood: boolean;
  readonly askWorkload: boolean;
}

export interface ProjectCheckInRow {
  readonly projectId: string;
  readonly code: string;
  readonly name: string;
  readonly customerName?: string | null;
  readonly billingType: string;
  readonly projectManagerName?: string | null;
  /** The project's own cadence; null follows the organisation. */
  readonly cadence?: CheckInCadence | null;
  readonly effectiveCadence: CheckInCadence;
}

export interface CheckInSettingsView {
  readonly rules: CheckInRules;
  readonly projects: readonly ProjectCheckInRow[];
}

/** A check-in, or a missed one (no id, status Missed). */
export interface ProjectCheckInItem {
  readonly id?: string | null;
  readonly projectId: string;
  readonly projectCode: string;
  readonly projectName: string;
  readonly employeeId: string;
  readonly employeeName: string;
  readonly employeeCode?: string | null;
  readonly roleName?: string | null;
  readonly cadence: CheckInCadence;
  readonly periodStart: string;
  readonly periodEnd: string;
  readonly status: 'Submitted' | 'Reviewed' | 'Missed';
  readonly submittedAt?: string | null;
  readonly late: boolean;
  readonly done?: string | null;
  readonly next?: string | null;
  readonly blockers?: string | null;
  readonly needsHelp: boolean;
  readonly mood?: number | null;
  readonly workload?: CheckInWorkload | null;
  readonly ratingRequired: boolean;
  readonly reviewerName?: string | null;
  readonly reviewedAt?: string | null;
  readonly rating?: number | null;
  readonly delivery?: number | null;
  readonly quality?: number | null;
  readonly communication?: number | null;
  readonly ownership?: number | null;
  readonly fit?: ProjectFit | null;
  readonly feedback?: string | null;
  readonly privateNote?: string | null;
  readonly canReview: boolean;
}

export interface CheckInWeek {
  readonly weekStart: string;
  readonly mood?: number | null;
  readonly rating?: number | null;
  readonly fit?: ProjectFit | null;
}

export interface CheckInPeriodState {
  readonly start: string;
  readonly end: string;
  readonly state: 'Sent' | 'Rated' | 'Seen' | 'Missed' | 'Due' | 'Away' | 'None';
  readonly rating?: number | null;
}

export interface MyCheckInProject {
  readonly projectId: string;
  readonly code: string;
  readonly name: string;
  readonly cadence?: CheckInCadence | null;
  readonly reviewerName?: string | null;
  readonly periodStart?: string | null;
  readonly periodEnd?: string | null;
  /** Local wall-clock time, no zone. */
  readonly dueAt?: string | null;
  readonly pastDue: boolean;
  readonly current?: ProjectCheckInItem | null;
  readonly periods: readonly CheckInPeriodState[];
  readonly trend: readonly CheckInWeek[];
  readonly onTime: number;
  readonly expected: number;
  /** The department's default project: check in when you like, nothing is ever due. */
  readonly optional?: boolean;
}

export interface CheckInQuestions {
  readonly next: boolean;
  readonly blockers: boolean;
  readonly mood: boolean;
  readonly workload: boolean;
  readonly feedbackVisible: boolean;
}

export interface MyCheckInsView {
  readonly questions: CheckInQuestions;
  readonly projects: readonly MyCheckInProject[];
  readonly feedback: readonly ProjectCheckInItem[];
}

export interface CheckInAnswersInput {
  readonly projectId: string;
  readonly done: string;
  readonly next?: string | null;
  readonly blockers?: string | null;
  readonly needsHelp: boolean;
  readonly mood?: number | null;
  readonly workload?: CheckInWorkload | null;
}

export interface CheckInReviewInput {
  readonly rating?: number | null;
  readonly delivery?: number | null;
  readonly quality?: number | null;
  readonly communication?: number | null;
  readonly ownership?: number | null;
  readonly fit?: ProjectFit | null;
  readonly feedback?: string | null;
  readonly privateNote?: string | null;
}

export interface CheckInProjectOption {
  readonly id: string;
  readonly code: string;
  readonly name: string;
}

export interface CheckInReviewList {
  readonly items: readonly ProjectCheckInItem[];
  readonly projects: readonly CheckInProjectOption[];
  readonly ratingRule: CheckInRatingRule;
  readonly askFit: boolean;
  readonly privateNotes: boolean;
  readonly feedbackVisible: boolean;
  readonly flagAfterMissed: number;
}

export interface PerformanceRow {
  readonly employeeId: string;
  readonly employeeName: string;
  readonly employeeCode?: string | null;
  readonly roleName?: string | null;
  readonly allocationPercent: number;
  readonly projectId: string;
  readonly projectCode: string;
  readonly cadence: CheckInCadence;
  readonly onTime: number;
  readonly expected: number;
  readonly mood?: number | null;
  readonly rating?: number | null;
  readonly fit?: ProjectFit | null;
  readonly workload?: CheckInWorkload | null;
  readonly weeks: readonly CheckInWeek[];
  readonly signals: readonly CheckInSignal[];
  readonly latestFeedback?: string | null;
  readonly latestReviewer?: string | null;
}

export interface PerformanceProject {
  readonly projectId: string;
  readonly code: string;
  readonly name: string;
  readonly customerName?: string | null;
  readonly billingType: string;
  readonly people: number;
  readonly onTimePercent?: number | null;
  readonly rating?: number | null;
  readonly mood?: number | null;
  readonly openBlockers: number;
  readonly fitConcerns: number;
  readonly health: 'Healthy' | 'Watch' | 'AtRisk';
}

export interface CheckInPerformance {
  readonly weeks: readonly string[];
  readonly projects: readonly PerformanceProject[];
  readonly people: readonly PerformanceRow[];
}
