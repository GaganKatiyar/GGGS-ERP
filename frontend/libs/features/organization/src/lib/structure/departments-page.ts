import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiError } from '@gggs/core/http';
import { PermissionStore } from '@gggs/core/permissions';
import { DataTable, DataTableCell, type DataTableColumn, type DataTableQuery } from '@gggs/shared/data-table';
import { EmployeeSelect } from '@gggs/shared/employee-reference';
import type { OrgUnit, PagedResult } from '@gggs/shared/models';
import { OrgSelect, OrgStructureApi } from '@gggs/shared/org-reference';
import { FilterBar, localIsoDate, PageHeader, SidePanel, StatusBadge } from '@gggs/shared/ui';
import { codePart, suggestedFunctions } from './function-catalog';

/** A department or function as the list endpoint returns it. */
interface DepartmentItem extends OrgUnit {
  readonly parentDepartmentId?: string;
  readonly businessUnitId?: string;
  readonly headEmployeeId?: string;
  readonly costCenterId?: string;
  readonly locationId?: string;
  readonly effectiveFrom?: string;
  readonly effectiveTo?: string;
  /** The department has a default project; functions always book to their department's. */
  readonly hasDefaultProject?: boolean;
}

/** One table row: a department with its functions. */
export interface DepartmentRow {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly businessUnit: string;
  readonly businessUnitId: string | null;
  readonly roles: number;
  readonly isActive: boolean;
  /** For search, sorting and CSV export; the cell shows {@link functions} as chips. */
  readonly functionNames: string;
  readonly functions: readonly DepartmentItem[];
  readonly item: DepartmentItem;
  readonly actions: string;
}

/** A function line in the edit panel: an existing function, or a new one when `id` is null. */
interface FunctionLine {
  readonly key: number;
  readonly id: string | null;
  name: string;
  code: string;
  /** The code was filled in from the name and follows it until someone types their own. */
  autoCode: boolean;
  readonly isActive: boolean;
  /** Saved as: close it (active ones) or reopen it (closed ones). */
  toggle: boolean;
  readonly original: DepartmentItem | null;
}

interface DepartmentDraft {
  name: string;
  code: string;
  businessUnitId: string | null;
  headEmployeeId: string | null;
  costCenterId: string | null;
  locationId: string | null;
  effectiveFrom: string;
  hasDefaultProject: boolean;
}

const today = () => localIsoDate();

/**
 * Departments & functions (spec §10): one row per department with its functions beside it, and a
 * side panel that edits a department together with its functions. Organisations have tens of
 * departments, not thousands, so the whole list is read once and filtered, sorted and paged here.
 */
@Component({
  selector: 'gggs-departments-page',
  imports: [FormsModule, PageHeader, FilterBar, DataTable, DataTableCell, StatusBadge, SidePanel, OrgSelect, EmployeeSelect],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <gggs-page-header
      title="Departments & functions"
      subtitle="Two levels: a department sits in a business unit, and its functions are the teams inside it. Closing one ends it on a date and keeps its history."
    />

    <gggs-filter-bar
      placeholder="Search departments or functions"
      [active]="!!search() || unitFilter() !== '' || statusFilter() !== 'active'"
      [(search)]="search"
      (searchChange)="firstPage()"
      (cleared)="unitFilter.set(''); statusFilter.set('active'); firstPage()"
    >
      <select aria-label="Business unit" [ngModel]="unitFilter()" (ngModelChange)="unitFilter.set($event); firstPage()">
        <option value="">All</option>
        @for (unit of units(); track unit.id) {
          <option [value]="unit.id">{{ unit.name }}</option>
        }
      </select>
      <select aria-label="Status" [ngModel]="statusFilter()" (ngModelChange)="statusFilter.set($event); firstPage()">
        <option value="all">All</option>
        <option value="active">Active</option>
        <option value="inactive">Inactive</option>
      </select>
      @if (canManage) {
        <button type="button" class="btn btn--primary dp__new" (click)="openCreate()"><i class="pi pi-plus" aria-hidden="true"></i> New department</button>
      }
    </gggs-filter-bar>

    <gggs-data-table
      [result]="result()"
      [columns]="columns"
      [loading]="loading()"
      [fetchAll]="fetchAll"
      exportName="departments"
      emptyTitle="No departments"
      [emptyDescription]="canManage ? 'Add one with the New department button.' : undefined"
      (queryChange)="query.set($event)"
      (rowClick)="openEdit($event)"
    >
      <span tableToolbar class="muted">{{ filtered().length }} {{ filtered().length === 1 ? 'department' : 'departments' }} · {{ functionCount() }} functions</span>
      <ng-template gggsCell="name" let-row>
        <strong>{{ row.name }}</strong>
        <div class="muted dp__code">{{ row.code }}</div>
      </ng-template>
      <ng-template gggsCell="functionNames" let-row>
        <div class="dp__chips">
          @for (fn of shownFunctions(row); track fn.id) {
            <span class="dp__chip" [class.dp__chip--closed]="!fn.isActive" [attr.title]="fn.isActive ? null : 'Closed'"><b>{{ fn.code }}</b>{{ fn.name }}</span>
          } @empty {
            <span class="muted dp__none">No functions yet</span>
          }
          @if (canManage && row.isActive) {
            <button type="button" class="dp__add" [attr.aria-label]="'Add a function to ' + row.name" (click)="$event.stopPropagation(); openEdit(row, true)">+ Add</button>
          }
        </div>
      </ng-template>
      <ng-template gggsCell="isActive" let-row>
        <gggs-status-badge [status]="row.isActive ? 'Active' : 'Inactive'" />
      </ng-template>
      <ng-template gggsCell="actions" let-row>
        <button type="button" class="btn btn--link btn--sm" (click)="$event.stopPropagation(); openEdit(row)">{{ canManage ? 'Edit' : 'View' }}</button>
      </ng-template>
    </gggs-data-table>

    <gggs-side-panel
      [(visible)]="panelOpen"
      [title]="editing() ? 'Edit department' : 'New department'"
      [subtitle]="editing() ? editing()!.name + ' · ' + editing()!.code : 'A department sits in a business unit; its functions are the teams people are placed in.'"
      [saveLabel]="canManage ? (editing() ? 'Save changes' : 'Add department') : ''"
      [busy]="saving()"
      [error]="error()"
      (save)="save()"
    >
      @if (panelOpen()) {
        <div class="form-grid">
          <label class="field">
            <span class="field__label">Department name *</span>
            <input type="text" maxlength="200" [(ngModel)]="draft.name" [disabled]="!canManage" />
          </label>
          <label class="field">
            <span class="field__label">Code *</span>
            <input type="text" maxlength="32" [(ngModel)]="draft.code" [disabled]="!canManage" />
          </label>
          <label class="field">
            <span class="field__label">Business unit</span>
            <gggs-org-select kind="business-units" placeholder="Select" ariaLabel="Business unit" [(ngModel)]="draft.businessUnitId" [disabled]="!canManage" />
          </label>
          <label class="field">
            <span class="field__label">Head of department</span>
            <gggs-employee-select ariaLabel="Head of department" [(ngModel)]="draft.headEmployeeId" [disabled]="!canManage" />
          </label>
          <label class="field">
            <span class="field__label">Cost center</span>
            <gggs-org-select kind="cost-centers" placeholder="Select" ariaLabel="Cost center" [(ngModel)]="draft.costCenterId" [disabled]="!canManage" />
          </label>
          <label class="field">
            <span class="field__label">Location</span>
            <gggs-org-select kind="locations" placeholder="Select" ariaLabel="Location" [(ngModel)]="draft.locationId" [disabled]="!canManage" />
          </label>
          @if (!editing()) {
            <label class="field">
              <span class="field__label">Effective from</span>
              <input type="date" [(ngModel)]="draft.effectiveFrom" />
            </label>
          }
        </div>

        <section class="dp__project" aria-labelledby="dp-project">
          <h3 id="dp-project">Default project</h3>
          <label class="dp__check">
            <input type="checkbox" [(ngModel)]="draft.hasDefaultProject" [disabled]="!canManage" />
            <span>
              <strong>Give this department a default project</strong>
              <span class="muted">Where its people check in on meetings, admin, learning and bench time, from the day they join.</span>
            </span>
          </label>
          @if (draft.hasDefaultProject) {
            <p class="dp__note">
              <i class="pi pi-folder" aria-hidden="true"></i>
              <span><strong>Organization Support - {{ draft.name.trim() || 'the department' }}</strong>, run by the head of department, for everyone in the department and its functions. Starts with the shared tasks: Meetings, Administration, Learning and Bench.</span>
            </p>
          } @else if (editing()?.item?.hasDefaultProject) {
            <p class="dp__note dp__note--warn">Its default project closes on save. Check-ins already sent stay on it; from then on its people use Organization Support - General.</p>
          } @else {
            <p class="dp__note"><span>No project of its own: its people use <strong>Organization Support - General</strong>, the organisation's project.</span></p>
          }
        </section>

        <section class="dp__fns" aria-labelledby="dp-fns">
          <div class="dp__fns-head">
            <h3 id="dp-fns">Functions</h3>
            <span class="dp__count">{{ lines().length }}</span>
            @if (canManage) {
              <button type="button" class="btn btn--sm dp__fns-add" (click)="addLine()"><i class="pi pi-plus" aria-hidden="true"></i> Add function</button>
            }
          </div>
          @if (canManage && suggestions().length) {
            <div class="dp__chips">
              <span class="muted">Suggested:</span>
              @for (name of suggestions(); track name) {
                <button type="button" class="dp__add" (click)="addLine(name)">+ {{ name }}</button>
              }
            </div>
          }
          @for (line of lines(); track line.key) {
            <div class="dp__line" [class.dp__line--off]="!line.isActive || line.toggle">
              <input type="text" maxlength="200" placeholder="Function name" [attr.aria-label]="'Function name ' + ($index + 1)" [disabled]="!canManage" [(ngModel)]="line.name" (ngModelChange)="nameLine(line)" />
              <input type="text" maxlength="32" class="dp__line-code" placeholder="Code" [attr.aria-label]="'Function code ' + ($index + 1)" [disabled]="!canManage" [(ngModel)]="line.code" (ngModelChange)="line.autoCode = false" />
              @if (!line.id) {
                <span class="dp__state">New</span>
                @if (canManage) {
                  <button type="button" class="btn btn--link btn--sm" (click)="removeLine(line)">Remove</button>
                }
              } @else if (line.isActive) {
                <span class="dp__state">{{ line.toggle ? 'Closes on save' : 'Active' }}</span>
                @if (canManage) {
                  <button type="button" class="btn btn--link btn--sm" (click)="line.toggle = !line.toggle">{{ line.toggle ? 'Keep' : 'Close' }}</button>
                }
              } @else {
                <span class="dp__state">{{ line.toggle ? 'Reopens on save' : 'Closed' }}</span>
                @if (canManage) {
                  <button type="button" class="btn btn--link btn--sm" (click)="line.toggle = !line.toggle">{{ line.toggle ? 'Keep closed' : 'Reopen' }}</button>
                }
              }
            </div>
          } @empty {
            <p class="muted dp__none">No functions yet. People are then placed on the department itself.</p>
          }
        </section>

        @if (canManage && editing(); as row) {
          <div class="toolbar dp__status">
            @if (row.isActive) {
              <label class="field">
                <span class="field__label">Close department on</span>
                <input type="date" [ngModel]="closeDate()" (ngModelChange)="closeDate.set($event)" />
              </label>
              <button type="button" class="btn btn--danger" [disabled]="saving() || !closeDate()" (click)="closeDepartment(row)">Close department</button>
            } @else {
              <button type="button" class="btn" [disabled]="saving()" (click)="reactivate(row)">Reactivate department</button>
            }
          </div>
        }
      }
    </gggs-side-panel>
  `,
  styles: `
    .dp__new { order: 1; margin-inline-start: auto; }
    .dp__code { font-size: var(--gggs-font-size-xs); font-family: var(--gggs-font-mono, ui-monospace, monospace); }
    .dp__chips { display: flex; flex-wrap: wrap; gap: 6px; align-items: center; }
    .dp__chip {
      display: inline-flex; gap: 6px; align-items: center; padding: 2px 8px;
      border: 1px solid var(--gggs-color-border); border-radius: var(--gggs-radius-sm, 6px);
      background: var(--gggs-color-surface-sunken); font-size: var(--gggs-font-size-sm); white-space: nowrap;
    }
    .dp__chip b { font: 600 var(--gggs-font-size-xs) var(--gggs-font-mono, ui-monospace, monospace); color: var(--gggs-color-text-muted); }
    .dp__chip--closed { color: var(--gggs-color-text-muted); text-decoration: line-through; border-style: dashed; }
    .dp__add {
      padding: 2px 8px; border: 1px dashed var(--gggs-color-border-strong); border-radius: var(--gggs-radius-sm, 6px);
      background: transparent; color: var(--gggs-color-primary); font: inherit; font-size: var(--gggs-font-size-sm); cursor: pointer;
    }
    .dp__add:hover { border-color: var(--gggs-color-primary); background: var(--gggs-color-primary-subtle); }
    .dp__none { font-size: var(--gggs-font-size-sm); font-style: italic; margin: 0; }
    .dp__fns { display: grid; gap: var(--gggs-space-2); padding-block-start: var(--gggs-space-3); border-block-start: 1px solid var(--gggs-color-border); }
    .dp__fns-head { display: flex; gap: var(--gggs-space-2); align-items: center; }
    .dp__fns-head h3 { margin: 0; font-size: var(--gggs-font-size-md); }
    .dp__fns-add { margin-inline-start: auto; }
    .dp__count { padding: 0 8px; border-radius: 999px; background: var(--gggs-color-surface-sunken); font-size: var(--gggs-font-size-xs); }
    .dp__line { display: grid; grid-template-columns: minmax(0, 1fr) 7rem 6.5rem auto; gap: var(--gggs-space-2); align-items: center; }
    .dp__line--off input { color: var(--gggs-color-text-muted); text-decoration: line-through; }
    .dp__line-code { font-family: var(--gggs-font-mono, ui-monospace, monospace); }
    .dp__state { font-size: var(--gggs-font-size-xs); color: var(--gggs-color-text-muted); }
    .dp__project { display: grid; gap: var(--gggs-space-2); padding-block-start: var(--gggs-space-3); border-block-start: 1px solid var(--gggs-color-border); }
    .dp__project h3 { margin: 0; font-size: var(--gggs-font-size-md); }
    .dp__check { display: flex; gap: var(--gggs-space-2); align-items: flex-start; cursor: pointer; }
    .dp__check input { margin-block-start: 3px; }
    .dp__check > span { display: grid; gap: 2px; }
    .dp__check .muted { font-size: var(--gggs-font-size-sm); }
    .dp__note { display: flex; gap: var(--gggs-space-2); margin: 0; padding: var(--gggs-space-2) var(--gggs-space-3); border: 1px solid var(--gggs-color-border); border-radius: var(--gggs-radius-md, 8px); background: var(--gggs-color-surface-sunken); font-size: var(--gggs-font-size-sm); }
    .dp__note .pi { margin-block-start: 3px; color: var(--gggs-color-text-muted); }
    .dp__note--warn { border-color: var(--gggs-color-warning, #b45309); background: var(--gggs-color-warning-subtle, #fff7e0); }
    .dp__status { padding-block-start: var(--gggs-space-3); border-block-start: 1px solid var(--gggs-color-border); align-items: flex-end; }
  `,
})
export class DepartmentsPage {
  private readonly api = inject(OrgStructureApi);

  protected readonly canManage = inject(PermissionStore).hasAny(['org.department.manage']);

  protected readonly columns: readonly DataTableColumn<DepartmentRow>[] = [
    { field: 'name', header: 'Department', sortable: true, width: '16rem' },
    { field: 'code', header: 'Code', sortable: true, hidden: true },
    { field: 'functionNames', header: 'Functions' },
    { field: 'businessUnit', header: 'Business unit', sortable: true, width: '10rem' },
    { field: 'roles', header: 'Roles', sortable: true, format: 'number', width: '6rem' },
    { field: 'isActive', header: 'Status', sortable: true, width: '7rem' },
    { field: 'actions', header: 'Actions', align: 'right', width: '6rem' },
  ];

  protected readonly loading = signal(true);
  private readonly items = signal<readonly DepartmentItem[]>([]);
  protected readonly units = signal<readonly OrgUnit[]>([]);
  private readonly roleCounts = signal<ReadonlyMap<string, number>>(new Map());

  protected readonly search = signal('');
  protected readonly unitFilter = signal('');
  protected readonly statusFilter = signal<'all' | 'active' | 'inactive'>('active');
  protected readonly query = signal<DataTableQuery>({ page: 1, pageSize: 100 });

  protected readonly rows = computed<readonly DepartmentRow[]>(() => {
    const units = new Map(this.units().map((unit) => [unit.id, unit.name]));
    const all = this.items();
    const byParent = new Map<string, DepartmentItem[]>();
    for (const item of all) {
      if (item.parentDepartmentId) {
        byParent.set(item.parentDepartmentId, [...(byParent.get(item.parentDepartmentId) ?? []), item]);
      }
    }

    return all
      .filter((item) => !item.parentDepartmentId)
      .map((item) => {
        const functions = (byParent.get(item.id) ?? []).sort((a, b) => Number(b.isActive) - Number(a.isActive) || a.name.localeCompare(b.name));
        return {
          id: item.id,
          code: item.code,
          name: item.name,
          businessUnit: item.businessUnitId ? (units.get(item.businessUnitId) ?? '') : '',
          businessUnitId: item.businessUnitId ?? null,
          roles: this.roleCounts().get(item.id) ?? 0,
          isActive: item.isActive,
          functionNames: functions.map((fn) => `${fn.code} ${fn.name}${fn.isActive ? '' : ' (closed)'}`).join(', '),
          functions,
          item,
          actions: '',
        };
      });
  });

  protected readonly filtered = computed(() => {
    const term = this.search().trim().toLowerCase();
    const unit = this.unitFilter();
    const status = this.statusFilter();
    return this.rows().filter(
      (row) =>
        (!unit || row.businessUnitId === unit) &&
        (status === 'all' || row.isActive === (status === 'active')) &&
        (!term || `${row.name} ${row.code} ${row.functionNames}`.toLowerCase().includes(term)),
    );
  });

  protected readonly functionCount = computed(() => this.filtered().reduce((sum, row) => sum + row.functions.filter((fn) => fn.isActive).length, 0));

  /** The rows sorted and cut to the page the table asked for. */
  protected readonly result = computed<PagedResult<DepartmentRow>>(() => {
    const { page, pageSize, sort } = this.query();
    const rows = [...this.filtered()];
    if (sort) {
      const field = (sort.startsWith('-') ? sort.slice(1) : sort) as keyof DepartmentRow;
      const direction = sort.startsWith('-') ? -1 : 1;
      rows.sort((a, b) => {
        const left = a[field];
        const right = b[field];
        const order = typeof left === 'number' && typeof right === 'number' ? left - right : String(left).localeCompare(String(right));
        return order * direction;
      });
    }
    const start = (page - 1) * pageSize;
    return { items: rows.slice(start, start + pageSize), page, pageSize, totalCount: rows.length, hasNextPage: start + pageSize < rows.length };
  });

  /** Export writes every filtered department, not just the page on screen. */
  protected readonly fetchAll = async () => this.filtered();

  // ----- Edit panel ----------------------------------------------------------------------------

  protected readonly panelOpen = signal(false);
  protected readonly editing = signal<DepartmentRow | null>(null);
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly closeDate = signal('');
  protected draft: DepartmentDraft = DepartmentsPage.emptyDraft();
  protected readonly lines = signal<FunctionLine[]>([]);
  private nextKey = 0;

  /** Catalog functions for this department's name that it does not have yet. */
  protected readonly suggestions = computed(() => {
    const taken = new Set(this.lines().map((line) => line.name.trim().toLowerCase()));
    return suggestedFunctions(this.editing()?.name ?? '').filter((name) => !taken.has(name.toLowerCase()));
  });

  constructor() {
    void this.load();
  }

  /** With the Active filter on, closed functions are hidden too. */
  protected shownFunctions(row: DepartmentRow): readonly DepartmentItem[] {
    return this.statusFilter() === 'active' ? row.functions.filter((fn) => fn.isActive) : row.functions;
  }

  protected firstPage(): void {
    this.query.set({ ...this.query(), page: 1 });
  }

  protected openCreate(): void {
    this.editing.set(null);
    this.draft = { ...DepartmentsPage.emptyDraft(), businessUnitId: this.unitFilter() || null };
    this.lines.set([]);
    this.error.set(null);
    this.panelOpen.set(true);
  }

  protected openEdit(row: DepartmentRow, addFunction = false): void {
    const item = row.item;
    this.editing.set(row);
    this.closeDate.set('');
    this.draft = {
      name: item.name,
      code: item.code,
      businessUnitId: item.businessUnitId ?? null,
      headEmployeeId: item.headEmployeeId ?? null,
      costCenterId: item.costCenterId ?? null,
      locationId: item.locationId ?? null,
      effectiveFrom: item.effectiveFrom ?? today(),
      hasDefaultProject: item.hasDefaultProject ?? true,
    };
    this.lines.set(
      row.functions.map((fn) => ({ key: this.nextKey++, id: fn.id, name: fn.name, code: fn.code, autoCode: false, isActive: fn.isActive, toggle: false, original: fn })),
    );
    if (addFunction) {
      this.addLine();
    }
    this.error.set(null);
    this.panelOpen.set(true);
  }

  protected addLine(name = ''): void {
    const line: FunctionLine = { key: this.nextKey++, id: null, name, code: '', autoCode: true, isActive: true, toggle: false, original: null };
    this.nameLine(line);
    this.lines.set([...this.lines(), line]);
  }

  protected removeLine(line: FunctionLine): void {
    this.lines.set(this.lines().filter((entry) => entry !== line));
  }

  /** A new function's code follows its name until someone types a code of their own. */
  protected nameLine(line: FunctionLine): void {
    if (line.autoCode) {
      line.code = line.name.trim() ? codePart(line.name) : '';
    }
    this.lines.set([...this.lines()]);
  }

  protected async save(): Promise<void> {
    const draft = this.draft;
    const code = draft.code.trim().toUpperCase();
    if (!draft.name.trim() || !code) {
      this.error.set('Give the department a name and a code.');
      return;
    }
    const lines = this.lines().filter((line) => line.id || line.name.trim());
    if (lines.some((line) => !line.name.trim() || !line.code.trim())) {
      this.error.set('Give every function a name and a code.');
      return;
    }
    const codes = lines.map((line) => line.code.trim().toUpperCase());
    if (new Set(codes).size !== codes.length) {
      this.error.set('Two functions have the same code.');
      return;
    }

    await this.run(async () => {
      const editing = this.editing();
      const body = {
        code,
        name: draft.name.trim(),
        parentDepartmentId: null,
        businessUnitId: draft.businessUnitId,
        headEmployeeId: draft.headEmployeeId,
        costCenterId: draft.costCenterId,
        locationId: draft.locationId,
        effectiveFrom: editing ? null : draft.effectiveFrom || null,
        hasDefaultProject: draft.hasDefaultProject,
      };
      let id: string;
      if (editing) {
        id = editing.id;
        await this.api.update('departments', id, body);
      } else {
        id = await this.api.create('departments', body);
      }

      for (const line of lines) {
        const name = line.name.trim();
        const lineCode = line.code.trim().toUpperCase();
        const fn = line.original;
        if (!fn) {
          await this.api.create('departments', {
            code: lineCode,
            name,
            parentDepartmentId: id,
            businessUnitId: draft.businessUnitId,
            headEmployeeId: null,
            costCenterId: draft.costCenterId,
            locationId: draft.locationId,
            effectiveFrom: null,
          });
          continue;
        }
        if (fn.isActive && line.toggle) {
          await this.api.close('departments', fn.id, today());
          continue;
        }
        if (!fn.isActive && line.toggle) {
          await this.api.setActive('departments', fn.id, true);
        }
        if (name !== fn.name || lineCode !== fn.code) {
          await this.api.update('departments', fn.id, {
            code: lineCode,
            name,
            parentDepartmentId: id,
            businessUnitId: draft.businessUnitId,
            headEmployeeId: fn.headEmployeeId ?? null,
            costCenterId: fn.costCenterId ?? null,
            locationId: fn.locationId ?? null,
            effectiveFrom: null,
          });
        }
      }
    });
  }

  protected async closeDepartment(row: DepartmentRow): Promise<void> {
    await this.run(() => this.api.close('departments', row.id, this.closeDate()));
  }

  protected async reactivate(row: DepartmentRow): Promise<void> {
    await this.run(() => this.api.setActive('departments', row.id, true));
  }

  private async run(action: () => Promise<void>): Promise<void> {
    this.saving.set(true);
    this.error.set(null);
    try {
      await action();
      this.panelOpen.set(false);
    } catch (error) {
      this.error.set(error instanceof ApiError ? error.message : 'That did not save. Try again.');
    } finally {
      // Part of a save may have gone through before a later step failed; show what is there now.
      await this.load();
      this.saving.set(false);
    }
  }

  private async load(): Promise<void> {
    try {
      const [items, units, roles] = await Promise.all([this.readAll(), this.api.active('business-units'), this.api.active('roles')]);
      const counts = new Map<string, number>();
      for (const role of roles) {
        const departmentId = role['departmentId'];
        if (typeof departmentId === 'string') {
          counts.set(departmentId, (counts.get(departmentId) ?? 0) + 1);
        }
      }
      this.items.set(items);
      this.units.set(units);
      this.roleCounts.set(counts);
    } finally {
      this.loading.set(false);
    }
  }

  /** Every department and function, open and closed, 200 at a time (the server's page limit). */
  private async readAll(): Promise<readonly DepartmentItem[]> {
    const rows: DepartmentItem[] = [];
    for (let page = 1; page <= 20; page++) {
      const result = await this.api.list<DepartmentItem>('departments', { page, pageSize: 200, sort: 'name' });
      rows.push(...result.items);
      if (result.items.length < 200 || result.hasNextPage === false) {
        break;
      }
    }
    return rows;
  }

  private static emptyDraft(): DepartmentDraft {
    return { name: '', code: '', businessUnitId: null, headEmployeeId: null, costCenterId: null, locationId: null, effectiveFrom: today(), hasDefaultProject: true };
  }
}
