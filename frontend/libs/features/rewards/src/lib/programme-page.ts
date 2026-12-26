import { DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, ViewEncapsulation, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { EmployeeSelect } from '@gggs/shared/employee-reference';
import { RewardsApi } from '@gggs/shared/experience';
import type { RewardBudgetItem, RewardRuleInput, RewardRuleItem, RewardSettings } from '@gggs/shared/models';
import { RULE_TRIGGERS, humanize } from '@gggs/shared/models';
import { OrgStructureApi, departmentOptions, type DepartmentOption } from '@gggs/shared/org-reference';
import { FormDialog, StatusBadge } from '@gggs/shared/ui';
import { errorText } from './rewards-shared';

const NEW_RULE: RewardRuleInput = { name: '', trigger: 'WorkAnniversary', points: 100, threshold: 1, perYear: false, message: '', isActive: true };

/** What a point is worth and when it lapses, the rules that hand out points on their own, and the budgets. */
@Component({
  selector: 'gggs-rewards-programme-page',
  imports: [DecimalPipe, FormsModule, EmployeeSelect, FormDialog, StatusBadge],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/sr-base.css', './styles/sr-parts.css', './styles/sr-admin.css'],
  template: `
    <div class="sr">
      <div class="sr-head">
        <div>
          <span class="sr-eyebrow"><i></i>Programme team</span>
          <h2>Rules & budgets</h2>
          <p>What a point is worth, the automatic rules that hand out points, and each team's budget for the year.</p>
        </div>
        <div class="sr-acts"><button type="button" class="sr-btn sr-btn--ghost" (click)="openAdjust()">Adjust points</button></div>
      </div>
      @if (notice()) {
        <p class="alert alert--success" role="status">{{ notice() }}</p>
      }
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }

      <div class="sr-grid2" style="margin-top: 0">
        <section class="sr-card sr-panel">
          <div class="sr-panel-head"><div><h3>Settings</h3><p>Apply to everyone from today.</p></div></div>
          @if (settings(); as s) {
            <div class="form-grid">
              <label class="field"><span class="field__label">One point is worth</span><input type="number" min="0.01" step="0.01" [value]="s.pointValue" (input)="patchSettings({ pointValue: +$any($event.target).value })" /></label>
              <label class="field"><span class="field__label">Currency</span><input type="text" maxlength="3" [value]="s.currency" (input)="patchSettings({ currency: $any($event.target).value.toUpperCase() })" /></label>
              <label class="field"><span class="field__label">Points lapse after (months)</span><input type="number" min="0" max="60" [value]="s.expiryMonths" (input)="patchSettings({ expiryMonths: +$any($event.target).value })" /><span class="field__hint">0 means never</span></label>
              <label class="field"><span class="field__label">Monthly peer allowance</span><input type="number" min="0" [value]="s.monthlyPeerAllowance" (input)="patchSettings({ monthlyPeerAllowance: +$any($event.target).value })" /><span class="field__hint">Points each person can give colleagues a month</span></label>
            </div>
            <div style="margin-top: 16px"><button type="button" class="sr-btn sr-btn--red sr-btn--sm" (click)="saveSettings()">Save settings</button></div>
          }
        </section>
        <section class="sr-card sr-panel">
          <div class="sr-panel-head"><div><h3>Automatic rules</h3><p>Points the system gives on its own.</p></div><button type="button" class="sr-link" style="margin-left: auto" (click)="editRule(null)">New rule</button></div>
          @for (rule of rules(); track rule.id) {
            <div class="sr-rule">
              <span><b>{{ rule.name }}</b><span>{{ humanize(rule.trigger) }}{{ rule.trigger !== 'CourseCompleted' ? ' from ' + rule.threshold : '' }} · {{ rule.points }} points{{ rule.perYear ? ' per year served' : '' }}</span></span>
              <button type="button" class="sr-link" (click)="editRule(rule)">Edit</button>
              <gggs-status-badge [status]="rule.isActive ? 'Active' : 'Inactive'" />
            </div>
          } @empty {
            <p class="sr-role">No rules yet.</p>
          }
        </section>
      </div>

      <section class="sr-card sr-panel" style="margin-top: 20px">
        <div class="sr-panel-head"><div><h3>Budgets {{ year }}</h3><p>Without a budget, manager medals in that team are unlimited.</p></div><button type="button" class="sr-btn sr-btn--red sr-btn--sm" style="margin-left: auto" (click)="openBudget()">Set a budget</button></div>
        @for (budget of budgets(); track budget.id) {
          <div class="sr-brow"><b>{{ budget.department }}</b><div class="sr-bar" [class.sr-bar--hot]="budget.usedPercent >= 90"><i [style.width.%]="budget.usedPercent > 100 ? 100 : budget.usedPercent"></i></div><span class="sr-v">{{ budget.used | number }} of {{ budget.points | number }} · {{ budget.usedPercent }}%</span></div>
        } @empty {
          <p class="sr-role">No budgets set.</p>
        }
      </section>
    </div>

    <gggs-form-dialog [(visible)]="ruleOpen" [title]="ruleEditing() ? 'Edit rule' : 'New rule'" [busy]="busy()" [error]="formError()" [saveDisabled]="!ruleForm().name.trim() || !ruleForm().message.trim()" (save)="saveRule()">
      <div class="form-grid">
        <label class="field"><span class="field__label">Name</span><input type="text" maxlength="100" [value]="ruleForm().name" (input)="patchRule({ name: $any($event.target).value })" /></label>
        <label class="field">
          <span class="field__label">When</span>
          <select [value]="ruleForm().trigger" (change)="patchRule({ trigger: $any($event.target).value })">
            @for (trigger of triggers; track trigger) {
              <option [value]="trigger" [selected]="trigger === ruleForm().trigger">{{ humanize(trigger) }}</option>
            }
          </select>
        </label>
        <label class="field"><span class="field__label">Points</span><input type="number" min="1" [value]="ruleForm().points" (input)="patchRule({ points: +$any($event.target).value })" /></label>
        <label class="field"><span class="field__label">{{ ruleForm().trigger === 'ReviewRating' ? 'Lowest rating' : ruleForm().trigger === 'WorkAnniversary' ? 'Fewest years' : 'Threshold' }}</span><input type="number" min="0" [disabled]="ruleForm().trigger === 'CourseCompleted'" [value]="ruleForm().threshold" (input)="patchRule({ threshold: +$any($event.target).value })" /></label>
        <label class="field" style="grid-column: 1 / -1"><span class="field__label">Message on the wall</span><input type="text" maxlength="300" [value]="ruleForm().message" (input)="patchRule({ message: $any($event.target).value })" /><span class="field__hint">{{ placeholders }}</span></label>
        <label class="sr-check sr"><input type="checkbox" [checked]="ruleForm().perYear" [disabled]="ruleForm().trigger !== 'WorkAnniversary'" (change)="patchRule({ perYear: $any($event.target).checked })" /> Multiply by years served</label>
        <label class="sr-check sr"><input type="checkbox" [checked]="ruleForm().isActive" (change)="patchRule({ isActive: $any($event.target).checked })" /> On</label>
      </div>
    </gggs-form-dialog>

    <gggs-form-dialog [(visible)]="budgetOpen" [title]="'Set a budget for ' + year" [busy]="busy()" [error]="formError()" (save)="saveBudget()">
      <div class="form-grid">
        <label class="field">
          <span class="field__label">Team</span>
          <select [value]="budgetDepartment()" (change)="budgetDepartment.set($any($event.target).value)">
            <option value="">Company-wide</option>
            @for (department of departments(); track department.id) {
              <option [value]="department.id" [selected]="department.id === budgetDepartment()">{{ department.label }}</option>
            }
          </select>
        </label>
        <label class="field"><span class="field__label">Points for the year</span><input type="number" min="0" [value]="budgetPoints()" (input)="budgetPoints.set(+$any($event.target).value)" /></label>
      </div>
    </gggs-form-dialog>

    <gggs-form-dialog [(visible)]="adjustOpen" title="Adjust points" description="Adds or takes points outside the rules, with a reason the person sees." [busy]="busy()" [error]="formError()" [saveDisabled]="!adjustEmployee() || !adjustPoints() || !adjustNote().trim()" (save)="adjust()">
      <div class="stack">
        <label class="field"><span class="field__label">Employee</span><gggs-employee-select [ngModel]="adjustEmployee()" (ngModelChange)="adjustEmployee.set($event)" /></label>
        <label class="field"><span class="field__label">Points (negative to take away)</span><input type="number" [value]="adjustPoints()" (input)="adjustPoints.set(+$any($event.target).value)" /></label>
        <label class="field"><span class="field__label">Why</span><input type="text" maxlength="250" [value]="adjustNote()" (input)="adjustNote.set($any($event.target).value)" /></label>
      </div>
    </gggs-form-dialog>
  `,
})
export class RewardsProgrammePage {
  private readonly api = inject(RewardsApi);

  protected readonly humanize = humanize;
  protected readonly triggers = RULE_TRIGGERS;
  protected readonly placeholders = '{years}, {rating} and {course} fill in';
  protected readonly year = new Date().getFullYear();
  protected readonly settings = signal<RewardSettings | null>(null);
  protected readonly rules = signal<readonly RewardRuleItem[]>([]);
  protected readonly budgets = signal<readonly RewardBudgetItem[]>([]);
  protected readonly departments = signal<readonly DepartmentOption[]>([]);
  protected readonly notice = signal<string | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly formError = signal<string | null>(null);
  protected readonly ruleOpen = signal(false);
  protected readonly ruleEditing = signal<RewardRuleItem | null>(null);
  protected readonly ruleForm = signal<RewardRuleInput>(NEW_RULE);
  protected readonly budgetOpen = signal(false);
  protected readonly budgetDepartment = signal('');
  protected readonly budgetPoints = signal(10000);
  protected readonly adjustOpen = signal(false);
  protected readonly adjustEmployee = signal<string | null>(null);
  protected readonly adjustPoints = signal(0);
  protected readonly adjustNote = signal('');

  constructor() {
    const failed = (error: unknown) => this.error.set(errorText(error, 'The programme could not be loaded.'));
    this.api.settings().then((settings) => this.settings.set(settings), failed);
    this.api.rules().then((rules) => this.rules.set(rules), failed);
    this.api.budgets().then((budgets) => this.budgets.set(budgets), failed);
    inject(OrgStructureApi)
      .active('departments')
      .then((departments) => this.departments.set(departmentOptions(departments)), () => undefined);
  }

  protected patchSettings(change: Partial<RewardSettings>): void {
    this.settings.update((settings) => (settings ? { ...settings, ...change } : settings));
  }

  protected async saveSettings(): Promise<void> {
    const settings = this.settings();
    if (!settings) return;
    try {
      this.settings.set(await this.api.saveSettings(settings));
      this.error.set(null);
      this.notice.set('Settings saved.');
    } catch (error) {
      this.error.set(errorText(error, 'The settings could not be saved.'));
    }
  }

  protected patchRule(change: Partial<RewardRuleInput>): void {
    this.ruleForm.update((form) => ({ ...form, ...change }));
  }

  protected editRule(rule: RewardRuleItem | null): void {
    this.ruleEditing.set(rule);
    this.ruleForm.set(rule ? { name: rule.name, trigger: rule.trigger, points: rule.points, threshold: rule.threshold, perYear: rule.perYear, message: rule.message, isActive: rule.isActive } : NEW_RULE);
    this.formError.set(null);
    this.ruleOpen.set(true);
  }

  protected saveRule(): Promise<void> {
    return this.run(async () => {
      this.rules.set(await this.api.saveRule(this.ruleEditing()?.id ?? null, this.ruleForm()));
      this.ruleOpen.set(false);
      this.notice.set('Rule saved.');
    });
  }

  protected openBudget(): void {
    this.budgetDepartment.set('');
    this.budgetPoints.set(10000);
    this.formError.set(null);
    this.budgetOpen.set(true);
  }

  protected saveBudget(): Promise<void> {
    return this.run(async () => {
      this.budgets.set(await this.api.saveBudget({ year: this.year, departmentId: this.budgetDepartment() || null, points: this.budgetPoints() }));
      this.budgetOpen.set(false);
      this.notice.set('Budget saved.');
    });
  }

  protected openAdjust(): void {
    this.adjustEmployee.set(null);
    this.adjustPoints.set(0);
    this.adjustNote.set('');
    this.formError.set(null);
    this.adjustOpen.set(true);
  }

  protected adjust(): Promise<void> {
    return this.run(async () => {
      await this.api.adjust(this.adjustEmployee() ?? '', this.adjustPoints(), this.adjustNote().trim());
      this.adjustOpen.set(false);
      this.notice.set('Points adjusted.');
    });
  }

  private async run(work: () => Promise<void>): Promise<void> {
    this.busy.set(true);
    this.formError.set(null);
    try {
      await work();
    } catch (error) {
      this.formError.set(errorText(error, 'That did not work.'));
    } finally {
      this.busy.set(false);
    }
  }
}
