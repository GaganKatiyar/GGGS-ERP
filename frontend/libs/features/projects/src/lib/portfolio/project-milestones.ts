import type { BillingTrigger, BillingTriggerState, Milestone, MilestoneStatus } from '@gggs/shared/models';

export type StatusFilter = 'due7' | 'due30' | 'due90' | 'overdue' | 'planned' | 'inprogress' | 'allopen' | 'achieved' | 'all';
export type BillingFilter = '' | 'billable' | 'notbillable' | 'raise' | 'progress' | 'upcoming' | 'done';

export const STATUS_OPTIONS: readonly { key: StatusFilter; label: string }[] = [
  { key: 'due7', label: 'Due in 7 days' },
  { key: 'due30', label: 'Due in 30 days' },
  { key: 'due90', label: 'Due in 90 days' },
  { key: 'overdue', label: 'Overdue' },
  { key: 'planned', label: 'Planned' },
  { key: 'inprogress', label: 'In progress' },
  { key: 'allopen', label: 'All open' },
  { key: 'achieved', label: 'Achieved' },
  { key: 'all', label: 'Any status' },
];

export const BILLING_OPTIONS: readonly { key: BillingFilter; label: string }[] = [
  { key: '', label: 'Any billing' },
  { key: 'billable', label: 'Billable' },
  { key: 'notbillable', label: 'Not billable' },
  { key: 'raise', label: 'To raise' },
  { key: 'progress', label: 'In billing' },
  { key: 'upcoming', label: 'Upcoming' },
  { key: 'done', label: 'Sent or paid' },
];

/** The billing filters that follow a billing state; picking one looks across every status. */
export const BILLING_STATES: Partial<Record<BillingFilter, readonly BillingTriggerState[]>> = {
  raise: ['Ready', 'Returned'],
  progress: ['PendingApproval', 'Approved', 'Invoiced'],
  upcoming: ['NotDue'],
  done: ['Sent', 'Paid'],
};

/** A milestone with its billing, when it bills. */
export interface MilestoneRow {
  readonly key: string;
  readonly projectId: string;
  readonly projectName: string;
  readonly customerKey?: string;
  readonly customerName?: string;
  readonly name: string;
  readonly plannedDate: string;
  readonly actualDate?: string;
  readonly ownerEmployeeId?: string;
  readonly ownerName?: string;
  readonly status: MilestoneStatus;
  readonly measuredPercent: number;
  readonly isBillable: boolean;
  readonly requiresAcceptance: boolean;
  readonly acceptedOn?: string;
  readonly daysOverdue: number;
  readonly trigger?: BillingTrigger;
}

export interface MilestoneFilter {
  readonly status: StatusFilter;
  readonly billing: BillingFilter;
  readonly customer: string;
  readonly project: string;
  readonly owner: string;
  readonly search: string;
}

const OPEN: readonly MilestoneStatus[] = ['Planned', 'InProgress'];

/**
 * Milestones joined with their billing triggers by milestone id. A trigger whose milestone is not loaded
 * (achieved long ago, still unbilled) gets a row of its own, so nothing waiting to be raised is hidden.
 */
export function joinMilestones(milestones: readonly Milestone[], triggers: readonly BillingTrigger[]): readonly MilestoneRow[] {
  const byMilestone = new Map(triggers.map((trigger) => [trigger.milestoneId, trigger]));
  const rows: MilestoneRow[] = [];
  const seen = new Set<string>();
  for (const milestone of milestones) {
    if (seen.has(milestone.id)) {
      continue;
    }
    seen.add(milestone.id);
    const trigger = byMilestone.get(milestone.id);
    rows.push({
      key: milestone.id,
      projectId: milestone.projectId,
      projectName: milestone.projectName ?? milestone.projectCode ?? trigger?.projectName ?? 'Project',
      customerKey: milestone.clientId ?? (trigger?.customerName ? `name:${trigger.customerName}` : undefined),
      customerName: milestone.clientName ?? trigger?.customerName,
      name: milestone.name,
      plannedDate: milestone.plannedDate,
      actualDate: milestone.actualDate,
      ownerEmployeeId: milestone.ownerEmployeeId,
      ownerName: milestone.ownerName,
      status: milestone.status,
      measuredPercent: milestone.measuredPercent,
      isBillable: milestone.isBillable || !!trigger,
      requiresAcceptance: milestone.requiresAcceptance,
      acceptedOn: milestone.acceptedOn,
      daysOverdue: milestone.daysOverdue,
      trigger,
    });
  }

  for (const trigger of triggers) {
    if (seen.has(trigger.milestoneId)) {
      continue;
    }
    seen.add(trigger.milestoneId);
    const achieved = trigger.deliveryStatus === 'Achieved';
    rows.push({
      key: trigger.milestoneId,
      projectId: trigger.projectId,
      projectName: trigger.projectName,
      customerKey: trigger.customerName ? `name:${trigger.customerName}` : undefined,
      customerName: trigger.customerName,
      name: trigger.milestoneName,
      plannedDate: trigger.dueDate,
      status: OPEN.includes(trigger.deliveryStatus as MilestoneStatus) || achieved ? (trigger.deliveryStatus as MilestoneStatus) : 'Planned',
      measuredPercent: achieved ? 100 : 0,
      isBillable: true,
      requiresAcceptance: trigger.requiresAcceptance,
      acceptedOn: trigger.acceptedOn,
      daysOverdue: 0,
      trigger,
    });
  }

  return rows.sort((first, second) => first.plannedDate.localeCompare(second.plannedDate) || first.projectName.localeCompare(second.projectName));
}

export function matchesStatus(row: MilestoneRow, status: StatusFilter, today: string): boolean {
  const open = OPEN.includes(row.status);
  switch (status) {
    case 'due7':
    case 'due30':
    case 'due90':
      return open && (row.daysOverdue > 0 || daysBetween(today, row.plannedDate) <= Number(status.slice(3)));
    case 'overdue':
      return open && row.daysOverdue > 0;
    case 'planned':
      return row.status === 'Planned';
    case 'inprogress':
      return row.status === 'InProgress';
    case 'allopen':
      return open;
    case 'achieved':
      return row.status === 'Achieved';
    default:
      return true;
  }
}

export function matchesBilling(row: MilestoneRow, billing: BillingFilter): boolean {
  if (!billing) {
    return true;
  }
  if (billing === 'billable' || billing === 'notbillable') {
    return row.isBillable === (billing === 'billable');
  }
  const states = BILLING_STATES[billing];
  return !!row.trigger && !!states?.includes(row.trigger.state);
}

export function filterMilestones(rows: readonly MilestoneRow[], filter: MilestoneFilter, today: string): readonly MilestoneRow[] {
  const term = filter.search.trim().toLowerCase();
  return rows.filter(
    (row) =>
      matchesStatus(row, filter.status, today) &&
      matchesBilling(row, filter.billing) &&
      (!filter.customer || row.customerKey === filter.customer) &&
      (!filter.project || row.projectId === filter.project) &&
      (!filter.owner || row.ownerEmployeeId === filter.owner) &&
      (!term || `${row.name} ${row.projectName} ${row.trigger?.projectCode ?? ''} ${row.customerName ?? ''}`.toLowerCase().includes(term)),
  );
}

/** Whole days from one ISO date to another; negative when the second is earlier. */
export function daysBetween(fromIso: string, toIso: string): number {
  const at = (iso: string) => {
    const [year, month, date] = iso.slice(0, 10).split('-').map(Number);
    return Date.UTC(year, month - 1, date);
  };
  return Math.round((at(toIso) - at(fromIso)) / 86_400_000);
}
