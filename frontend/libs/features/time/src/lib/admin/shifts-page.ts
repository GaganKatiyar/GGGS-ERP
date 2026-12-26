import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ApiError } from '@gggs/core/http';
import { HasPermissionDirective, PermissionStore } from '@gggs/core/permissions';
import { EmployeeSelect } from '@gggs/shared/employee-reference';
import type { RosterRow, ScheduledDay, ShiftAssignment, ShiftSwap, Weekday, WorkShift } from '@gggs/shared/models';
import { WEEKDAYS, inputTime } from '@gggs/shared/models';
import { OrgSelect } from '@gggs/shared/org-reference';
import { ShiftsApi, addDays, todayIso } from '@gggs/shared/time';
import { clockTime, EmptyState, FormDialog, PageHeader, Skeleton, StatusBadge, Tabs, timeRange, type TabItem } from '@gggs/shared/ui';

/**
 * Shifts and rosters (spec §19): the working patterns, who works which, a week's roster with
 * one-day changes, and the swaps people have asked for.
 */
@Component({
  selector: 'gggs-shifts-page',
  imports: [DatePipe, ReactiveFormsModule, RouterLink, HasPermissionDirective, PageHeader, Tabs, Skeleton, EmptyState, StatusBadge, FormDialog, OrgSelect, EmployeeSelect],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <gggs-page-header title="Shifts & roster" subtitle="Working patterns, who works which, and day-by-day changes." />

    <!-- The back link sits on the tab row so the page doesn't spend a row on it. -->
    <div class="shifts__top">
      <gggs-tabs [tabs]="tabs" [(selected)]="tab" (selectedChange)="onTab()" />
      <a class="btn btn--sm" routerLink="..">Back to attendance</a>
    </div>

    <div class="shifts__body">
      @switch (tab()) {
        @case ('shifts') {
          <section class="panel stack">
            <div class="toolbar">
              <p class="muted shifts__hint">
                @if (defaultShift(); as fallback) {
                  Everyone without a shift of their own works <strong>{{ fallback.name }}</strong> ({{ timeRange(fallback.startTime, fallback.endTime) }}). Give people another shift on the Assignments tab.
                } @else {
                  No shift yet: Nuts and Bolts assumes 09:00–18:00, weekends off. The first shift you add becomes everyone's default.
                }
              </p>
              <button type="button" class="btn btn--primary btn--sm" *gggsHasPermission="'attendance.shift.manage'" (click)="openShift(null)">Add shift</button>
            </div>
            @if (shifts().length === 0) {
              <gggs-empty-state icon="pi pi-clock" title="No shifts yet" />
            } @else {
              <table class="table grid">
                <thead>
                  <tr>
                    <th scope="col">Shift</th>
                    <th scope="col">Hours</th>
                    <th scope="col">Break</th>
                    <th scope="col">Grace</th>
                    <th scope="col">Half / full day</th>
                    <th scope="col">Days off</th>
                    <th scope="col">Punches</th>
                    <th scope="col" class="shifts__number">People</th>
                    <th scope="col">Status</th>
                    <th scope="col"><span class="grid__hidden">Actions</span></th>
                  </tr>
                </thead>
                <tbody>
                  @for (shift of shifts(); track shift.id) {
                    <tr>
                      <td><strong>{{ shift.name }}</strong> <span class="muted">{{ shift.code }}</span> @if (shift.isDefault) { <span class="shifts__default">default</span> }</td>
                      <td>{{ timeRange(shift.startTime, shift.endTime) }}</td>
                      <td>{{ shift.breakMinutes }}m</td>
                      <td>{{ shift.graceMinutes }}m</td>
                      <td>{{ shift.halfDayMinutes / 60 }}h / {{ shift.fullDayMinutes / 60 }}h</td>
                      <td>{{ shortDays(shift.weeklyOff) }}</td>
                      <td>{{ shift.requiresPunchOut ? 'In and out' : 'In only' }}</td>
                      <td class="shifts__number">{{ shift.people }}</td>
                      <td><gggs-status-badge [status]="shift.isActive ? 'Active' : 'Inactive'" /></td>
                      <td class="grid__actions" *gggsHasPermission="'attendance.shift.manage'">
                        <button type="button" class="btn btn--link btn--sm" (click)="openShift(shift)">Edit</button>
                        @if (!shift.isDefault && shift.isActive) {
                          <button type="button" class="btn btn--link btn--sm" (click)="makeDefault(shift)">Make default</button>
                        }
                        @if (!shift.isDefault) {
                          <button type="button" class="btn btn--link btn--sm" (click)="toggleShift(shift)">{{ shift.isActive ? 'Retire' : 'Restore' }}</button>
                        }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            }
          </section>
        }
        @case ('assignments') {
          <section class="panel toolbar roster__filters">
            <label class="field roster__department">
              <span class="field__label">Shift</span>
              <select [value]="assignmentFilter()" (change)="assignmentFilter.set($any($event.target).value)">
                <option value="">All shifts</option>
                @for (shift of shifts(); track shift.id) {
                  <option [value]="shift.id" [selected]="shift.id === assignmentFilter()">{{ shift.name }}</option>
                }
              </select>
            </label>
            <button type="button" class="btn btn--primary" *gggsHasPermission="'attendance.roster.manage'" (click)="openAssign()">Assign shift</button>
          </section>
          @if (loadingAssignments()) {
            <gggs-skeleton [lines]="5" />
          } @else if (filteredAssignments().length === 0) {
            <gggs-empty-state
              icon="pi pi-users"
              [title]="assignmentFilter() ? 'Nobody has this shift as their own' : 'Everyone works the default shift'"
              [description]="emptyAssignmentsHint()"
            />
          } @else {
            <section class="panel">
              <table class="table grid">
                <thead>
                  <tr>
                    <th scope="col">Employee</th>
                    <th scope="col">Shift</th>
                    <th scope="col">From</th>
                    <th scope="col">Until</th>
                    <th scope="col"><span class="grid__hidden">Actions</span></th>
                  </tr>
                </thead>
                <tbody>
                  @for (row of filteredAssignments(); track row.id) {
                    <tr>
                      <td>{{ row.employeeName ?? 'Former employee' }}</td>
                      <td>{{ row.shiftName }}</td>
                      <td>{{ row.effectiveFrom | date: 'd MMM y' }}</td>
                      <td>{{ row.effectiveTo ? (row.effectiveTo | date: 'd MMM y') : 'Ongoing' }}</td>
                      <td class="grid__actions">
                        @if (canRoster) {
                          <button type="button" class="btn btn--link btn--sm" (click)="openEnd(row)">Back to default</button>
                        }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            </section>
          }
        }
        @case ('roster') {
          <section class="panel toolbar roster__filters">
            <label class="field">
              <span class="field__label">Week of</span>
              <input type="date" [value]="weekStart()" (change)="setWeek($event)" />
            </label>
            <label class="field roster__department">
              <span class="field__label">Department</span>
              <gggs-org-select kind="departments" placeholder="All departments" ariaLabel="Department" [formControl]="department" />
            </label>
            <button type="button" class="btn btn--primary" *gggsHasPermission="'attendance.roster.manage'" (click)="openAssign()">Assign shift</button>
          </section>
          @if (loadingRoster()) {
            <gggs-skeleton [lines]="6" />
          } @else {
            <section class="panel roster__scroll">
              <table class="table grid roster">
                <thead>
                  <tr>
                    <th scope="col">Employee</th>
                    @for (day of weekDays(); track day) {
                      <th scope="col">{{ day | date: 'EEE d' }}</th>
                    }
                  </tr>
                </thead>
                <tbody>
                  @for (row of roster(); track row.employeeId) {
                    <tr>
                      <th scope="row">{{ row.employeeName }} <span class="muted">{{ row.employeeCode }}</span></th>
                      @for (day of row.days; track day.date) {
                        <td>
                          <button type="button" class="roster__cell" [class.roster__cell--off]="day.isWeeklyOff" [disabled]="!canRoster" (click)="openOverride(row, day)">
                            {{ day.isWeeklyOff ? 'Off' : day.shiftName }}
                            @if (!day.isWeeklyOff) {
                              <span class="muted">{{ timeRange(day.start, day.end) }}</span>
                            }
                          </button>
                        </td>
                      }
                    </tr>
                  }
                </tbody>
              </table>
            </section>
          }
        }
        @case ('swaps') {
          <section class="panel">
            @if (swaps().length === 0) {
              <gggs-empty-state icon="pi pi-arrow-right-arrow-left" title="No swap requests" />
            } @else {
              <table class="table grid">
                <thead>
                  <tr>
                    <th scope="col">Day</th>
                    <th scope="col">Between</th>
                    <th scope="col">Reason</th>
                    <th scope="col">Status</th>
                  </tr>
                </thead>
                <tbody>
                  @for (swap of swaps(); track swap.id) {
                    <tr>
                      <td>{{ swap.date | date: 'EEE d MMM' }}</td>
                      <td>{{ swap.requesterName }} ⇄ {{ swap.counterpartName }}</td>
                      <td>{{ swap.reason ?? '' }}</td>
                      <td><gggs-status-badge [status]="swap.status" /></td>
                    </tr>
                  }
                </tbody>
              </table>
            }
          </section>
        }
      }
      @if (error()) {
        <p class="alert alert--danger" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i><span>{{ error() }}</span></p>
      }
      @if (message()) {
        <p class="shifts__message" role="status">{{ message() }}</p>
      }
    </div>

    <gggs-form-dialog [(visible)]="shiftOpen" [title]="editing() ? 'Edit shift' : 'Add shift'" [busy]="busy()" [error]="dialogError()" (save)="saveShift()">
      <div class="form-grid">
        <label class="field">
          <span class="field__label">Code *</span>
          <input type="text" maxlength="32" [disabled]="!!editing()" [value]="draft().code" (input)="patch('code', $any($event.target).value)" />
        </label>
        <label class="field">
          <span class="field__label">Name *</span>
          <input type="text" maxlength="100" [value]="draft().name" (input)="patch('name', $any($event.target).value)" />
        </label>
        <label class="field">
          <span class="field__label">Starts *</span>
          <input type="time" [value]="draft().startTime" (input)="patch('startTime', $any($event.target).value)" />
        </label>
        <label class="field">
          <span class="field__label">Ends * <span class="muted">(earlier than the start: next day)</span></span>
          <input type="time" [value]="draft().endTime" (input)="patch('endTime', $any($event.target).value)" />
        </label>
        <label class="field">
          <span class="field__label">Break (minutes)</span>
          <input type="number" min="0" [value]="draft().breakMinutes" (input)="patch('breakMinutes', +$any($event.target).value)" />
        </label>
        <label class="field">
          <span class="field__label">Grace for lateness (minutes)</span>
          <input type="number" min="0" max="240" [value]="draft().graceMinutes" (input)="patch('graceMinutes', +$any($event.target).value)" />
        </label>
        <label class="field">
          <span class="field__label">Half day after (hours)</span>
          <input type="number" min="0.5" step="0.5" [value]="draft().halfDayMinutes / 60" (input)="patch('halfDayMinutes', +$any($event.target).value * 60)" />
        </label>
        <label class="field">
          <span class="field__label">Full day after (hours)</span>
          <input type="number" min="1" step="0.5" [value]="draft().fullDayMinutes / 60" (input)="patch('fullDayMinutes', +$any($event.target).value * 60)" />
        </label>
        <fieldset class="weekdays form-grid__full">
          <legend>Days off</legend>
          @for (day of weekdays; track day) {
            <label class="weekdays__day"><input type="checkbox" [checked]="draft().weeklyOff.includes(day)" (change)="toggleDay(day)" /> {{ day.slice(0, 3) }}</label>
          }
        </fieldset>
        <div class="form-grid__full">
          <label class="shifts__check">
            <input type="checkbox" [checked]="draft().requiresPunchOut" (change)="setPunchOut($any($event.target).checked)" aria-describedby="shift-punch-out-hint" />
            Punch out required
          </label>
          <p class="field__hint" id="shift-punch-out-hint">
            {{ draft().requiresPunchOut
              ? 'A working day with only a punch in shows as a missing punch until it is corrected.'
              : 'Punching in counts as a full day, and lateness still counts. A punch out, if made, is still judged. A punch in on a weekly off or holiday counts as work on a day off.' }}
            Saving re-checks this month's recorded days for everyone on the shift; earlier months stay as recorded.
          </p>
        </div>
      </div>
    </gggs-form-dialog>

    <gggs-form-dialog [(visible)]="assignOpen" title="Assign a shift" saveLabel="Assign" [busy]="busy()" [error]="dialogError()" (save)="assign()">
      <div class="form-grid">
        <label class="field form-grid__full">
          <span class="field__label">Shift *</span>
          <select [value]="assignShift()" (change)="assignShift.set($any($event.target).value)">
            @for (shift of activeShifts(); track shift.id) {
              <option [value]="shift.id" [selected]="shift.id === assignShift()">{{ shift.name }} ({{ timeRange(shift.startTime, shift.endTime) }})</option>
            }
          </select>
        </label>
        <fieldset class="weekdays form-grid__full">
          <legend>Who</legend>
          @for (option of assignTargets; track option.key) {
            <label class="weekdays__day">
              <input type="radio" name="assignWho" [value]="option.key" [checked]="assignWho() === option.key" (change)="assignWho.set(option.key)" /> {{ option.label }}
            </label>
          }
        </fieldset>
        @if (assignWho() === 'person') {
          <label class="field form-grid__full">
            <span class="field__label">Employee *</span>
            <gggs-employee-select ariaLabel="Employee" placeholder="Select" [formControl]="assignEmployee" />
          </label>
        } @else if (assignWho() === 'department') {
          <label class="field form-grid__full">
            <span class="field__label">Department *</span>
            <gggs-org-select kind="departments" placeholder="Select" ariaLabel="Department to assign" [formControl]="assignDepartment" />
          </label>
        } @else {
          <p class="muted form-grid__full shifts__hint">Every current employee gets this shift from the start date. To make it the shift for everyone without one, use Make default on the Shifts tab instead.</p>
        }
        <label class="field">
          <span class="field__label">From *</span>
          <input type="date" [value]="assignFrom()" (input)="assignFrom.set($any($event.target).value)" />
        </label>
        <label class="field">
          <span class="field__label">Until <span class="muted">(empty: from then on)</span></span>
          <input type="date" [value]="assignTo()" (input)="assignTo.set($any($event.target).value)" />
        </label>
      </div>
    </gggs-form-dialog>

    <gggs-form-dialog [(visible)]="endOpen" title="Back to the default shift" saveLabel="Confirm" [busy]="busy()" [error]="dialogError()" (save)="endAssignment()">
      @if (ending(); as row) {
        <div class="stack">
          <p class="shifts__hint">{{ endSummary() }}</p>
          <label class="field">
            <span class="field__label">First day on the default shift *</span>
            <input type="date" [min]="row.effectiveFrom" [value]="endOn()" (input)="endOn.set($any($event.target).value)" />
          </label>
        </div>
      }
    </gggs-form-dialog>

    <gggs-form-dialog [(visible)]="overrideOpen" [title]="overrideTitle()" [busy]="busy()" [error]="dialogError()" (save)="saveOverride()">
      <div class="stack">
        <label class="field">
          <span class="field__label">Works</span>
          <select [value]="overrideShift()" (change)="overrideShift.set($any($event.target).value)">
            <option value="">Day off</option>
            @for (shift of activeShifts(); track shift.id) {
              <option [value]="shift.id" [selected]="shift.id === overrideShift()">{{ shift.name }}</option>
            }
          </select>
        </label>
        <label class="field">
          <span class="field__label">Reason</span>
          <input type="text" maxlength="300" [value]="overrideReason()" (input)="overrideReason.set($any($event.target).value)" />
        </label>
        <button type="button" class="btn btn--link btn--sm" (click)="clearOverride()">Back to the regular pattern</button>
      </div>
    </gggs-form-dialog>
  `,
  styles: `
    .shifts__top {
      display: flex;
      align-items: flex-start;
      gap: var(--gggs-space-3);
    }

    .shifts__top gggs-tabs {
      display: block;
      flex: 1;
      min-width: 0;
    }

    .shifts__body {
      margin-block-start: var(--gggs-space-3);
    }

    .shifts__hint {
      flex: 1;
      margin: 0;
      font-size: var(--gggs-font-size-sm);
    }

    .shifts__default {
      padding: 0 var(--gggs-space-2);
      border-radius: 999px;
      background: var(--gggs-color-primary-subtle);
      color: var(--gggs-color-primary);
      font-size: var(--gggs-font-size-xs);
    }

    .shifts__number {
      text-align: end;
    }

    .shifts__message {
      color: var(--gggs-color-success);
    }



    .grid__actions {
      white-space: nowrap;
    }

    .grid__hidden {
      position: absolute;
      width: 1px;
      height: 1px;
      overflow: hidden;
      clip-path: inset(50%);
    }

    .roster__filters {
      flex-wrap: wrap;
      align-items: flex-end;
      margin-block-end: var(--gggs-space-3);
    }

    .roster__department {
      min-width: 16rem;
    }

    .roster__scroll {
      overflow-x: auto;
    }

    .roster__cell {
      display: flex;
      flex-direction: column;
      width: 100%;
      min-width: 6.5rem;
      padding: var(--gggs-space-1, 0.25rem);
      border: 1px solid var(--gggs-color-border);
      border-radius: var(--gggs-radius-sm);
      background: transparent;
      color: inherit;
      font: inherit;
      font-size: var(--gggs-font-size-sm);
      text-align: start;
      cursor: pointer;
    }

    .roster__cell--off {
      background: var(--gggs-color-surface-hover);
      color: var(--gggs-color-text-muted);
    }

    .weekdays {
      display: flex;
      flex-wrap: wrap;
      gap: var(--gggs-space-3);
      margin: 0;
      padding: var(--gggs-space-2) var(--gggs-space-3);
      border: 1px solid var(--gggs-color-border);
      border-radius: var(--gggs-radius-md);
    }

    .weekdays__day {
      display: flex;
      gap: var(--gggs-space-1, 0.25rem);
      align-items: center;
    }

    .shifts__check {
      display: flex;
      gap: var(--gggs-space-2);
      align-items: center;
      font-weight: var(--gggs-font-weight-semibold);
    }

    .shifts__check + .field__hint {
      margin: var(--gggs-space-1) 0 0;
    }
  `,
})
export class ShiftsPage {
  private readonly api = inject(ShiftsApi);

  protected readonly clockTime = clockTime;
  protected readonly timeRange = timeRange;
  protected readonly weekdays = WEEKDAYS;
  protected readonly tabs: readonly TabItem[] = [
    { key: 'shifts', label: 'Shifts' },
    { key: 'assignments', label: 'Assignments' },
    { key: 'roster', label: 'Roster' },
    { key: 'swaps', label: 'Swaps' },
  ];

  protected readonly canRoster = inject(PermissionStore).has('attendance.roster.manage');
  protected readonly tab = signal('shifts');
  protected readonly shifts = signal<readonly WorkShift[]>([]);
  protected readonly roster = signal<readonly RosterRow[]>([]);
  protected readonly swaps = signal<readonly ShiftSwap[]>([]);
  protected readonly weekStart = signal(this.mondayOf(todayIso()));
  protected readonly department = new FormControl<string | null>(null);
  protected readonly loadingRoster = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);
  protected readonly dialogError = signal<string | null>(null);

  protected readonly shiftOpen = signal(false);
  protected readonly editing = signal<WorkShift | null>(null);
  protected readonly draft = signal({
    code: '',
    name: '',
    startTime: '09:00',
    endTime: '18:00',
    breakMinutes: 60,
    graceMinutes: 15,
    halfDayMinutes: 240,
    fullDayMinutes: 480,
    weeklyOff: ['Saturday', 'Sunday'] as Weekday[],
    requiresPunchOut: true,
  });

  protected readonly assignOpen = signal(false);
  protected readonly assignShift = signal('');
  protected readonly assignTargets = [
    { key: 'person', label: 'One person' },
    { key: 'department', label: 'A department' },
    { key: 'everyone', label: 'Everyone' },
  ] as const;
  protected readonly assignWho = signal<'person' | 'department' | 'everyone'>('person');
  protected readonly assignEmployee = new FormControl<string | null>(null);
  protected readonly assignDepartment = new FormControl<string | null>(null);

  protected readonly assignments = signal<readonly ShiftAssignment[]>([]);
  protected readonly loadingAssignments = signal(false);
  protected readonly assignmentFilter = signal('');
  protected readonly filteredAssignments = computed(() => {
    const shift = this.assignmentFilter();
    return shift ? this.assignments().filter((row) => row.shiftId === shift) : this.assignments();
  });
  protected readonly emptyAssignmentsHint = computed(() => {
    const fallback = this.defaultShift();
    return (fallback ? `People without an assignment work ${fallback.name}. ` : '') + 'Assign a shift to give someone different hours.';
  });

  protected readonly endOpen = signal(false);
  protected readonly ending = signal<ShiftAssignment | null>(null);
  protected readonly endOn = signal(todayIso());
  protected readonly endSummary = computed(() => {
    const row = this.ending();
    const fallback = this.defaultShift();
    return row ? `${row.employeeName ?? 'This person'} stops working ${row.shiftName} and works ${fallback ? fallback.name : 'the default hours'} again.` : '';
  });
  protected readonly assignFrom = signal(todayIso());
  protected readonly assignTo = signal('');

  protected readonly overrideOpen = signal(false);
  protected readonly overrideTarget = signal<{ row: RosterRow; day: ScheduledDay } | null>(null);
  protected readonly overrideShift = signal('');
  protected readonly overrideReason = signal('');

  protected readonly activeShifts = computed(() => this.shifts().filter((shift) => shift.isActive));
  protected readonly defaultShift = computed(() => this.shifts().find((shift) => shift.isDefault && shift.isActive) ?? null);
  protected readonly weekDays = computed(() => Array.from({ length: 7 }, (_, offset) => addDays(this.weekStart(), offset)));
  protected readonly overrideTitle = computed(() => {
    const target = this.overrideTarget();
    return target ? `${target.row.employeeName} on ${target.day.date}` : 'Change a day';
  });

  constructor() {
    this.department.valueChanges.subscribe(() => void this.loadRoster());
    void this.loadShifts();
  }

  protected shortDays(days: readonly Weekday[]): string {
    return days.length ? days.map((day) => day.slice(0, 3)).join(', ') : 'None';
  }

  protected onTab(): void {
    this.error.set(null);
    this.message.set(null);
    if (this.tab() === 'roster') {
      void this.loadRoster();
    } else if (this.tab() === 'assignments') {
      void this.loadAssignments();
    } else if (this.tab() === 'swaps') {
      void this.api.swaps().then((swaps) => this.swaps.set(swaps), (error: unknown) => this.fail(error));
    }
  }

  protected setWeek(event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    if (value) {
      this.weekStart.set(this.mondayOf(value));
      void this.loadRoster();
    }
  }

  protected patch(field: string, value: string | number): void {
    this.draft.update((draft) => ({ ...draft, [field]: value }));
  }

  protected setPunchOut(required: boolean): void {
    this.draft.update((draft) => ({ ...draft, requiresPunchOut: required }));
  }

  protected toggleDay(day: Weekday): void {
    this.draft.update((draft) => ({ ...draft, weeklyOff: draft.weeklyOff.includes(day) ? draft.weeklyOff.filter((value) => value !== day) : [...draft.weeklyOff, day] }));
  }

  protected openShift(shift: WorkShift | null): void {
    this.editing.set(shift);
    this.draft.set(
      shift
        ? {
            code: shift.code,
            name: shift.name,
            startTime: inputTime(shift.startTime),
            endTime: inputTime(shift.endTime),
            breakMinutes: shift.breakMinutes,
            graceMinutes: shift.graceMinutes,
            halfDayMinutes: shift.halfDayMinutes,
            fullDayMinutes: shift.fullDayMinutes,
            weeklyOff: [...shift.weeklyOff],
            requiresPunchOut: shift.requiresPunchOut,
          }
        : { code: '', name: '', startTime: '09:00', endTime: '18:00', breakMinutes: 60, graceMinutes: 15, halfDayMinutes: 240, fullDayMinutes: 480, weeklyOff: ['Saturday', 'Sunday'], requiresPunchOut: true },
    );
    this.dialogError.set(null);
    this.shiftOpen.set(true);
  }

  protected async saveShift(): Promise<void> {
    const draft = this.draft();
    if (!draft.code.trim() || !draft.name.trim()) {
      this.dialogError.set('Give the shift a code and a name.');
      return;
    }
    await this.inDialog(async () => {
      await this.api.save(this.editing()?.id ?? null, { ...draft, code: draft.code.trim(), name: draft.name.trim() });
      this.shiftOpen.set(false);
      await this.loadShifts();
    });
  }

  protected async makeDefault(shift: WorkShift): Promise<void> {
    await this.inPage(async () => {
      await this.api.makeDefault(shift.id);
      await this.loadShifts();
    });
  }

  protected async toggleShift(shift: WorkShift): Promise<void> {
    await this.inPage(async () => {
      await this.api.setActive(shift.id, !shift.isActive);
      await this.loadShifts();
    });
  }

  protected openAssign(): void {
    this.assignShift.set(this.activeShifts()[0]?.id ?? '');
    this.assignWho.set('person');
    this.assignEmployee.setValue(null);
    this.assignDepartment.setValue(this.tab() === 'roster' ? this.department.value : null);
    this.assignFrom.set(todayIso());
    this.assignTo.set('');
    this.dialogError.set(null);
    this.assignOpen.set(true);
  }

  protected async assign(): Promise<void> {
    const who = this.assignWho();
    if (!this.assignShift() || (who === 'person' && !this.assignEmployee.value) || (who === 'department' && !this.assignDepartment.value)) {
      this.dialogError.set(who === 'department' ? 'Choose a shift and a department.' : who === 'person' ? 'Choose a shift and a person.' : 'Choose a shift.');
      return;
    }
    await this.inDialog(async () => {
      // A department or everyone: the current people in it, as the roster lists them today.
      const people =
        who === 'person'
          ? [this.assignEmployee.value!]
          : (await this.api.roster(todayIso(), todayIso(), who === 'department' ? this.assignDepartment.value : null)).map((row) => row.employeeId);
      if (people.length === 0) {
        throw new Error('Nobody to assign.');
      }
      const result = await this.api.assign({ employeeIds: people, shiftId: this.assignShift(), effectiveFrom: this.assignFrom(), effectiveTo: this.assignTo() || null });
      this.assignOpen.set(false);
      this.message.set(`${result.assigned} ${result.assigned === 1 ? 'person' : 'people'} assigned.`);
      await this.refreshAfterAssignment();
    }, 'That department has nobody in it yet.');
  }

  protected openEnd(row: ShiftAssignment): void {
    this.ending.set(row);
    const today = todayIso();
    this.endOn.set(row.effectiveFrom > today ? row.effectiveFrom : today);
    this.dialogError.set(null);
    this.endOpen.set(true);
  }

  protected async endAssignment(): Promise<void> {
    const row = this.ending();
    if (!row || !this.endOn()) {
      this.dialogError.set('Choose the first day on the default shift.');
      return;
    }
    await this.inDialog(async () => {
      await this.api.endAssignment(row.id, this.endOn());
      this.endOpen.set(false);
      this.message.set(`${row.employeeName ?? 'They'} will be back on the default shift from ${this.endOn()}.`);
      await this.refreshAfterAssignment();
    });
  }

  protected openOverride(row: RosterRow, day: ScheduledDay): void {
    this.overrideTarget.set({ row, day });
    this.overrideShift.set(day.isWeeklyOff ? '' : (day.shiftId ?? ''));
    this.overrideReason.set('');
    this.dialogError.set(null);
    this.overrideOpen.set(true);
  }

  protected async saveOverride(): Promise<void> {
    const target = this.overrideTarget();
    if (!target) {
      return;
    }
    await this.inDialog(async () => {
      await this.api.setOverride({ employeeId: target.row.employeeId, date: target.day.date, shiftId: this.overrideShift() || null, reason: this.overrideReason().trim() || null });
      this.overrideOpen.set(false);
      await this.loadRoster();
    });
  }

  protected async clearOverride(): Promise<void> {
    const target = this.overrideTarget();
    if (!target) {
      return;
    }
    await this.inDialog(async () => {
      await this.api.clearOverride(target.row.employeeId, target.day.date);
      this.overrideOpen.set(false);
      await this.loadRoster();
    });
  }

  private mondayOf(iso: string): string {
    const weekday = new Date(`${iso}T00:00:00Z`).getUTCDay();
    return addDays(iso, weekday === 0 ? -6 : 1 - weekday);
  }

  private async loadShifts(): Promise<void> {
    try {
      this.shifts.set(await this.api.list());
    } catch (error) {
      this.fail(error);
    }
  }

  /** Counts on the Shifts tab, the Assignments list and the roster all change with an assignment. */
  private async refreshAfterAssignment(): Promise<void> {
    await Promise.all([this.loadShifts(), this.loadAssignments(), this.tab() === 'roster' ? this.loadRoster() : Promise.resolve()]);
  }

  private async loadAssignments(): Promise<void> {
    this.loadingAssignments.set(true);
    try {
      this.assignments.set(await this.api.assignments());
    } catch (error) {
      this.fail(error);
    } finally {
      this.loadingAssignments.set(false);
    }
  }

  private async loadRoster(): Promise<void> {
    // No department: everyone's week.
    const department = this.department.value;
    this.loadingRoster.set(true);
    try {
      this.roster.set(await this.api.roster(this.weekStart(), addDays(this.weekStart(), 6), department));
    } catch (error) {
      this.fail(error);
    } finally {
      this.loadingRoster.set(false);
    }
  }

  private async inDialog(call: () => Promise<void>, fallback = 'That did not work. Try again.'): Promise<void> {
    this.busy.set(true);
    this.dialogError.set(null);
    try {
      await call();
    } catch (error) {
      this.dialogError.set(error instanceof ApiError ? error.message : fallback);
    } finally {
      this.busy.set(false);
    }
  }

  private async inPage(call: () => Promise<void>): Promise<void> {
    this.error.set(null);
    try {
      await call();
    } catch (error) {
      this.fail(error);
    }
  }

  private fail(error: unknown): void {
    this.error.set(error instanceof ApiError ? error.message : 'That did not work. Try again.');
  }
}
