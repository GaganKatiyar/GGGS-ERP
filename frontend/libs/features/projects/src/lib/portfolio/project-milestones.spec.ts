import type { BillingTrigger, Milestone } from '@gggs/shared/models';
import { describe, expect, it } from 'vitest';
import { type MilestoneFilter, filterMilestones, joinMilestones } from './project-milestones';

const today = '2026-11-26';

const milestone = (id: string, plannedDate: string, changes: Partial<Milestone> = {}): Milestone => ({
  id,
  projectId: 'shop',
  projectName: 'Web shop',
  name: `Milestone ${id}`,
  plannedDate,
  status: 'Planned',
  percentComplete: 0,
  measuredPercent: 0,
  taskCount: 0,
  isBillable: false,
  requiresAcceptance: false,
  daysOverdue: 0,
  clientId: 'northwind',
  clientName: 'Northwind',
  ...changes,
});

const trigger = (milestoneId: string, state: BillingTrigger['state'], changes: Partial<BillingTrigger> = {}): BillingTrigger => ({
  projectId: 'shop',
  projectCode: 'SHOP',
  projectName: 'Web shop',
  customerName: 'Northwind',
  billingType: 'FixedPrice',
  currency: 'USD',
  milestoneId,
  milestoneName: `Milestone ${milestoneId}`,
  periodFrom: '2026-10-01',
  periodTo: '2026-10-31',
  dueDate: '2026-10-31',
  deliveryStatus: 'Planned',
  requiresAcceptance: false,
  amountEstimated: false,
  state,
  daysLate: 0,
  canRaise: state === 'Ready' || state === 'Returned',
  ...changes,
});

const milestones = [
  milestone('late', '2026-10-31', { isBillable: true, daysOverdue: 26 }),
  milestone('soon', '2026-12-01'),
  milestone('later', '2027-02-01', { status: 'InProgress' }),
  milestone('done', '2026-11-10', { status: 'Achieved', isBillable: true }),
];
const triggers = [
  trigger('late', 'Ready'),
  trigger('done', 'Sent', { deliveryStatus: 'Achieved' }),
  trigger('old', 'Returned', { deliveryStatus: 'Achieved', dueDate: '2025-06-30', projectName: 'Old app', customerName: 'Aster' }),
];
const all: MilestoneFilter = { status: 'all', billing: '', customer: '', project: '', owner: '', search: '' };
const keys = (filter: Partial<MilestoneFilter>) => filterMilestones(joinMilestones(milestones, triggers), { ...all, ...filter }, today).map((row) => row.key);

describe('project milestones', () => {
  it('joins each billable milestone with its trigger, and keeps an unbilled trigger without a loaded milestone', () => {
    const rows = joinMilestones(milestones, triggers);
    expect(rows).toHaveLength(5);
    expect(rows.find((row) => row.key === 'late')?.trigger?.state).toBe('Ready');
    expect(rows.find((row) => row.key === 'soon')?.trigger).toBeUndefined();
    const old = rows.find((row) => row.key === 'old');
    expect(old).toMatchObject({ projectName: 'Old app', customerName: 'Aster', status: 'Achieved', isBillable: true });
  });

  it('shows due milestones by window, overdue included', () => {
    expect(keys({ status: 'due7' })).toEqual(['late', 'soon']);
    expect(keys({ status: 'due90' })).toEqual(['late', 'soon', 'later']);
    expect(keys({ status: 'overdue' })).toEqual(['late']);
  });

  it('filters by milestone status', () => {
    expect(keys({ status: 'allopen' })).toEqual(['late', 'soon', 'later']);
    expect(keys({ status: 'inprogress' })).toEqual(['later']);
    expect(keys({ status: 'achieved' })).toEqual(['old', 'done']);
  });

  it('filters by billing', () => {
    expect(keys({ billing: 'raise' })).toEqual(['old', 'late']);
    expect(keys({ billing: 'done' })).toEqual(['done']);
    expect(keys({ billing: 'upcoming' })).toEqual([]);
    expect(keys({ billing: 'notbillable' })).toEqual(['soon', 'later']);
    expect(keys({ billing: 'billable', status: 'due30' })).toEqual(['late']);
  });

  it('filters by customer, project and search', () => {
    expect(keys({ customer: 'northwind' })).toEqual(['late', 'done', 'soon', 'later']);
    expect(keys({ customer: 'name:Aster' })).toEqual(['old']);
    expect(keys({ search: 'old app' })).toEqual(['old']);
  });
});
