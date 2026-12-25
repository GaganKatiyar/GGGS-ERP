import type { DeliveryProjectRow, Milestone, ProjectItem } from '@gggs/shared/models';
import { describe, expect, it } from 'vitest';
import { type DashboardFilter, buildRows, csvRows, daysLeft, filterRows, groupByCustomer, marginBand, sortRows } from './project-dashboard';

const project = (id: string, changes: Partial<ProjectItem> = {}): ProjectItem =>
  ({
    id,
    code: id.toUpperCase(),
    name: `Project ${id}`,
    clientId: 'aster',
    clientName: 'Aster Retail',
    projectManagerEmployeeId: 'vikram',
    projectManagerName: 'Vikram Shah',
    billingType: 'TimeAndMaterial',
    status: 'Active',
    stage: 'Execution',
    healthStatus: 'NotAssessed',
    progressPercent: 0,
    startDate: '2026-08-01',
    endDate: '2027-01-31',
    teamSize: 2,
    ...changes,
  }) as ProjectItem;

const projects = [
  project('dps'),
  project('loy', { endDate: '2026-12-15', healthStatus: 'Red', progressPercent: 40 }),
  project('clm', { clientId: 'bright', clientName: 'Brightwave', billingType: 'FixedPrice', healthStatus: 'Amber', projectManagerEmployeeId: 'meera' }),
  project('int', { clientId: undefined, clientName: undefined, status: 'Completed', stage: 'Closure' }),
];
const finance = [{ projectId: 'dps', people: 6, allocatedFte: 4.1, billedFte: 4, marginPercent: 52 } as DeliveryProjectRow, { projectId: 'loy', people: 2, allocatedFte: 0.6, billedFte: 0.6, marginPercent: 12 } as DeliveryProjectRow];
const overdue = [{ projectId: 'dps' }, { projectId: 'dps' }, { projectId: 'loy' }] as Milestone[];
const none: DashboardFilter = { search: '', customer: '', model: '', manager: '', stage: '', health: '', margin: '', status: 'all', mine: null };
const ids = (filter: Partial<DashboardFilter>) => filterRows(buildRows(projects, finance, overdue), { ...none, ...filter }).map((row) => row.id);

describe('project dashboard', () => {
  it('joins each project with its staffing, margin and late milestones', () => {
    const [dps, , clm] = buildRows(projects, finance, overdue);
    expect(dps).toMatchObject({ people: 6, allocatedFte: 4.1, billedFte: 4, margin: 52, lateMilestones: 2 });
    expect(clm).toMatchObject({ people: 2, lateMilestones: 0 });
    expect(clm.margin).toBeUndefined();
    expect(buildRows(projects, null, [])[0].allocatedFte).toBeUndefined();
  });

  it('shows the default project of the user’s department with the internal ones, running without an end', () => {
    const [mine, other] = buildRows([project('ts', { type: 'DepartmentDefault', clientId: undefined, clientName: undefined, endDate: '2099-12-31' }), project('dps')], null, []);
    expect(mine).toMatchObject({ customerKey: 'internal', ongoing: true });
    expect(other.ongoing).toBe(false);
  });

  it('filters by status, health, margin, customer, engagement, manager and mine', () => {
    expect(ids({ status: 'open' })).toEqual(['dps', 'loy', 'clm']);
    expect(ids({ status: 'Completed' })).toEqual(['int']);
    expect(ids({ health: 'atrisk' })).toEqual(['loy', 'clm']);
    expect(ids({ margin: 'high' })).toEqual(['dps']);
    expect(ids({ margin: 'low' })).toEqual(['loy']);
    expect(ids({ margin: 'na' })).toEqual(['clm', 'int']);
    expect(ids({ customer: 'bright' })).toEqual(['clm']);
    expect(ids({ model: 'FixedPrice' })).toEqual(['clm']);
    expect(ids({ manager: 'meera' })).toEqual(['clm']);
    expect(ids({ mine: new Set(['loy']) })).toEqual(['loy']);
    expect(ids({ search: 'brightwave' })).toEqual(['clm']);
  });

  it('sorts and groups by customer, internal projects last', () => {
    const rows = buildRows(projects, finance, overdue);
    expect(sortRows(rows, 'end', 1)[0].id).toBe('loy');
    expect(sortRows(rows, 'margin', -1).map((row) => row.id).slice(0, 2)).toEqual(['dps', 'loy']);
    const groups = groupByCustomer(rows);
    expect(groups.map((group) => group.label)).toEqual(['Aster Retail', 'Brightwave', 'Internal projects']);
    expect(groups[0]).toMatchObject({ people: 8, lateMilestones: 3 });
  });

  it('bands margins and counts days left', () => {
    expect([marginBand(52), marginBand(25), marginBand(-5), marginBand(undefined)]).toEqual(['high', 'mid', 'low', 'na']);
    expect(daysLeft('2026-12-01', '2026-11-26')).toBe(5);
    expect(daysLeft('2026-11-20', '2026-11-26')).toBe(-6);
  });

  it('builds the download, with the money columns only for those who can see them', () => {
    const rows = buildRows(projects, finance, overdue);
    expect(csvRows(rows, false)[0]).toHaveLength(13);
    expect(csvRows(rows, true)[1].slice(-3)).toEqual([4.1, 4, 52]);
  });
});
