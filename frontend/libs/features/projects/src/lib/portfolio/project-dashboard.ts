import type { DeliveryProjectRow, HealthRating, Milestone, ProjectItem, ProjectStage, ProjectStatus } from '@gggs/shared/models';

export type HealthFilter = '' | 'atrisk' | HealthRating;
export type MarginFilter = '' | 'high' | 'mid' | 'low' | 'na';
export type StatusFilter = 'open' | 'all' | ProjectStatus;
export type SortKey = 'name' | 'end' | 'progress' | 'margin';

/** One project on the dashboard: the project list's facts joined with its staffing and margin, when those can be seen. */
export interface DashboardRow {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly customerKey: string;
  readonly customerName: string;
  readonly managerId?: string;
  readonly managerName?: string;
  readonly billingType: string;
  readonly status: ProjectStatus;
  readonly stage: ProjectStage;
  readonly health: HealthRating;
  readonly progress: number;
  readonly startDate: string;
  readonly endDate: string;
  readonly people: number;
  /** Allocated and billed FTE and margin come from project financials; absent without access. */
  readonly allocatedFte?: number;
  readonly billedFte?: number;
  readonly margin?: number;
  readonly lateMilestones: number;
  /** The department's default project: it runs until someone closes it, so it has no end to count down to. */
  readonly ongoing: boolean;
}

export interface DashboardFilter {
  readonly search: string;
  readonly customer: string;
  readonly model: string;
  readonly manager: string;
  readonly stage: ProjectStage | '';
  readonly health: HealthFilter;
  readonly margin: MarginFilter;
  readonly status: StatusFilter;
  /** Projects the user works on, when "Only mine" is on. */
  readonly mine: ReadonlySet<string> | null;
}

export interface CustomerGroup {
  readonly key: string;
  readonly label: string;
  readonly rows: readonly DashboardRow[];
  readonly people: number;
  readonly lateMilestones: number;
}

const OPEN: readonly ProjectStatus[] = ['Active', 'OnHold'];

export function buildRows(projects: readonly ProjectItem[], finance: readonly DeliveryProjectRow[] | null, overdue: readonly Milestone[]): readonly DashboardRow[] {
  const money = new Map((finance ?? []).map((row) => [row.projectId, row]));
  const late = new Map<string, number>();
  for (const milestone of overdue) {
    late.set(milestone.projectId, (late.get(milestone.projectId) ?? 0) + 1);
  }

  return projects.map((project) => {
    const facts = money.get(project.id);
    return {
      id: project.id,
      code: project.code,
      name: project.name,
      customerKey: project.clientId ?? 'internal',
      customerName: project.clientName ?? 'Internal projects',
      managerId: project.projectManagerEmployeeId,
      managerName: project.projectManagerName,
      billingType: project.billingType,
      status: project.status,
      stage: project.stage,
      health: project.healthStatus,
      progress: project.progressPercent,
      startDate: project.startDate,
      endDate: project.endDate,
      people: facts?.people ?? project.teamSize,
      allocatedFte: facts?.allocatedFte,
      billedFte: facts?.billedFte,
      margin: facts?.marginPercent ?? undefined,
      lateMilestones: late.get(project.id) ?? 0,
      ongoing: project.type === 'DepartmentDefault',
    };
  });
}

export function marginBand(margin: number | undefined): Exclude<MarginFilter, ''> {
  return margin === undefined || margin === null ? 'na' : margin >= 40 ? 'high' : margin >= 20 ? 'mid' : 'low';
}

export function filterRows(rows: readonly DashboardRow[], filter: DashboardFilter): readonly DashboardRow[] {
  const term = filter.search.trim().toLowerCase();
  return rows.filter(
    (row) =>
      (filter.status === 'all' || (filter.status === 'open' ? OPEN.includes(row.status) : row.status === filter.status)) &&
      (!filter.customer || row.customerKey === filter.customer) &&
      (!filter.model || row.billingType === filter.model) &&
      (!filter.manager || row.managerId === filter.manager) &&
      (!filter.stage || row.stage === filter.stage) &&
      (!filter.health || (filter.health === 'atrisk' ? row.health === 'Red' || row.health === 'Amber' : row.health === filter.health)) &&
      (!filter.margin || marginBand(row.margin) === filter.margin) &&
      (!filter.mine || filter.mine.has(row.id)) &&
      (!term || `${row.name} ${row.code} ${row.customerName}`.toLowerCase().includes(term)),
  );
}

export function sortRows(rows: readonly DashboardRow[], key: SortKey, direction: 1 | -1): readonly DashboardRow[] {
  const value = (row: DashboardRow): number => (key === 'end' ? Date.parse(row.endDate) : key === 'progress' ? row.progress : (row.margin ?? -Infinity));
  return [...rows].sort((first, second) => (key === 'name' ? first.name.localeCompare(second.name) : value(first) - value(second) || first.name.localeCompare(second.name)) * direction);
}

/** Rows under their customer, customers in name order, internal projects last; rows keep their order. */
export function groupByCustomer(rows: readonly DashboardRow[]): readonly CustomerGroup[] {
  const groups = new Map<string, DashboardRow[]>();
  for (const row of rows) {
    groups.set(row.customerKey, [...(groups.get(row.customerKey) ?? []), row]);
  }
  return [...groups]
    .map(([key, members]) => ({
      key,
      label: members[0].customerName,
      rows: members,
      people: members.reduce((sum, row) => sum + row.people, 0),
      lateMilestones: members.reduce((sum, row) => sum + row.lateMilestones, 0),
    }))
    .sort((first, second) => (first.key === 'internal' ? 1 : second.key === 'internal' ? -1 : first.label.localeCompare(second.label)));
}

/** Whole days from today to the end date; negative once it has passed. */
export function daysLeft(endDate: string, today: string): number {
  const at = (iso: string) => {
    const [year, month, day] = iso.slice(0, 10).split('-').map(Number);
    return Date.UTC(year, month - 1, day);
  };
  return Math.round((at(endDate) - at(today)) / 86_400_000);
}

export function fte(value: number): string {
  return `${Math.round(value * 100) / 100}`;
}

/** The download: what the table shows, one row per project. */
export function csvRows(rows: readonly DashboardRow[], withFinance: boolean): readonly (readonly (string | number)[])[] {
  const header = ['Project code', 'Project', 'Customer', 'Manager', 'Engagement', 'Stage', 'Status', 'Health', 'Progress %', 'Milestones late', 'Start', 'End', 'People'];
  return [
    withFinance ? [...header, 'Allocated FTE', 'Billed FTE', 'Margin %'] : header,
    ...rows.map((row) => {
      const base = [
        row.code,
        row.name,
        row.customerName,
        row.managerName ?? '',
        row.billingType,
        row.stage,
        row.status,
        row.health,
        Math.round(row.progress),
        row.lateMilestones,
        row.startDate.slice(0, 10),
        row.endDate.slice(0, 10),
        row.people,
      ];
      return withFinance ? [...base, row.allocatedFte ?? '', row.billedFte ?? '', row.margin === undefined ? '' : Math.round(row.margin)] : base;
    }),
  ];
}
