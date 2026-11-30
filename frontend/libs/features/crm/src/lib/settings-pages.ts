import { ChangeDetectionStrategy, Component, ViewEncapsulation, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { EmployeeSelect } from '@gggs/shared/employee-reference';
import { FormDialog, Skeleton } from '@gggs/shared/ui';
import { CrmApi } from './crm-api';
import type { CrmSettings, ScoringRule, ScoringRuleKind, SlaItem, StageInput, StageItem, TerritoryItem } from './crm-models';
import { CrmChip, RULE_KIND_LABEL, errorText } from './crm-shared';

const RULE_KINDS: readonly ScoringRuleKind[] = ['TitleContains', 'CompanySizeAtLeast', 'SourceIs', 'FreeEmailDomain', 'InTerritory', 'Signal'];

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
    return kind !== 'FreeEmailDomain' && kind !== 'InTerritory';
  }

  protected hint(kind: ScoringRuleKind): string {
    return { TitleContains: 'director, head, cto', CompanySizeAtLeast: '200', SourceIs: 'referral, partner', Signal: 'pricing', FreeEmailDomain: '', InTerritory: '' }[kind];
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

/** CRM settings › Territories: the places each covers and who owns it; who sees what is set on roles. */
@Component({
  selector: 'gggs-crm-territories-page',
  imports: [FormsModule, RouterLink, Skeleton, FormDialog, EmployeeSelect],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css'],
  template: `
    <div class="crm">
      <div class="crm-head">
        <div><h1>Territories</h1><p>New and imported companies whose city or country a territory lists are put in it. Lead scoring can reward companies in a territory.</p></div>
        @if (canManage) {
          <div class="crm-acts"><button type="button" class="btn btn--primary" (click)="edit(null)"><i class="pi pi-plus" aria-hidden="true"></i> Add territory</button></div>
        }
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (rows(); as list) {
        <div class="table-wrap">
          <table class="table crm-table">
            <thead><tr><th>Territory</th><th>Covers</th><th>Owner</th><th class="crm-r">Companies</th><th><span class="sr-only">Actions</span></th></tr></thead>
            <tbody>
              @for (row of list; track row.id) {
                <tr>
                  <td><b>{{ row.name }}</b></td><td>{{ row.covers || '—' }}</td><td>{{ row.ownerName ?? '—' }}</td><td class="crm-r">{{ row.companyCount }}</td>
                  <td class="crm-r">@if (canManage) {<button type="button" class="btn btn--sm" (click)="edit(row)">Edit</button><button type="button" class="btn btn--sm btn--ghost" (click)="remove(row)" aria-label="Delete territory"><i class="pi pi-trash" aria-hidden="true"></i></button>}</td>
                </tr>
              } @empty {
                <tr><td colspan="5" class="crm-empty">No territories yet.</td></tr>
              }
            </tbody>
          </table>
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="5" />
      }
      <section class="crm-card">
        <h3>Who sees which records</h3>
        <p style="margin: 0 0 0.6rem">Each CRM permission on a role has a data scope: <b>Own</b> (records one owns), a <b>reports</b> scope (the team's too) or <b>Tenant</b> (everyone's). Set it next to the CRM permissions on the role.</p>
        <a class="btn btn--sm" routerLink="/admin/roles">Open Settings › Roles</a>
      </section>
    </div>
    <gggs-form-dialog [(visible)]="open" [title]="editing() ? 'Edit territory' : 'Add a territory'" [busy]="busy()" [error]="formError()" (save)="save()">
      <div class="form-grid">
        <label class="field form-grid__full"><span class="field__label field__label--required">Name</span><input type="text" maxlength="100" [(ngModel)]="name" name="name" /></label>
        <label class="field form-grid__full"><span class="field__label">Covers (cities, states or countries, comma-separated)</span><input type="text" maxlength="1000" [(ngModel)]="covers" name="covers" placeholder="Mumbai, Pune, Ahmedabad" /></label>
        <label class="field form-grid__full"><span class="field__label">Owner</span><gggs-employee-select [(ngModel)]="owner" name="owner" /></label>
      </div>
    </gggs-form-dialog>
  `,
})
export class CrmTerritoriesPage {
  private readonly api = inject(CrmApi);
  protected readonly canManage = inject(PermissionStore).has('crm.settings.manage');
  protected readonly rows = signal<readonly TerritoryItem[] | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly formError = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly open = signal(false);
  protected readonly editing = signal<TerritoryItem | null>(null);
  protected name = '';
  protected covers = '';
  protected owner: string | null = null;

  constructor() {
    this.api.territories().then((rows) => this.rows.set(rows), (error: unknown) => this.error.set(errorText(error, 'The territories could not be loaded.')));
  }

  protected edit(row: TerritoryItem | null): void {
    this.editing.set(row);
    this.name = row?.name ?? '';
    this.covers = row?.covers ?? '';
    this.owner = row?.ownerEmployeeId ?? null;
    this.formError.set(null);
    this.open.set(true);
  }

  protected async save(): Promise<void> {
    if (!this.name.trim()) {
      this.formError.set('Give the territory a name.');
      return;
    }

    this.busy.set(true);
    try {
      this.rows.set(await this.api.saveTerritory(this.editing()?.id ?? null, { name: this.name.trim(), covers: this.covers || null, ownerEmployeeId: this.owner }));
      this.api.forgetOptions();
      this.open.set(false);
    } catch (error) {
      this.formError.set(errorText(error, 'The territory could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected async remove(row: TerritoryItem): Promise<void> {
    try {
      this.rows.set(await this.api.deleteTerritory(row.id));
      this.api.forgetOptions();
    } catch (error) {
      this.error.set(errorText(error, 'The territory could not be deleted.'));
    }
  }
}

/** CRM settings › SLA policies: how fast customer tickets of each priority are answered and resolved. */
@Component({
  selector: 'gggs-crm-sla-page',
  imports: [FormsModule, Skeleton],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css'],
  template: `
    <div class="crm">
      <div class="crm-head">
        <div><h1>SLA policies</h1><p>A new ticket takes its deadlines from its priority. Business hours run Monday to Friday, 9:00 to 18:00 in the organisation's time zone; holidays are not taken out yet.</p></div>
        @if (canManage) {
          <div class="crm-acts"><button type="button" class="btn btn--primary" [disabled]="busy()" (click)="save()">Save policies</button></div>
        }
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (saved()) {
        <p class="alert alert--success" role="status">Saved. New tickets use these deadlines.</p>
      }
      @if (rows().length) {
        <div class="table-wrap">
          <table class="table crm-table">
            <thead><tr><th>Priority</th><th>First response (minutes)</th><th>Resolution (minutes)</th><th>Clock runs</th></tr></thead>
            <tbody>
              @for (row of rows(); track row.priority; let i = $index) {
                <tr>
                  <td><b>{{ row.priority }}</b></td>
                  <td><input type="number" min="1" style="width: 8rem" [disabled]="!canManage" [ngModel]="row.firstResponseMinutes" (ngModelChange)="set(i, { firstResponseMinutes: +$event || 1 })" [attr.aria-label]="row.priority + ' first response'" /> <span class="crm-muted">{{ span(row.firstResponseMinutes) }}</span></td>
                  <td><input type="number" min="1" style="width: 8rem" [disabled]="!canManage" [ngModel]="row.resolutionMinutes" (ngModelChange)="set(i, { resolutionMinutes: +$event || 1 })" [attr.aria-label]="row.priority + ' resolution'" /> <span class="crm-muted">{{ span(row.resolutionMinutes) }}</span></td>
                  <td><select [disabled]="!canManage" [ngModel]="row.businessHoursOnly" (ngModelChange)="set(i, { businessHoursOnly: $event })" [attr.aria-label]="row.priority + ' clock'"><option [ngValue]="true">Business hours</option><option [ngValue]="false">Around the clock</option></select></td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="4" />
      }
    </div>
  `,
})
export class CrmSlaPage {
  private readonly api = inject(CrmApi);
  protected readonly canManage = inject(PermissionStore).has('crm.settings.manage');
  protected readonly rows = signal<readonly SlaItem[]>([]);
  protected readonly error = signal<string | null>(null);
  protected readonly saved = signal(false);
  protected readonly busy = signal(false);

  constructor() {
    this.api.sla().then((rows) => this.rows.set(rows), (error: unknown) => this.error.set(errorText(error, 'The SLA policies could not be loaded.')));
  }

  protected span(minutes: number): string {
    return minutes < 60 ? `${minutes} min` : minutes % 60 === 0 ? `${minutes / 60} h` : `${(minutes / 60).toFixed(1)} h`;
  }

  protected set(index: number, change: Partial<SlaItem>): void {
    this.rows.update((rows) => rows.map((row, i) => (i === index ? { ...row, ...change } : row)));
    this.saved.set(false);
  }

  protected async save(): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      this.rows.set(await this.api.saveSla(this.rows()));
      this.saved.set(true);
    } catch (error) {
      this.error.set(errorText(error, 'The policies could not be saved.'));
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
