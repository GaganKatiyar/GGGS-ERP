import type {
  CheckInCadence,
  CheckInSignal,
  CheckInWorkload,
  PerformanceRow,
  ProjectCheckInItem,
  ProjectFit,
} from '@gggs/shared/models';

/** Status tones shared with the billing screens' `b-st--*` chips. */
export type Tone = 'ok' | 'info' | 'wait' | 'crit' | 'draft' | 'ready';

export const MOOD_LABEL: readonly string[] = ['', 'Struggling', 'Not great', 'Okay', 'Good', 'Great'];

export const RATING_LABEL: readonly string[] = ['', 'Poor', 'Below expectations', 'Meets expectations', 'Above expectations', 'Outstanding'];

export const WORKLOAD_LABEL: Record<CheckInWorkload, string> = { TooLight: 'Too light', AboutRight: 'About right', TooMuch: 'Too much' };

export const FIT_LABEL: Record<ProjectFit, string> = { StrongFit: 'Strong fit', GoodFit: 'Good fit', NeedsSupport: 'Needs support', NotAFit: 'Not a fit' };

export const FIT_HINT: Record<ProjectFit, string> = {
  StrongFit: 'Right skills, adds a lot',
  GoodFit: 'Does what the role needs',
  NeedsSupport: 'Fits with coaching or help',
  NotAFit: 'Consider another role or project',
};

export const FIT_TONE: Record<ProjectFit, Tone> = { StrongFit: 'info', GoodFit: 'ok', NeedsSupport: 'wait', NotAFit: 'crit' };

export const FITS: readonly ProjectFit[] = ['StrongFit', 'GoodFit', 'NeedsSupport', 'NotAFit'];

export const WORKLOADS: readonly CheckInWorkload[] = ['TooLight', 'AboutRight', 'TooMuch'];

export const SIGNAL_LABEL: Record<CheckInSignal, string> = {
  PerceptionGap: 'Perception gap',
  LowSatisfaction: 'Low satisfaction',
  FitRisk: 'Fit risk',
  NeedsSupport: 'Needs support',
  IrregularCheckIns: 'Irregular check-ins',
};

export const SIGNAL_TONE: Record<CheckInSignal, Tone> = { PerceptionGap: 'wait', LowSatisfaction: 'wait', FitRisk: 'crit', NeedsSupport: 'wait', IrregularCheckIns: 'draft' };

/** The four 1-5 scores a reviewer can give beside the overall rating. */
export const DIMENSIONS = [
  { key: 'delivery', label: 'Delivery', hint: 'planned work done' },
  { key: 'quality', label: 'Quality', hint: 'little rework' },
  { key: 'communication', label: 'Communication', hint: 'kept people informed' },
  { key: 'ownership', label: 'Ownership', hint: 'raised issues early' },
] as const;

export type Dimension = (typeof DIMENSIONS)[number]['key'];

const short = new Intl.DateTimeFormat('en-GB', { weekday: 'short', day: 'numeric', month: 'short', timeZone: 'UTC' });
const dayMonth = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', timeZone: 'UTC' });

function utc(iso: string): Date {
  const [year, month, day] = iso.slice(0, 10).split('-').map(Number);
  return new Date(Date.UTC(year, month - 1, day));
}

/** "Fri, 27 Nov" for a day; "Week of 23 Nov" for a week. */
export function periodLabel(cadence: CheckInCadence, start: string): string {
  return cadence === 'Daily' ? short.format(utc(start)) : 'Week of ' + dayMonth.format(utc(start));
}

export function dayLabel(iso: string): string {
  return dayMonth.format(utc(iso));
}

export function moodText(mood?: number | null): string {
  return mood ? `${mood}/5 · ${MOOD_LABEL[mood]}` : 'Not answered';
}

export function moodTone(mood?: number | null): Tone {
  return !mood ? 'draft' : mood <= 2 ? 'wait' : mood >= 4 ? 'info' : 'draft';
}

/** One decimal, or a dash when there is nothing to average. */
export function score(value?: number | null): string {
  return value === null || value === undefined ? '—' : value.toFixed(1);
}

/** A bar's height in pixels for a 1-5 value. */
export function bar(value: number | null | undefined, pixels: number): number {
  return value ? Math.round((value / 5) * pixels) : 0;
}

export type ReviewFilter = 'pending' | 'blockers' | 'missed' | 'reviewed' | 'all';

export function hasBlocker(item: ProjectCheckInItem): boolean {
  return item.needsHelp || !!item.blockers;
}

export function matchesReview(item: ProjectCheckInItem, filter: ReviewFilter, project: string, search: string): boolean {
  const term = search.trim().toLowerCase();
  const byStatus =
    filter === 'all' ||
    (filter === 'pending' && item.status === 'Submitted') ||
    (filter === 'blockers' && item.status === 'Submitted' && hasBlocker(item)) ||
    (filter === 'missed' && item.status === 'Missed') ||
    (filter === 'reviewed' && item.status === 'Reviewed');
  return byStatus && (!project || item.projectId === project) && (!term || `${item.employeeName} ${item.employeeCode ?? ''} ${item.projectCode}`.toLowerCase().includes(term));
}

export function reviewCounts(items: readonly ProjectCheckInItem[]): Record<Exclude<ReviewFilter, 'all'>, number> {
  return {
    pending: items.filter((item) => item.status === 'Submitted').length,
    blockers: items.filter((item) => item.status === 'Submitted' && hasBlocker(item)).length,
    missed: items.filter((item) => item.status === 'Missed').length,
    reviewed: items.filter((item) => item.status === 'Reviewed').length,
  };
}

/** A stable key for an item, missed ones having no id. */
export function itemKey(item: ProjectCheckInItem): string {
  return item.id ?? `missed:${item.projectId}:${item.employeeId}:${item.periodStart}`;
}

export function statusLabel(item: ProjectCheckInItem): string {
  if (item.status === 'Submitted') {
    return 'To review';
  }
  if (item.status === 'Missed') {
    return 'Missed';
  }
  return item.rating ? `Rated ${item.rating}/5` : 'Seen';
}

export function statusTone(item: ProjectCheckInItem): Tone {
  return item.status === 'Submitted' ? 'ready' : item.status === 'Missed' ? 'wait' : 'ok';
}

/** Missed check-ins of one person on one project in the list. */
export function missedCount(items: readonly ProjectCheckInItem[], item: ProjectCheckInItem): number {
  return items.filter((other) => other.status === 'Missed' && other.employeeId === item.employeeId && other.projectId === item.projectId).length;
}

export function signalText(row: PerformanceRow, signal: CheckInSignal): string {
  switch (signal) {
    case 'PerceptionGap':
      return `Rates own work ${score(row.mood)}, the reviewer rates it ${score(row.rating)}. Agree on what good looks like in a 1:1.`;
    case 'LowSatisfaction':
      return row.workload === 'TooMuch' ? 'Unhappy with own work for 3 weeks and says the workload is too much.' : 'Unhappy with own work for 3 weeks.';
    case 'FitRisk':
      return 'The latest review says "Not a fit". Think about another role or project.';
    case 'NeedsSupport':
      return 'The latest review says they need coaching or help to fit the project.';
    case 'IrregularCheckIns':
      return `${row.onTime} of ${row.expected} check-ins on time, so problems surface late.`;
  }
}

/** "18:00:00" as "6:00 PM". */
export function timeText(time: string): string {
  const [hours, minutes] = time.split(':').map(Number);
  const suffix = hours >= 12 ? 'PM' : 'AM';
  return `${hours % 12 || 12}:${String(minutes ?? 0).padStart(2, '0')} ${suffix}`;
}
