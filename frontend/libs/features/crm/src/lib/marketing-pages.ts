import { ChangeDetectionStrategy, Component, ViewEncapsulation, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { PermissionStore } from '@gggs/core/permissions';
import { EmployeeSelect } from '@gggs/shared/employee-reference';
import { FormDialog, Skeleton } from '@gggs/shared/ui';
import { CrmApi } from './crm-api';
import type { CampaignDetail, CampaignInput, CampaignRow, SequenceItem, SequenceStep, SuppressionItem } from './crm-models';
import {
  CAMPAIGN_STATUSES, CAMPAIGN_TYPES, CAMPAIGN_TYPE_LABEL, CrmChip, STEP_KINDS, errorText, shortDate,
} from './crm-shared';

/** Adding or editing a campaign; reach, opens and clicks are what the channel reported. */
@Component({
  selector: 'gggs-crm-campaign-dialog',
  imports: [FormsModule, FormDialog, EmployeeSelect],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <gggs-form-dialog [(visible)]="visible" [title]="campaign() ? 'Edit campaign' : 'New campaign'" size="lg" [busy]="busy()" [error]="error()" (save)="save()">
      <div class="form-grid">
        <label class="field form-grid__full"><span class="field__label field__label--required">Name</span><input type="text" maxlength="200" [(ngModel)]="form.name" name="name" /></label>
        <label class="field"><span class="field__label">Type</span><select [(ngModel)]="form.type" name="type">@for (item of types; track item) {<option [value]="item">{{ typeLabel[item] }}</option>}</select></label>
        <label class="field"><span class="field__label">Status</span><select [(ngModel)]="form.status" name="status">@for (item of statuses; track item) {<option [value]="item">{{ item }}</option>}</select></label>
        <label class="field"><span class="field__label">Starts</span><input type="date" [(ngModel)]="form.startOn" name="start" /></label>
        <label class="field"><span class="field__label">Ends</span><input type="date" [(ngModel)]="form.endOn" name="end" /></label>
        <label class="field"><span class="field__label">Budget</span><input type="number" min="0" [(ngModel)]="form.budget" name="budget" /></label>
        <label class="field"><span class="field__label">Owner</span><gggs-employee-select everyone [(ngModel)]="form.ownerEmployeeId" name="owner" /></label>
        <label class="field"><span class="field__label">People reached</span><input type="number" min="0" [(ngModel)]="form.reached" name="reached" /></label>
        <label class="field"><span class="field__label">Opened or attended</span><input type="number" min="0" [(ngModel)]="form.opened" name="opened" /></label>
        <label class="field"><span class="field__label">Clicked or engaged</span><input type="number" min="0" [(ngModel)]="form.clicked" name="clicked" /></label>
        <label class="field form-grid__full"><span class="field__label">Description</span><textarea rows="3" maxlength="2000" [(ngModel)]="form.description" name="description"></textarea></label>
      </div>
    </gggs-form-dialog>
  `,
})
export class CrmCampaignDialog {
  private readonly api = inject(CrmApi);
  readonly visible = signal(false);
  readonly campaign = signal<CampaignRow | null>(null);
  readonly onSaved = signal<((detail: CampaignDetail) => void) | null>(null);
  protected readonly types = CAMPAIGN_TYPES;
  protected readonly typeLabel = CAMPAIGN_TYPE_LABEL;
  protected readonly statuses = CAMPAIGN_STATUSES;
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected form: { -readonly [K in keyof CampaignInput]: CampaignInput[K] } = blankCampaign();

  open(campaign: CampaignRow | null, saved: (detail: CampaignDetail) => void): void {
    this.campaign.set(campaign);
    this.form = campaign
      ? { name: campaign.name, type: campaign.type, status: campaign.status, ownerEmployeeId: campaign.ownerEmployeeId, startOn: campaign.startOn, endOn: campaign.endOn, budget: campaign.budget, reached: campaign.reached, opened: campaign.opened, clicked: campaign.clicked, description: campaign.description }
      : blankCampaign();
    this.onSaved.set(saved);
    this.error.set(null);
    this.visible.set(true);
  }

  protected async save(): Promise<void> {
    if (!this.form.name?.trim()) {
      this.error.set('Give the campaign a name.');
      return;
    }

    this.busy.set(true);
    try {
      const saved = await this.api.saveCampaign(this.campaign()?.id ?? null, { ...this.form, startOn: this.form.startOn || null, endOn: this.form.endOn || null, budget: +this.form.budget || 0, reached: +this.form.reached || 0, opened: +this.form.opened || 0, clicked: +this.form.clicked || 0 });
      this.visible.set(false);
      this.api.forgetOptions();
      this.onSaved()?.(saved);
    } catch (error) {
      this.error.set(errorText(error, 'The campaign could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }
}

function blankCampaign(): { -readonly [K in keyof CampaignInput]: CampaignInput[K] } {
  return { name: '', type: 'Email', status: 'Planned', ownerEmployeeId: null, startOn: null, endOn: null, budget: 0, reached: 0, opened: 0, clicked: 0, description: null };
}

/** Marketing › Sequences: cadences of touches; each due step becomes a task for the lead's owner. */
@Component({
  selector: 'gggs-crm-sequences-page',
  imports: [FormsModule, Skeleton, FormDialog, CrmChip],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-doc.css', './styles/crm-edit.css'],
  template: `
    <div class="crm">
      <div class="crm-head">
        <div><h1>Sequences</h1><p>Start one from a lead. Each morning the due steps become tasks for the lead's owner, email included; a lead leaves the sequence when they reply.</p></div>
        @if (canManage) {
          <div class="crm-acts"><button type="button" class="btn btn--primary" (click)="edit(null)"><i class="pi pi-plus" aria-hidden="true"></i> New sequence</button></div>
        }
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (rows(); as list) {
        <div class="crm-g3">
          @for (row of list; track row.id) {
            <section class="crm-tile">
              <h3>{{ row.name }} <gggs-crm-chip [label]="row.active ? 'Active' : 'Paused'" [tone]="row.active ? 'ok' : ''" /></h3>
              <p>{{ row.enrolled }} in it now · {{ row.replied }} replied · {{ row.replyRate }}% reply rate</p>
              <ol class="crm-seq">
                @for (step of row.steps; track $index) {
                  <li><b>Day {{ step.day }}</b><div><b>{{ step.kind }}</b><span class="crm-sub">{{ step.text }}</span></div></li>
                }
              </ol>
              @if (canManage) {
                <div><button type="button" class="btn btn--sm" (click)="edit(row)">Edit</button></div>
              }
            </section>
          } @empty {
            <div class="crm-card crm-empty">No sequences yet.</div>
          }
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="6" />
      }
    </div>
    <gggs-form-dialog [(visible)]="open" [title]="editing() ? 'Edit sequence' : 'New sequence'" size="lg" [busy]="busy()" [error]="formError()" (save)="save()">
      <div class="form-grid">
        <label class="field"><span class="field__label field__label--required">Name</span><input type="text" maxlength="200" [(ngModel)]="name" name="name" /></label>
        <label class="field"><span class="field__label">Running</span><select [(ngModel)]="active" name="active"><option [ngValue]="true">Active</option><option [ngValue]="false">Paused</option></select></label>
        <div class="field form-grid__full">
          <span class="field__label">Steps</span>
          <div class="crm-edit">
            @for (step of steps(); track $index; let i = $index) {
              <div class="crm-edit-row" style="grid-template-columns: 5rem 8rem minmax(0, 1fr) auto">
                <input type="number" min="0" max="365" [ngModel]="step.day" (ngModelChange)="setStep(i, { day: +$event || 0 })" [attr.aria-label]="'Day of step ' + (i + 1)" />
                <select [ngModel]="step.kind" (ngModelChange)="setStep(i, { kind: $event })" [attr.aria-label]="'Kind of step ' + (i + 1)">@for (kind of kinds; track kind) {<option [value]="kind">{{ kind }}</option>}</select>
                <input type="text" maxlength="500" [ngModel]="step.text" (ngModelChange)="setStep(i, { text: $event })" [attr.aria-label]="'What to do in step ' + (i + 1)" />
                <button type="button" class="btn btn--sm btn--ghost" (click)="removeStep(i)" aria-label="Remove step"><i class="pi pi-times" aria-hidden="true"></i></button>
              </div>
            }
            <div><button type="button" class="btn btn--sm" (click)="addStep()"><i class="pi pi-plus" aria-hidden="true"></i> Add a step</button></div>
          </div>
        </div>
      </div>
    </gggs-form-dialog>
  `,
})
export class CrmSequencesPage {
  private readonly api = inject(CrmApi);
  protected readonly canManage = inject(PermissionStore).has('crm.campaign.manage');
  protected readonly kinds = STEP_KINDS;
  protected readonly rows = signal<readonly SequenceItem[] | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly formError = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly open = signal(false);
  protected readonly editing = signal<SequenceItem | null>(null);
  protected readonly steps = signal<readonly SequenceStep[]>([]);
  protected name = '';
  protected active = true;

  constructor() {
    this.api.sequences().then((rows) => this.rows.set(rows), (error: unknown) => this.error.set(errorText(error, 'The sequences could not be loaded.')));
  }

  protected edit(row: SequenceItem | null): void {
    this.editing.set(row);
    this.name = row?.name ?? '';
    this.active = row?.active ?? true;
    this.steps.set(row?.steps ?? [{ day: 0, kind: 'Email', text: 'Thank them and share a short case study' }, { day: 3, kind: 'Call', text: 'Call and log the outcome' }]);
    this.formError.set(null);
    this.open.set(true);
  }

  protected setStep(index: number, change: Partial<SequenceStep>): void {
    this.steps.update((steps) => steps.map((step, i) => (i === index ? { ...step, ...change } : step)));
  }

  protected addStep(): void {
    this.steps.update((steps) => [...steps, { day: (steps[steps.length - 1]?.day ?? 0) + 3, kind: 'Email', text: '' }]);
  }

  protected removeStep(index: number): void {
    this.steps.update((steps) => steps.filter((_, i) => i !== index));
  }

  protected async save(): Promise<void> {
    if (!this.name.trim() || this.steps().some((step) => !step.text.trim())) {
      this.formError.set('Give the sequence a name and say what each step does.');
      return;
    }

    this.busy.set(true);
    try {
      this.rows.set(await this.api.saveSequence(this.editing()?.id ?? null, { name: this.name.trim(), description: null, steps: this.steps(), active: this.active }));
      this.api.forgetOptions();
      this.open.set(false);
    } catch (error) {
      this.formError.set(errorText(error, 'The sequence could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }
}

/** Marketing › Suppression list: addresses and domains no campaign or sequence may reach. */
@Component({
  selector: 'gggs-crm-suppression-page',
  imports: [FormsModule, Skeleton, CrmChip],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-flow.css'],
  template: `
    <div class="crm">
      <div class="crm-head"><div><h1>Suppression list</h1><p>People and domains that are never emailed by a campaign or a sequence. Unsubscribes and addresses that bounce are added on their own; an unsubscribe can only be undone by the person.</p></div></div>
      @if (canManage) {
        <section class="crm-card">
          <h3>Add to the list</h3>
          <div class="crm-log" style="grid-template-columns: minmax(0, 1fr) 14rem auto">
            <input type="text" placeholder="name@example.com or example.com" [(ngModel)]="value" aria-label="Email or domain" />
            <select [(ngModel)]="reason" aria-label="Reason">@for (item of reasons; track item) {<option [value]="item">{{ item }}</option>}</select>
            <button type="button" class="btn btn--primary" [disabled]="busy()" (click)="add()">Add</button>
          </div>
        </section>
      }
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (rows(); as list) {
        <div class="crm-filters">
          @for (item of filters(); track item.label) {
            <button type="button" class="crm-pill" [attr.aria-pressed]="filter() === item.label" (click)="filter.set(item.label)">{{ item.label }} {{ item.count }}</button>
          }
          <input class="grow" type="search" placeholder="Search" [(ngModel)]="search" aria-label="Search the list" />
        </div>
        <div class="table-wrap">
          <table class="table crm-table">
            <thead><tr><th>Email or domain</th><th>Why</th><th>From</th><th>Added</th><th><span class="sr-only">Remove</span></th></tr></thead>
            <tbody>
              @for (row of shown(list); track row.id) {
                <tr>
                  <td><b>{{ row.value }}</b>@if (!row.value.includes('@')) { <span class="crm-sub" style="display: inline">whole domain</span>}</td>
                  <td><gggs-crm-chip [label]="row.reason" [tone]="row.reason === 'Unsubscribed' ? 'warn' : row.reason === 'Bounced' ? 'bad' : ''" /></td>
                  <td class="crm-sub">{{ row.source ?? '—' }}</td>
                  <td>{{ date(row.addedAt) }}</td>
                  <td class="crm-r">
                    @if (row.permanent) {
                      <span class="crm-sub" title="The person asked. Only they can undo it, by signing up again.">Permanent</span>
                    } @else if (canManage) {
                      <button type="button" class="btn btn--sm btn--ghost" (click)="remove(row)" aria-label="Remove"><i class="pi pi-trash" aria-hidden="true"></i></button>
                    }
                  </td>
                </tr>
              } @empty {
                <tr><td colspan="5" class="crm-empty">Nobody here.</td></tr>
              }
            </tbody>
          </table>
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="5" />
      }
    </div>
  `,
})
export class CrmSuppressionPage {
  private readonly api = inject(CrmApi);
  protected readonly canManage = inject(PermissionStore).hasAny(['crm.campaign.manage', 'crm.lead.manage']);
  // Unsubscribed is the person's own request, recorded by the system when they click the link: not a choice here.
  protected readonly reasons = ['Asked not to be contacted', 'Blocked by hand', 'Competitor domain', 'Legal request', 'Bounced'];
  protected readonly rows = signal<readonly SuppressionItem[] | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly filter = signal('All');
  protected readonly filters = computed(() => {
    const rows = this.rows() ?? [];
    const reasons = [...new Set(rows.map((row) => row.reason))].sort();
    return [{ label: 'All', count: rows.length }, ...reasons.map((reason) => ({ label: reason, count: rows.filter((row) => row.reason === reason).length }))];
  });

  protected value = '';
  protected reason = 'Asked not to be contacted';
  protected search = '';

  protected shown(list: readonly SuppressionItem[]): readonly SuppressionItem[] {
    const term = this.search.trim().toLowerCase();
    return list.filter((row) => (this.filter() === 'All' || row.reason === this.filter()) && (!term || row.value.includes(term) || (row.source ?? '').toLowerCase().includes(term)));
  }

  constructor() {
    this.api.suppressions().then((rows) => this.rows.set(rows), (error: unknown) => this.error.set(errorText(error, 'The list could not be loaded.')));
  }

  protected date(iso: string): string {
    return shortDate(iso);
  }

  protected async add(): Promise<void> {
    if (!this.value.trim()) {
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    try {
      this.rows.set(await this.api.suppress(this.value.trim(), this.reason));
      this.value = '';
    } catch (error) {
      this.error.set(errorText(error, 'It could not be added.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected async remove(row: SuppressionItem): Promise<void> {
    try {
      this.rows.set(await this.api.unsuppress(row.id));
    } catch (error) {
      this.error.set(errorText(error, 'It could not be removed.'));
    }
  }
}
