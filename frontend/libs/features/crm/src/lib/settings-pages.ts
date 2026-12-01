import { ChangeDetectionStrategy, Component, ViewEncapsulation, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { EmployeeSelect } from '@gggs/shared/employee-reference';
import { FormDialog, Skeleton } from '@gggs/shared/ui';
import { CrmApi } from './crm-api';
import type { CrmSettings, ScoringRule, ScoringRuleKind, StageInput, StageItem } from './crm-models';
import { CrmChip, RULE_KIND_LABEL, errorText } from './crm-shared';

const RULE_KINDS: readonly ScoringRuleKind[] = ['TitleContains', 'CompanySizeAtLeast', 'SourceIs', 'FreeEmailDomain', 'Signal'];

/** CRM settings › Pipeline stages: the open stages in order with their probabilities, and the CRM's general settings. */
@Component({
  selector: 'gggs-crm-stages-page',
  imports: [FormsModule, Skeleton],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-doc.css', './styles/crm-edit.css'],
  template: `
    <div class="crm">
      <div class="crm-head">
        <div><h1>Pipeline stages</h1><p>Deals move through the open stages in this order; the probability weights the pipeline and decides commit (70%+) and best case (50%+). Won and Lost are always there.</p></div>
        @if (canManage) {
          <div class="crm-acts"><button type="button" class="btn btn--primary" [disabled]="busy()" (click)="save()">Save stages</button></div>
        }
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (saved()) {
        <p class="alert alert--success" role="status">Saved.</p>
      }
      @if (stages().length) {
        <section class="crm-card">
          <h3>Open stages</h3>
          <div class="crm-edit">
            @for (stage of open(); track $index; let i = $index; let last = $last) {
              <div class="crm-edit-row" style="grid-template-columns: auto minmax(0, 2fr) 7rem 3rem auto">
                <span class="crm-acts">
                  <button type="button" class="btn btn--sm btn--ghost" [disabled]="i === 0 || !canManage" (click)="moveStage(i, -1)" aria-label="Move up"><i class="pi pi-arrow-up" aria-hidden="true"></i></button>
                  <button type="button" class="btn btn--sm btn--ghost" [disabled]="last || !canManage" (click)="moveStage(i, 1)" aria-label="Move down"><i class="pi pi-arrow-down" aria-hidden="true"></i></button>
                </span>
                <input type="text" maxlength="60" [disabled]="!canManage" [ngModel]="stage.name" (ngModelChange)="setStage(stage, { name: $event })" aria-label="Stage name" />
                <input type="number" min="0" max="99" [disabled]="!canManage" [ngModel]="stage.probability" (ngModelChange)="setStage(stage, { probability: +$event || 0 })" aria-label="Probability %" />
                <input type="color" class="crm-swatch" [disabled]="!canManage" [ngModel]="stage.colour" (ngModelChange)="setStage(stage, { colour: $event })" aria-label="Colour" />
                <button type="button" class="btn btn--sm" [disabled]="!canManage || dealsIn(stage) > 0" [title]="dealsIn(stage) ? 'Move its ' + dealsIn(stage) + ' deals first' : 'Remove'" (click)="removeStage(stage)">Remove</button>
              </div>
            }
            @if (canManage) {
              <div><button type="button" class="btn btn--sm" (click)="addStage()"><i class="pi pi-plus" aria-hidden="true"></i> Add a stage</button></div>
            }
          </div>
        </section>
        <section class="crm-card">
          <h3>Closed stages</h3>
          <div class="crm-edit">
            @for (stage of closed(); track stage.kind) {
              <div class="crm-edit-row" style="grid-template-columns: minmax(0, 2fr) 7rem 3rem">
                <input type="text" maxlength="60" [disabled]="!canManage" [ngModel]="stage.name" (ngModelChange)="setStage(stage, { name: $event })" [attr.aria-label]="stage.kind + ' stage name'" />
                <span class="crm-muted">{{ stage.kind === 'Won' ? '100%' : '0%' }}</span>
                <input type="color" class="crm-swatch" [disabled]="!canManage" [ngModel]="stage.colour" (ngModelChange)="setStage(stage, { colour: $event })" aria-label="Colour" />
              </div>
            }
          </div>
        </section>
        @if (settings(); as s) {
          <section class="crm-card">
            <h3>General <button type="button" class="btn btn--sm" [disabled]="!canManage || busy()" (click)="saveSettings()">Save</button></h3>
            <div class="form-grid">
              <label class="field"><span class="field__label">Currency for totals</span><input type="text" maxlength="3" [disabled]="!canManage" [(ngModel)]="s.currency" /></label>
              <label class="field"><span class="field__label">Discount above this needs approval (%)</span><input type="number" min="0" max="100" [disabled]="!canManage" [(ngModel)]="s.discountLimitPercent" /></label>
              <label class="field">
                <span class="field__label">Financial year starts in</span>
                <select [disabled]="!canManage" [(ngModel)]="s.fiscalYearStartMonth">@for (m of months; track $index) {<option [ngValue]="$index + 1">{{ m }}</option>}</select>
              </label>
            </div>
          </section>
        }
      } @else if (!error()) {
        <gggs-skeleton [lines]="8" />
      }
    </div>
  `,
})
export class CrmStagesPage {
  private readonly api = inject(CrmApi);
  protected readonly canManage = inject(PermissionStore).has('crm.settings.manage');
  protected readonly months = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
  protected readonly stages = signal<readonly (StageInput & { dealCount: number })[]>([]);
  protected readonly settings = signal<{ -readonly [K in keyof CrmSettings]: CrmSettings[K] } | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly saved = signal(false);
  protected readonly busy = signal(false);
  protected readonly open = computed(() => this.stages().filter((stage) => stage.kind === 'Open'));
  protected readonly closed = computed(() => this.stages().filter((stage) => stage.kind !== 'Open'));

  constructor() {
    void this.load();
  }

  private async load(): Promise<void> {
    try {
      const options = await this.api.options(true);
      this.show(options.stages);
      this.settings.set({ ...options.settings });
    } catch (error) {
      this.error.set(errorText(error, 'The stages could not be loaded.'));
    }
  }

  private show(stages: readonly StageItem[]): void {
    this.stages.set(stages.map((stage) => ({ id: stage.id, name: stage.name, probability: stage.probability, colour: stage.colour, kind: stage.kind, dealCount: stage.dealCount })));
  }

  protected dealsIn(stage: { dealCount: number }): number {
    return stage.dealCount;
  }

  protected setStage(stage: StageInput, change: Partial<StageInput>): void {
    this.stages.update((list) => list.map((item) => (item === stage ? { ...item, ...change } : item)));
    this.saved.set(false);
  }

  protected moveStage(index: number, by: number): void {
    const open = [...this.open()];
    const [moved] = open.splice(index, 1);
    if (moved) {
      open.splice(index + by, 0, moved);
    }

    this.stages.set([...open, ...this.closed()]);
  }

  protected addStage(): void {
    this.stages.set([...this.open(), { id: null, name: 'New stage', probability: 50, colour: '#0EA5E9', kind: 'Open', dealCount: 0 }, ...this.closed()]);
  }

  protected removeStage(stage: StageInput): void {
    this.stages.update((list) => list.filter((item) => item !== stage));
  }

  protected async save(): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      this.show(await this.api.saveStages(this.stages().map((stage) => ({ id: stage.id, name: stage.name, probability: stage.probability, colour: stage.colour, kind: stage.kind }))));
      this.api.forgetOptions();
      this.saved.set(true);
    } catch (error) {
      this.error.set(errorText(error, 'The stages could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected async saveSettings(): Promise<void> {
    const s = this.settings();
    if (!s) {
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    try {
      this.settings.set({ ...(await this.api.saveSettings({ ...s, discountLimitPercent: +s.discountLimitPercent, currency: s.currency.toUpperCase() })) });
      this.api.forgetOptions();
      this.saved.set(true);
    } catch (error) {
      this.error.set(errorText(error, 'The settings could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }
}

/** CRM settings › Lead scoring: the rules that add up to a lead's score, and when a lead counts as hot. */
@Component({
  selector: 'gggs-crm-scoring-page',
  imports: [FormsModule, Skeleton],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-doc.css', './styles/crm-edit.css'],
  template: `
    <div class="crm">
      <div class="crm-head">
        <div><h1>Lead scoring</h1><p>A lead's score is the points of every rule it matches, 0 to 100. Signal rules are ticked by reps on the lead (visited pricing, opened emails); the rest are read from the lead and its company.</p></div>
        @if (canManage) {
          <div class="crm-acts"><button type="button" class="btn btn--primary" [disabled]="busy()" (click)="save()">Save scoring</button></div>
        }
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (saved()) {
        <p class="alert alert--success" role="status">Saved. Every lead's score now follows these rules.</p>
      }
      @if (loaded()) {
        <section class="crm-card">
          <h3>Hot lead</h3>
          <label class="field" style="max-width: 14rem"><span class="field__label">A lead is hot from</span><input type="number" min="1" max="100" [disabled]="!canManage" [(ngModel)]="hot" /></label>
        </section>
        <section class="crm-card">
          <h3>Rules</h3>
          <div class="crm-edit">
            @for (rule of rules(); track $index; let i = $index) {
              <div class="crm-edit-row" style="grid-template-columns: auto 12rem minmax(0, 1.4fr) minmax(0, 1fr) 5.5rem auto">
                <input type="checkbox" [disabled]="!canManage" [ngModel]="rule.enabled" (ngModelChange)="set(i, { enabled: $event })" aria-label="Use this rule" />
                <select [disabled]="!canManage" [ngModel]="rule.kind" (ngModelChange)="set(i, { kind: $event })" aria-label="Kind">@for (kind of kinds; track kind) {<option [value]="kind">{{ kindLabel[kind] }}</option>}</select>
                <input type="text" maxlength="200" [disabled]="!canManage" [ngModel]="rule.label" (ngModelChange)="set(i, { label: $event })" aria-label="Label" />
                <input type="text" maxlength="200" [disabled]="!canManage || !needsValue(rule.kind)" [placeholder]="hint(rule.kind)" [ngModel]="rule.value ?? ''" (ngModelChange)="set(i, { value: $event })" aria-label="Looks for" />
                <input type="number" min="-100" max="100" [disabled]="!canManage" [ngModel]="rule.points" (ngModelChange)="set(i, { points: +$event || 0 })" aria-label="Points" />
                @if (canManage) {
                  <button type="button" class="btn btn--sm btn--ghost" (click)="remove(i)" aria-label="Remove rule"><i class="pi pi-times" aria-hidden="true"></i></button>
                }
              </div>
            }
            @if (canManage) {
              <div><button type="button" class="btn btn--sm" (click)="add()"><i class="pi pi-plus" aria-hidden="true"></i> Add a rule</button></div>
            }
          </div>
        </section>
      } @else if (!error()) {
        <gggs-skeleton [lines]="8" />
      }
    </div>
  `,
})
export class CrmScoringPage {
  private readonly api = inject(CrmApi);
  protected readonly canManage = inject(PermissionStore).has('crm.settings.manage');
  protected readonly kinds = RULE_KINDS;
  protected readonly kindLabel = RULE_KIND_LABEL;
  protected readonly rules = signal<readonly ScoringRule[]>([]);
  protected readonly loaded = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly saved = signal(false);
  protected readonly busy = signal(false);
  protected hot = 60;

  constructor() {
    this.api.scoring().then((view) => {
      this.rules.set(view.rules);
      this.hot = view.hotThreshold;
      this.loaded.set(true);
    }, (error: unknown) => this.error.set(errorText(error, 'The scoring rules could not be loaded.')));
  }

  protected needsValue(kind: ScoringRuleKind): boolean {
    return kind !== 'FreeEmailDomain';
  }

  protected hint(kind: ScoringRuleKind): string {
    return { TitleContains: 'director, head, cto', CompanySizeAtLeast: '200', SourceIs: 'referral, partner', Signal: 'pricing', FreeEmailDomain: '' }[kind];
  }

  protected set(index: number, change: Partial<ScoringRule>): void {
    this.rules.update((rules) => rules.map((rule, i) => (i === index ? { ...rule, ...change } : rule)));
    this.saved.set(false);
  }

  protected add(): void {
    this.rules.update((rules) => [...rules, { id: null, kind: 'Signal', label: 'Asked for a demo', value: 'demo', points: 15, enabled: true }]);
  }

  protected remove(index: number): void {
    this.rules.update((rules) => rules.filter((_, i) => i !== index));
  }

  protected async save(): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      const view = await this.api.saveScoring({ hotThreshold: +this.hot || 60, rules: this.rules().map((rule) => ({ ...rule, value: this.needsValue(rule.kind) ? rule.value : null })) });
      this.rules.set(view.rules);
      this.hot = view.hotThreshold;
      this.api.forgetOptions();
      this.saved.set(true);
    } catch (error) {
      this.error.set(errorText(error, 'The scoring could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }
}

/** CRM settings › Connections: what the CRM talks to, and what is still to come. */
@Component({
  selector: 'gggs-crm-connections-page',
  imports: [RouterLink, CrmChip],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-doc.css', './styles/crm-edit.css'],
  template: `
    <div class="crm">
      <div class="crm-head"><div><h1>Connections</h1><p>What the CRM uses from the rest of the system, and the channels planned for a later phase.</p></div></div>
      <div class="crm-g3">
        @for (item of live; track item.name) {
          <section class="crm-tile">
            <h3>{{ item.name }} <gggs-crm-chip label="In use" tone="ok" /></h3>
            <p>{{ item.text }}</p>
            <div><a class="btn btn--sm" [routerLink]="item.link">Open</a></div>
          </section>
        }
        @for (item of later; track item.name) {
          <section class="crm-tile">
            <h3>{{ item.name }} <gggs-crm-chip label="Later phase" /></h3>
            <p>{{ item.text }}</p>
          </section>
        }
      </div>
    </div>
  `,
})
export class CrmConnectionsPage {
  protected readonly live = [
    { name: 'Approvals', text: 'Estimate sign-off and proposal discounts above the limit go to the Approvals inbox and its workflow definitions.', link: '/approvals' },
    { name: 'Sales bookings', text: 'A won deal opens Add booking filled in; approving the booking creates the customer and project and links them to the deal.', link: '/sales/bookings' },
    { name: 'Customers', text: 'Every ERP customer has its company here; a company linked to a customer opens it in Customers.', link: '/clients' },
    { name: 'Roles and access', text: 'CRM permissions and their data scope are set on roles, with the rest of the system.', link: '/admin/roles' },
    { name: 'Email senders and templates', text: 'Campaign and sequence emails are sent from Studio’s senders using its templates.', link: '/studio/email-senders' },
  ];

  protected readonly later = [
    { name: 'Mailbox sync', text: 'Log emails with customers on their deals automatically, from Gmail or Outlook.' },
    { name: 'Telephony', text: 'Click to call, call recording and calls logged on their own.' },
    { name: 'WhatsApp Business', text: 'Send approved templates and keep the chat on the lead.' },
    { name: 'E-signature', text: 'Send proposals and contracts for signature.' },
    { name: 'Website forms and public API', text: 'Enquiries from the website straight into the inbound queue; deals and leads to other systems.' },
  ];
}
