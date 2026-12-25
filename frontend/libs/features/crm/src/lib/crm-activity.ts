import { ChangeDetectionStrategy, Component, ViewEncapsulation, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { SessionStore } from '@gggs/core/auth';
import { EmployeeSelect } from '@gggs/shared/employee-reference';
import { CrmApi } from './crm-api';
import type { ActivityItem, ActivityKind } from './crm-models';
import { ACTIVITY_ICON, ACTIVITY_LABEL, errorText, relative, shortDate, today } from './crm-shared';

/** A record's activity: log a call, email, meeting or note, add a task, and read what happened. */
@Component({
  selector: 'gggs-crm-activity',
  imports: [FormsModule, RouterLink, EmployeeSelect],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  template: `
    @if (canLog()) {
      <div class="crm-log">
        <select [ngModel]="kind()" (ngModelChange)="kind.set($event)" aria-label="Activity type">
          @for (item of kinds; track item) {
            <option [value]="item">{{ labels[item] }}</option>
          }
        </select>
        <input type="text" maxlength="2000" [placeholder]="kind() === 'Task' ? 'What needs doing?' : 'What happened?'" [ngModel]="text()" (ngModelChange)="text.set($event)" (keydown.enter)="log()" aria-label="Activity" />
        <button type="button" class="btn btn--primary" [disabled]="busy()" (click)="log()">{{ kind() === 'Task' ? 'Add task' : 'Log' }}</button>
      </div>
      @if (kind() === 'Task') {
        <div class="crm-log" style="grid-template-columns: 10rem minmax(0, 1fr)">
          <input type="date" [ngModel]="dueOn()" (ngModelChange)="dueOn.set($event)" aria-label="Due on" />
          <gggs-employee-select everyone [ngModel]="assignee()" (ngModelChange)="assignee.set($event)" />
        </div>
      }
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
    }
    <ul class="crm-tl">
      @for (item of items(); track item.id) {
        <li>
          <span class="crm-ic"><i [class]="icons[item.kind]" aria-hidden="true"></i></span>
          <div>
            @if (item.kind === 'Task') {
              <label class="crm-person">
                <input type="checkbox" [checked]="item.done" (change)="tick(item, $any($event.target).checked)" />
                <span [style.text-decoration]="item.done ? 'line-through' : null"><b>Task</b> · {{ item.text }}</span>
              </label>
              <small>{{ item.assigneeName ?? 'Unassigned' }} · due {{ date(item.dueOn) }}</small>
            } @else {
              <b>{{ labels[item.kind] }}</b> · {{ item.text }}
              @if (showDeal() && item.dealId) {
                · <a [routerLink]="['/crm/pipeline', item.dealId]">{{ item.dealName }}</a>
              }
              <small>{{ item.byName ?? 'Nuts and Bolts' }} · {{ when(item.at) }}</small>
            }
          </div>
        </li>
      } @empty {
        <li style="display: block"><p class="crm-hint">Nothing logged yet.</p></li>
      }
    </ul>
  `,
})
export class CrmActivity {
  private readonly api = inject(CrmApi);

  readonly items = input<readonly ActivityItem[]>([]);
  readonly dealId = input<string | null>(null);
  readonly leadId = input<string | null>(null);
  readonly companyId = input<string | null>(null);
  readonly canLog = input(true);
  readonly showDeal = input(false);
  readonly changed = output<void>();

  protected readonly kinds: readonly ActivityKind[] = ['Call', 'Email', 'Meeting', 'Note', 'Task'];
  protected readonly labels = ACTIVITY_LABEL;
  protected readonly icons = ACTIVITY_ICON;
  protected readonly kind = signal<ActivityKind>('Call');
  protected readonly text = signal('');
  protected readonly dueOn = signal(today());
  protected readonly assignee = signal<string | null>(inject(SessionStore).user()?.employeeId ?? null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected date(iso: string | null): string {
    return shortDate(iso);
  }

  protected when(iso: string): string {
    return relative(iso);
  }

  protected async log(): Promise<void> {
    if (!this.text().trim() || this.busy()) {
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    try {
      const task = this.kind() === 'Task';
      await this.api.log({
        kind: this.kind(),
        text: this.text().trim(),
        dealId: this.dealId(),
        leadId: this.leadId(),
        companyId: this.companyId(),
        assigneeEmployeeId: task ? this.assignee() : null,
        dueOn: task ? this.dueOn() : null,
      });
      this.text.set('');
      this.changed.emit();
    } catch (error) {
      this.error.set(errorText(error, 'It could not be logged.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected async tick(item: ActivityItem, done: boolean): Promise<void> {
    try {
      await this.api.complete(item.id, done);
      this.changed.emit();
    } catch (error) {
      this.error.set(errorText(error, 'The task could not be updated.'));
    }
  }
}
