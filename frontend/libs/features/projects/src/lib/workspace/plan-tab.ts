import { DatePipe, DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ApiError } from '@gggs/core/http';
import { ProjectsApi, isoToday } from '@gggs/shared/delivery';
import { EmployeeSelect } from '@gggs/shared/employee-reference';
import type { ActivityStatus, BillingTrigger, Milestone, MilestoneActivities, MilestoneStatus, Phase, PhaseStatus, ProjectActivities } from '@gggs/shared/models';
import { humanize } from '@gggs/shared/models';
import { BillingApi, formatMoney } from '@gggs/shared/money';
import { EmptyState, FormDialog, SidePanel, StatusBadge } from '@gggs/shared/ui';
import { STATE_LABEL, STATE_TONE } from '../billing/billing-shared';

/** The plan: phases (spec §43) and milestones (spec §46), each with dates, owners and progress. */
@Component({
  selector: 'gggs-plan-tab',
  imports: [DatePipe, DecimalPipe, ReactiveFormsModule, RouterLink, FormDialog, SidePanel, EmptyState, StatusBadge, EmployeeSelect],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="plan">
      <section class="panel stack">
        <div class="toolbar">
          <h2 class="plan__heading">Phases</h2>
          @if (canManage()) {
            <button type="button" class="btn btn--primary btn--sm" (click)="editPhase(null)">Add phase</button>
          }
        </div>
        @for (phase of phases(); track phase.id) {
          <div class="plan__item">
            <div class="plan__row">
              <strong>{{ phase.name }}</strong>
              <span class="muted">{{ phase.startDate ? (phase.startDate | date: 'd MMM y') : '?' }} – {{ phase.endDate ? (phase.endDate | date: 'd MMM y') : '?' }}</span>
              <gggs-status-badge [status]="phase.status" />
            </div>
            <div class="plan__row">
              <span class="plan__bar"><span [style.width.%]="phase.measuredProgress"></span></span>
              <span>{{ phase.measuredProgress | number: '1.0-0' }}%{{ phase.taskCount ? ' of ' + phase.taskCount + ' tasks' : '' }}</span>
              <span class="muted">{{ phase.ownerName ?? '' }}</span>
              @if (canManage()) {
                <button type="button" class="btn btn--link btn--sm" (click)="editPhase(phase)">Edit</button>
              }
            </div>
          </div>
        } @empty {
          <gggs-empty-state icon="pi pi-sitemap" title="No phases yet" description="Break the plan into stages such as discovery, build and launch." />
        }
      </section>

      <section class="panel stack">
        <div class="toolbar">
          <h2 class="plan__heading">Milestones</h2>
          @if (canManageMilestones()) {
            <button type="button" class="btn btn--primary btn--sm" (click)="editMilestone(null)">Add milestone</button>
          }
        </div>
        @for (milestone of milestones(); track milestone.id) {
          <div class="plan__item">
            <div class="plan__row">
              <strong>{{ milestone.name }}</strong>
              <span [class.plan__late]="milestone.daysOverdue > 0">
                {{ milestone.plannedDate | date: 'd MMM y' }}
                @if (milestone.daysOverdue > 0) {
                  · {{ milestone.daysOverdue }}d late
                }
                @if (milestone.actualDate) {
                  · achieved {{ milestone.actualDate | date: 'd MMM' }}
                }
                @if (milestone.acceptedOn) {
                  · accepted by {{ milestone.acceptedBy }} {{ milestone.acceptedOn | date: 'd MMM' }}
                } @else if (milestone.requiresAcceptance && milestone.status === 'Achieved') {
                  · <span class="plan__late">waiting for the customer to accept</span>
                }
              </span>
              <gggs-status-badge [status]="milestone.status" />
            </div>
            <div class="plan__row">
              <span class="plan__bar"><span [style.width.%]="milestone.measuredPercent"></span></span>
              <span>{{ milestone.measuredPercent | number: '1.0-0' }}%{{ milestone.isBillable ? ' · billable' : '' }}</span>
              <span class="muted">{{ milestone.ownerName ?? '' }}</span>
              @if (canManageMilestones()) {
                <span class="plan__actions">
                  @if (milestone.status === 'Planned' || milestone.status === 'InProgress') {
                    <button type="button" class="btn btn--link btn--sm" (click)="achieve(milestone)">Achieved</button>
                  }
                  @if (milestone.requiresAcceptance && !milestone.acceptedOn && milestone.status !== 'Cancelled') {
                    <button type="button" class="btn btn--link btn--sm" (click)="askAccept(milestone)">Customer accepted</button>
                  }
                  <button type="button" class="btn btn--link btn--sm" (click)="editMilestone(milestone)">Edit</button>
                </span>
              }
            </div>
            @if (activitiesOf(milestone.id); as plan) {
              <div class="plan__acts-bar">
                <button type="button" class="btn btn--link btn--sm" [attr.aria-expanded]="open().has(milestone.id)" (click)="toggleOpen(milestone.id)">
                  <i class="pi" [class.pi-chevron-down]="open().has(milestone.id)" [class.pi-chevron-right]="!open().has(milestone.id)" aria-hidden="true"></i>
                  {{ plan.activities.length }} {{ plan.activities.length === 1 ? 'activity' : 'activities' }} · {{ hoursText(planned(plan)) }} planned
                </button>
                @if (canManageMilestones()) {
                  <button type="button" class="btn btn--sm" (click)="openActivities(milestone)">+ Activities</button>
                }
              </div>
              @if (open().has(milestone.id)) {
                <div class="plan__acts">
                  @for (activity of plan.activities; track activity.id) {
                    <div class="plan__act">
                      <div>
                        <strong>{{ activity.employeeName ?? 'Someone' }}</strong> <span class="muted">· {{ activity.roleName ?? '' }} · {{ activity.startDate | date: 'd MMM' }} – {{ activity.endDate | date: 'd MMM y' }}</span>
                        <div class="plan__tasks">
                          @for (task of activity.tasks; track task) {
                            <span class="plan__task">{{ task }}</span>
                          } @empty {
                            <span class="muted">No tasks picked</span>
                          }
                        </div>
                      </div>
                      <span class="plan__state" [class]="'plan__state plan__state--' + activityTone(activity.status)">{{ activityLabel(activity.status) }}</span>
                      <span class="plan__num">{{ hoursText(activity.plannedHours) }} planned</span>
                    </div>
                  } @empty {
                    <span class="muted">No activities yet. Plan who works on this milestone and the tasks they work on.</span>
                  }
                </div>
              }
            }
            @if (billing().get(milestone.id); as bill) {
              <div class="plan__bill">
                <span class="plan__state" [class]="'plan__state plan__state--' + tone[bill.state]">{{ stateLabel[bill.state] }}</span>
                <span class="muted">{{ bill.amount !== undefined && bill.amount !== null ? money(bill.amount, bill.currency) : '' }}{{ bill.amountEstimated ? ' so far' : '' }}{{ bill.invoiceNumber ? ' · ' + bill.invoiceNumber : '' }}</span>
                @if (bill.daysLate > 0 && (bill.state === 'Ready' || bill.state === 'Returned')) {
                  <span class="plan__late">{{ bill.daysLate }}d late to bill</span>
                }
                @if (bill.canRaise) {
                  <a class="btn btn--primary btn--sm" [routerLink]="['/projects', projectId(), 'billing', milestone.id]">{{ bill.state === 'Returned' ? 'Resend for billing' : 'Raise for billing' }}</a>
                } @else {
                  <a class="btn btn--link btn--sm" [routerLink]="['/projects', projectId(), 'billing', milestone.id]">Billing</a>
                }
              </div>
            }
          </div>
        } @empty {
          <gggs-empty-state icon="pi pi-flag" title="No milestones yet" />
        }
      </section>
    </div>
    @if (error()) {
      <p class="alert alert--danger" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i><span>{{ error() }}</span></p>
    }

    <gggs-form-dialog [(visible)]="phaseOpen" [title]="editingPhase() ? 'Edit phase' : 'Add a phase'" [busy]="busy()" [error]="dialogError()" (save)="savePhase()">
      <div class="form-grid">
        <label class="field form-grid__full">
          <span class="field__label">Name *</span>
          <input type="text" maxlength="100" [value]="phaseName()" (input)="phaseName.set($any($event.target).value)" />
        </label>
        <label class="field">
          <span class="field__label">Starts</span>
          <input type="date" [value]="phaseStart()" (input)="phaseStart.set($any($event.target).value)" />
        </label>
        <label class="field">
          <span class="field__label">Ends</span>
          <input type="date" [value]="phaseEnd()" (input)="phaseEnd.set($any($event.target).value)" />
        </label>
        <label class="field">
          <span class="field__label">Status</span>
          <select [value]="phaseStatus()" (change)="phaseStatus.set($any($event.target).value)">
            @for (status of phaseStatuses; track status) {
              <option [value]="status" [selected]="status === phaseStatus()">{{ humanize(status) }}</option>
            }
          </select>
        </label>
        <label class="field">
          <span class="field__label">Progress % <span class="muted">(when it has no tasks)</span></span>
          <input type="number" min="0" max="100" [value]="phaseProgress()" (input)="phaseProgress.set(+$any($event.target).value)" />
        </label>
        <label class="field">
          <span class="field__label">Budget</span>
          <input type="number" min="0" step="1000" [value]="phaseBudget() ?? ''" (input)="phaseBudget.set($any($event.target).value === '' ? null : +$any($event.target).value)" />
        </label>
        <label class="field">
          <span class="field__label">Owner</span>
          <gggs-employee-select everyone [formControl]="phaseOwner" ariaLabel="Owner" />
        </label>
      </div>
      @if (editingPhase()) {
        <button type="button" class="btn btn--link btn--sm" (click)="deletePhase()">Delete phase</button>
      }
    </gggs-form-dialog>

    <gggs-form-dialog [(visible)]="milestoneOpen" [title]="editingMilestone() ? 'Edit milestone' : 'Add a milestone'" [busy]="busy()" [error]="dialogError()" (save)="saveMilestone()">
      <div class="form-grid">
        <label class="field form-grid__full">
          <span class="field__label">Name *</span>
          <input type="text" maxlength="200" [value]="milestoneName()" (input)="milestoneName.set($any($event.target).value)" />
        </label>
        <label class="field">
          <span class="field__label">Planned date *</span>
          <input type="date" [value]="milestoneDate()" (input)="milestoneDate.set($any($event.target).value)" />
        </label>
        <label class="field">
          <span class="field__label">Status</span>
          <select [value]="milestoneStatus()" (change)="milestoneStatus.set($any($event.target).value)">
            @for (status of milestoneStatuses; track status) {
              <option [value]="status" [selected]="status === milestoneStatus()">{{ humanize(status) }}</option>
            }
          </select>
        </label>
        <label class="field">
          <span class="field__label">Phase</span>
          <select [value]="milestonePhase()" (change)="milestonePhase.set($any($event.target).value)">
            <option value="">None</option>
            @for (phase of phases(); track phase.id) {
              <option [value]="phase.id" [selected]="phase.id === milestonePhase()">{{ phase.name }}</option>
            }
          </select>
        </label>
        <label class="field">
          <span class="field__label">Percent complete <span class="muted">(when it has no tasks)</span></span>
          <input type="number" min="0" max="100" [value]="milestonePercent()" (input)="milestonePercent.set(+$any($event.target).value)" />
        </label>
        <label class="field">
          <span class="field__label">Owner</span>
          <gggs-employee-select everyone [formControl]="milestoneOwner" ariaLabel="Owner" />
        </label>
        <label class="field">
          <span><input type="checkbox" [checked]="milestoneBillable()" (change)="milestoneBillable.set($any($event.target).checked)" /> Invoiced when achieved</span>
        </label>
        <label class="field">
          <span><input type="checkbox" [checked]="milestoneAcceptance()" (change)="milestoneAcceptance.set($any($event.target).checked)" /> The customer must accept it before it counts as earned</span>
        </label>
        <label class="field form-grid__full">
          <span class="field__label">Description</span>
          <textarea rows="2" maxlength="2000" [value]="milestoneDescription()" (input)="milestoneDescription.set($any($event.target).value)"></textarea>
        </label>
      </div>
      @if (editingMilestone()) {
        <button type="button" class="btn btn--link btn--sm" (click)="deleteMilestone()">Delete milestone</button>
      }
    </gggs-form-dialog>

    <gggs-side-panel [(visible)]="activitiesOpen" [wide]="true" [title]="'Activities and tasks · ' + (planning()?.name ?? '')" [subtitle]="planningPeriod()" saveLabel="Save activities" [busy]="busy()" [error]="dialogError()" (save)="saveActivities()">
      <div class="plan__panel">
        <div class="plan__who">
          <span class="field__label">Team</span>
          @for (person of team(); track person.employeeId) {
            <div class="plan__person" [class.plan__person--on]="picked() === person.employeeId">
              <input type="checkbox" [checked]="draftOf(person.employeeId).on" (change)="toggleDraft(person.employeeId)" [attr.aria-label]="'Plan ' + person.name" />
              <button type="button" class="plan__pick" (click)="picked.set(person.employeeId)">
                <strong>{{ person.name }}</strong>
                <span class="muted">{{ person.roleName ?? '' }} · {{ draftOf(person.employeeId).tasks.size }} tasks</span>
              </button>
              <input type="number" min="0" max="1000" [value]="draftOf(person.employeeId).hours" (input)="setDraftHours(person.employeeId, $any($event.target).value)" [attr.aria-label]="'Planned hours for ' + person.name" />
            </div>
          } @empty {
            <span class="muted">Add people on the Team tab first.</span>
          }
        </div>
        <div class="plan__cats">
          <span class="field__label">Tasks for {{ pickedName() }}</span>
          @for (group of catalog(); track group.category) {
            <fieldset class="plan__cat">
              <legend>{{ group.category }}</legend>
              <label class="plan__all"><input type="checkbox" [checked]="allPicked(group.tasks)" (change)="pickAll(group.tasks)" /> Select all</label>
              <div class="plan__choices">
                @for (task of group.tasks; track task) {
                  <label><input type="checkbox" [checked]="draftOf(picked()).tasks.has(task)" (change)="toggleTask(task)" /> {{ task }}</label>
                }
              </div>
            </fieldset>
          }
        </div>
      </div>
    </gggs-side-panel>

    <gggs-form-dialog [(visible)]="acceptOpen" [title]="'Customer acceptance: ' + (accepting()?.name ?? '')" [busy]="busy()" [error]="dialogError()" [saveDisabled]="!acceptedBy().trim()" (save)="saveAcceptance()">
      <div class="form-grid">
        <label class="field">
          <span class="field__label">Accepted by *</span>
          <input type="text" maxlength="200" placeholder="Who at the customer" [value]="acceptedBy()" (input)="acceptedBy.set($any($event.target).value)" />
        </label>
        <label class="field">
          <span class="field__label">On</span>
          <input type="date" [value]="acceptOn()" (input)="acceptOn.set($any($event.target).value)" />
        </label>
        <label class="field form-grid__full">
          <span class="field__label">Evidence <span class="muted">(a sign-off email, a test report, an AI model's evaluation results)</span></span>
          <textarea rows="3" maxlength="2000" [value]="acceptEvidence()" (input)="acceptEvidence.set($any($event.target).value)"></textarea>
        </label>
      </div>
    </gggs-form-dialog>
  `,
  styles: `
    .plan {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(min(24rem, 100%), 1fr));
      gap: var(--gggs-space-3);
      align-items: start;
    }

    .plan__heading {
      margin-inline-end: auto;
      margin-block: 0;
      font-size: var(--gggs-font-size-md);
    }

    .plan__item {
      display: flex;
      flex-direction: column;
      gap: var(--gggs-space-1);
      padding-block: var(--gggs-space-2);
      border-block-end: 1px solid var(--gggs-color-border);
    }

    .plan__row {
      display: grid;
      grid-template-columns: minmax(0, 1fr) auto auto auto;
      gap: var(--gggs-space-3);
      align-items: center;
    }

    .plan__bar {
      display: block;
      height: 0.4rem;
      border-radius: 999px;
      background: var(--gggs-color-border);
      overflow: hidden;
    }

    .plan__bar span {
      display: block;
      height: 100%;
      background: var(--gggs-color-primary);
    }

    .plan__late {
      color: var(--gggs-color-danger);
    }

    .plan__actions {
      white-space: nowrap;
    }

    .plan__acts-bar {
      display: flex;
      flex-wrap: wrap;
      gap: var(--gggs-space-2);
      align-items: center;
      justify-content: space-between;
      font-size: 0.8125rem;
    }

    .plan__acts {
      display: grid;
      gap: var(--gggs-space-2);
      padding: var(--gggs-space-2);
      border-radius: 0.6rem;
      background: var(--gggs-color-surface-sunken);
      font-size: 0.8125rem;
    }

    .plan__act {
      display: grid;
      grid-template-columns: minmax(0, 1fr) auto 9rem;
      gap: var(--gggs-space-2);
      align-items: center;
      padding: 0.45rem 0.6rem;
      border-radius: 0.5rem;
      background: var(--gggs-color-surface-raised);
    }

    .plan__num {
      text-align: end;
      font-variant-numeric: tabular-nums;
    }

    .plan__tasks {
      display: flex;
      flex-wrap: wrap;
      gap: 0.25rem;
      margin-top: 0.25rem;
    }

    .plan__task {
      padding: 0.05rem 0.4rem;
      border: 1px solid var(--gggs-color-border);
      border-radius: 0.35rem;
      font-size: 0.72rem;
      background: var(--gggs-color-surface);
    }

    .plan__panel {
      display: flex;
      flex-wrap: wrap;
      gap: var(--gggs-space-3);
      align-items: flex-start;
    }

    .plan__who {
      flex: 1 1 16rem;
      display: grid;
      gap: var(--gggs-space-2);
    }

    .plan__person {
      display: grid;
      grid-template-columns: 1.5rem minmax(0, 1fr) 5rem;
      gap: var(--gggs-space-2);
      align-items: center;
      padding: 0.45rem 0.55rem;
      border: 1px solid var(--gggs-color-border);
      border-radius: 0.6rem;
    }

    .plan__person--on {
      border-color: var(--gggs-color-primary);
      box-shadow: 0 0 0 2px color-mix(in srgb, var(--gggs-color-primary) 25%, transparent);
    }

    .plan__pick {
      display: grid;
      text-align: start;
      border: 0;
      background: none;
      padding: 0;
      cursor: pointer;
      color: inherit;
      font: inherit;
    }

    .plan__pick span {
      font-size: 0.75rem;
    }

    .plan__cats {
      flex: 2 1 24rem;
      display: grid;
      gap: var(--gggs-space-2);
    }

    .plan__cat {
      margin: 0;
      border: 1px solid var(--gggs-color-border);
      border-radius: 0.6rem;
      padding: 0.5rem 0.7rem;
      display: grid;
      gap: 0.4rem;
    }

    .plan__cat legend {
      font-weight: 600;
      padding: 0 0.3rem;
    }

    .plan__all {
      font-size: 0.75rem;
      color: var(--gggs-color-text-muted);
    }

    .plan__choices {
      display: flex;
      flex-wrap: wrap;
      gap: 0.35rem 1rem;
      font-size: 0.8125rem;
    }

    .plan__bill {
      display: flex;
      flex-wrap: wrap;
      gap: var(--gggs-space-2);
      align-items: center;
      font-size: 0.8125rem;
    }

    .plan__bill .btn {
      margin-inline-start: auto;
    }

    .plan__state {
      display: inline-flex;
      align-items: center;
      gap: 0.35rem;
      padding: 0.05rem 0.5rem;
      border-radius: 999px;
      font-size: 0.75rem;
      font-weight: 600;
      background: var(--gggs-color-surface-sunken);
      color: var(--gggs-color-text-subtle);
    }

    .plan__state::before {
      content: '';
      width: 0.42rem;
      height: 0.42rem;
      border-radius: 50%;
      background: var(--gggs-color-text-muted);
    }

    .plan__state--ready { background: var(--gggs-color-warning-subtle); }
    .plan__state--ready::before { background: var(--gggs-color-warning); }
    .plan__state--wait { background: var(--gggs-color-info-subtle); }
    .plan__state--wait::before, .plan__state--info::before { background: var(--gggs-color-info); }
    .plan__state--crit { background: var(--gggs-color-danger-subtle); }
    .plan__state--crit::before { background: var(--gggs-color-danger); }
    .plan__state--ok, .plan__state--paid { background: var(--gggs-color-success-subtle); }
    .plan__state--ok::before, .plan__state--paid::before { background: var(--gggs-color-success); }
  `,
})
export class PlanTab {
  private readonly api = inject(ProjectsApi);
  private readonly billingApi = inject(BillingApi);
  protected readonly activities = signal<ProjectActivities | null>(null);
  protected readonly open = signal<ReadonlySet<string>>(new Set());
  protected readonly activitiesOpen = signal(false);
  protected readonly planning = signal<Milestone | null>(null);
  protected readonly picked = signal('');
  private readonly draft = signal<ReadonlyMap<string, { on: boolean; hours: number; tasks: ReadonlySet<string> }>>(new Map());
  protected readonly team = computed(() => this.activities()?.team ?? []);
  protected readonly catalog = computed(() => this.activities()?.catalog ?? []);
  protected readonly pickedName = computed(() => this.team().find((person) => person.employeeId === this.picked())?.name ?? 'the selected person');
  protected readonly planningPeriod = computed(() => {
    const milestone = this.planning();
    const plan = milestone ? this.activitiesOf(milestone.id) : null;
    return plan ? `${plan.periodFrom} to ${plan.periodTo}` : '';
  });

  readonly projectId = input.required<string>();
  readonly canManage = input(false);
  readonly canManageMilestones = input(false);

  protected readonly humanize = humanize;
  protected readonly stateLabel = STATE_LABEL;
  protected readonly tone = STATE_TONE;
  protected readonly money = (amount: number, currency: string) => formatMoney(amount, currency);
  /** Where each billing milestone's billing stands; empty when the caller cannot see billing. */
  private readonly triggers = signal<readonly BillingTrigger[]>([]);
  protected readonly billing = computed(() => new Map(this.triggers().map((trigger) => [trigger.milestoneId, trigger])));
  protected readonly milestoneAcceptance = signal(false);
  protected readonly acceptOpen = signal(false);
  protected readonly accepting = signal<Milestone | null>(null);
  protected readonly acceptedBy = signal('');
  protected readonly acceptEvidence = signal('');
  protected readonly acceptOn = signal('');
  protected readonly phaseStatuses: readonly PhaseStatus[] = ['NotStarted', 'InProgress', 'Completed', 'OnHold'];
  protected readonly milestoneStatuses: readonly MilestoneStatus[] = ['Planned', 'InProgress', 'Achieved', 'Cancelled'];
  protected readonly phases = signal<readonly Phase[]>([]);
  protected readonly milestones = signal<readonly Milestone[]>([]);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly dialogError = signal<string | null>(null);

  protected readonly phaseOpen = signal(false);
  protected readonly editingPhase = signal<Phase | null>(null);
  protected readonly phaseName = signal('');
  protected readonly phaseStart = signal('');
  protected readonly phaseEnd = signal('');
  protected readonly phaseStatus = signal<PhaseStatus>('NotStarted');
  protected readonly phaseProgress = signal(0);
  protected readonly phaseBudget = signal<number | null>(null);
  protected readonly phaseOwner = new FormControl<string | null>(null);

  protected readonly milestoneOpen = signal(false);
  protected readonly editingMilestone = signal<Milestone | null>(null);
  protected readonly milestoneName = signal('');
  protected readonly milestoneDate = signal(isoToday());
  protected readonly milestoneStatus = signal<MilestoneStatus>('Planned');
  protected readonly milestonePhase = signal('');
  protected readonly milestonePercent = signal(0);
  protected readonly milestoneBillable = signal(false);
  protected readonly milestoneDescription = signal('');
  protected readonly milestoneOwner = new FormControl<string | null>(null);

  constructor() {
    effect(() => {
      void this.load(this.projectId());
    });
  }

  protected activitiesOf(milestoneId: string): MilestoneActivities | null {
    return this.activities()?.milestones.find((row) => row.milestoneId === milestoneId) ?? null;
  }

  protected toggleOpen(milestoneId: string): void {
    const next = new Set(this.open());
    if (next.has(milestoneId)) {
      next.delete(milestoneId);
    } else {
      next.add(milestoneId);
    }
    this.open.set(next);
  }

  protected planned(plan: MilestoneActivities): number {
    return plan.activities.reduce((sum, activity) => sum + activity.plannedHours, 0);
  }

  protected hoursText(value: number): string {
    return `${Math.round(value * 100) / 100} h`;
  }

  protected activityLabel(status: ActivityStatus): string {
    return status === 'InProgress' ? 'In progress' : status;
  }

  protected activityTone(status: ActivityStatus): string {
    return status === 'Closed' ? 'paid' : status === 'InProgress' ? 'wait' : 'idle';
  }

  protected openActivities(milestone: Milestone): void {
    const plan = this.activitiesOf(milestone.id);
    const draft = new Map<string, { on: boolean; hours: number; tasks: ReadonlySet<string> }>();
    for (const person of this.team()) {
      const current = plan?.activities.find((activity) => activity.employeeId === person.employeeId);
      draft.set(person.employeeId, { on: !!current, hours: current?.plannedHours ?? Math.round((person.allocationPercent / 100) * 160), tasks: new Set(current?.tasks ?? []) });
    }
    this.draft.set(draft);
    this.picked.set(plan?.activities[0]?.employeeId ?? this.team()[0]?.employeeId ?? '');
    this.planning.set(milestone);
    this.dialogError.set(null);
    this.activitiesOpen.set(true);
  }

  protected draftOf(employeeId: string): { on: boolean; hours: number; tasks: ReadonlySet<string> } {
    return this.draft().get(employeeId) ?? { on: false, hours: 0, tasks: new Set() };
  }

  protected toggleDraft(employeeId: string): void {
    const current = this.draftOf(employeeId);
    this.patchDraft(employeeId, { ...current, on: !current.on });
    this.picked.set(employeeId);
  }

  protected setDraftHours(employeeId: string, value: string): void {
    const current = this.draftOf(employeeId);
    this.patchDraft(employeeId, { ...current, on: true, hours: Math.max(0, Number(value) || 0) });
  }

  protected toggleTask(task: string): void {
    const employeeId = this.picked();
    if (!employeeId) {
      return;
    }
    const current = this.draftOf(employeeId);
    const tasks = new Set(current.tasks);
    if (tasks.has(task)) {
      tasks.delete(task);
    } else {
      tasks.add(task);
    }
    this.patchDraft(employeeId, { ...current, on: true, tasks });
  }

  protected allPicked(tasks: readonly string[]): boolean {
    const chosen = this.draftOf(this.picked()).tasks;
    return tasks.every((task) => chosen.has(task));
  }

  protected pickAll(tasks: readonly string[]): void {
    const employeeId = this.picked();
    if (!employeeId) {
      return;
    }
    const current = this.draftOf(employeeId);
    const all = tasks.every((task) => current.tasks.has(task));
    const next = new Set(current.tasks);
    tasks.forEach((task) => (all ? next.delete(task) : next.add(task)));
    this.patchDraft(employeeId, { ...current, on: true, tasks: next });
  }

  protected async saveActivities(): Promise<void> {
    const milestone = this.planning();
    if (!milestone) {
      return;
    }
    const activities = [...this.draft()]
      .filter(([, row]) => row.on)
      .map(([employeeId, row]) => ({ employeeId, plannedHours: row.hours, tasks: [...row.tasks] }));
    await this.dialog(async () => {
      await this.api.saveActivities(this.projectId(), milestone.id, activities);
      this.activitiesOpen.set(false);
      this.open.set(new Set([...this.open(), milestone.id]));
    });
  }

  private patchDraft(employeeId: string, row: { on: boolean; hours: number; tasks: ReadonlySet<string> }): void {
    const next = new Map(this.draft());
    next.set(employeeId, row);
    this.draft.set(next);
  }

  protected editPhase(phase: Phase | null): void {
    this.editingPhase.set(phase);
    this.phaseName.set(phase?.name ?? '');
    this.phaseStart.set(phase?.startDate ?? '');
    this.phaseEnd.set(phase?.endDate ?? '');
    this.phaseStatus.set(phase?.status ?? 'NotStarted');
    this.phaseProgress.set(phase?.progress ?? 0);
    this.phaseBudget.set(phase?.budget ?? null);
    this.phaseOwner.setValue(phase?.ownerEmployeeId ?? null);
    this.dialogError.set(null);
    this.phaseOpen.set(true);
  }

  protected async savePhase(): Promise<void> {
    if (!this.phaseName().trim()) {
      this.dialogError.set('Give the phase a name.');
      return;
    }

    await this.dialog(async () => {
      await this.api.savePhase(this.projectId(), this.editingPhase()?.id ?? null, {
        name: this.phaseName().trim(),
        startDate: this.phaseStart() || null,
        endDate: this.phaseEnd() || null,
        status: this.phaseStatus(),
        progress: this.phaseProgress(),
        budget: this.phaseBudget(),
        ownerEmployeeId: this.phaseOwner.value,
        sortOrder: this.editingPhase()?.sortOrder ?? null,
      });
      this.phaseOpen.set(false);
    });
  }

  protected async deletePhase(): Promise<void> {
    const phase = this.editingPhase();
    if (phase) {
      await this.dialog(async () => {
        await this.api.deletePhase(this.projectId(), phase.id);
        this.phaseOpen.set(false);
      });
    }
  }

  protected editMilestone(milestone: Milestone | null): void {
    this.editingMilestone.set(milestone);
    this.milestoneName.set(milestone?.name ?? '');
    this.milestoneDate.set(milestone?.plannedDate ?? isoToday());
    this.milestoneStatus.set(milestone?.status ?? 'Planned');
    this.milestonePhase.set(milestone?.phaseId ?? '');
    this.milestonePercent.set(milestone?.percentComplete ?? 0);
    this.milestoneBillable.set(milestone?.isBillable ?? false);
    this.milestoneAcceptance.set(milestone?.requiresAcceptance ?? false);
    this.milestoneDescription.set(milestone?.description ?? '');
    this.milestoneOwner.setValue(milestone?.ownerEmployeeId ?? null);
    this.dialogError.set(null);
    this.milestoneOpen.set(true);
  }

  protected async saveMilestone(): Promise<void> {
    if (!this.milestoneName().trim() || !this.milestoneDate()) {
      this.dialogError.set('Give the milestone a name and a planned date.');
      return;
    }

    await this.dialog(async () => {
      await this.api.saveMilestone(this.projectId(), this.editingMilestone()?.id ?? null, {
        name: this.milestoneName().trim(),
        plannedDate: this.milestoneDate(),
        status: this.milestoneStatus(),
        phaseId: this.milestonePhase() || null,
        percentComplete: this.milestonePercent(),
        isBillable: this.milestoneBillable(),
        requiresAcceptance: this.milestoneAcceptance(),
        description: this.milestoneDescription() || null,
        ownerEmployeeId: this.milestoneOwner.value,
      });
      this.milestoneOpen.set(false);
    });
  }

  protected async deleteMilestone(): Promise<void> {
    const milestone = this.editingMilestone();
    if (milestone) {
      await this.dialog(async () => {
        await this.api.deleteMilestone(this.projectId(), milestone.id);
        this.milestoneOpen.set(false);
      });
    }
  }

  protected askAccept(milestone: Milestone): void {
    this.accepting.set(milestone);
    this.acceptedBy.set('');
    this.acceptEvidence.set('');
    this.acceptOn.set(isoToday());
    this.dialogError.set(null);
    this.acceptOpen.set(true);
  }

  protected async saveAcceptance(): Promise<void> {
    const milestone = this.accepting();
    if (!milestone || !this.acceptedBy().trim()) {
      this.dialogError.set('Say who at the customer accepted it.');
      return;
    }

    await this.dialog(async () => {
      await this.api.acceptMilestone(this.projectId(), milestone.id, { on: this.acceptOn() || null, acceptedBy: this.acceptedBy().trim(), evidence: this.acceptEvidence() || null });
      this.acceptOpen.set(false);
    });
  }

  protected async achieve(milestone: Milestone): Promise<void> {
    this.error.set(null);
    try {
      await this.api.achieveMilestone(this.projectId(), milestone.id, null);
      await this.load(this.projectId());
    } catch (error) {
      this.error.set(error instanceof ApiError ? error.message : 'The milestone could not be updated.');
    }
  }

  private async dialog(action: () => Promise<void>): Promise<void> {
    this.busy.set(true);
    this.dialogError.set(null);
    try {
      await action();
      await this.load(this.projectId());
    } catch (error) {
      this.dialogError.set(error instanceof ApiError ? error.message : 'That did not work. Try again.');
    } finally {
      this.busy.set(false);
    }
  }

  private async load(projectId: string): Promise<void> {
    this.error.set(null);
    try {
      const [phases, milestones] = await Promise.all([this.api.phases(projectId), this.api.milestones(projectId)]);
      this.phases.set(phases);
      this.milestones.set(milestones);
    } catch (error) {
      this.error.set(error instanceof ApiError ? error.message : 'The plan could not be loaded.');
    }

    try {
      this.activities.set(await this.api.activities(projectId));
    } catch {
      this.activities.set(null);
    }

    try {
      this.triggers.set(this.milestones().some((milestone) => milestone.isBillable) ? (await this.billingApi.triggers(projectId)).items : []);
    } catch {
      // Billing is not everyone's business: the plan shows without it.
      this.triggers.set([]);
    }
  }
}
