import { ChangeDetectionStrategy, Component, ViewEncapsulation, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { EmployeeSelect } from '@gggs/shared/employee-reference';
import { FormDialog, Skeleton } from '@gggs/shared/ui';
import { CrmApi } from './crm-api';
import type { AudienceFilter, AudienceItem, AudienceMember, CampaignDetail, CampaignInput, CampaignList, CampaignRow, CrmOptions, LifecycleStage, SequenceItem, SequenceStep, SuppressionItem } from './crm-models';
import {
  CAMPAIGN_STATUSES, CAMPAIGN_TONE, CAMPAIGN_TYPES, CAMPAIGN_TYPE_LABEL, CrmChip, LEAD_LABEL, LEAD_TONE, LIFECYCLE, STEP_KINDS, errorText, fullMoney, money, shortDate,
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
        <label class="field"><span class="field__label">Owner</span><gggs-employee-select [(ngModel)]="form.ownerEmployeeId" name="owner" /></label>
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

/** CRM › Campaigns: each campaign and the leads, deals and pipeline it brought. */
@Component({
  selector: 'gggs-crm-campaigns-page',
  imports: [RouterLink, Skeleton, CrmChip, CrmCampaignDialog],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-doc.css', './styles/crm-edit.css'],
  template: `
    <div class="crm">
      <div class="crm-head">
        <div><h1>Campaigns</h1><p>Leads and deals count when they name the campaign; reach, opens and clicks are what the channel reported. Emails go out through Studio's senders and templates.</p></div>
        @if (canManage) {
          <div class="crm-acts"><button type="button" class="btn btn--primary" (click)="dialog.open(null, openDetail)"><i class="pi pi-plus" aria-hidden="true"></i> New campaign</button></div>
        }
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (list(); as l) {
        <div class="crm-g3">
          @for (row of l.items; track row.id) {
            <a class="crm-tile" [routerLink]="['/crm/campaigns', row.id]" style="text-decoration: none; color: inherit">
              <h3>{{ row.name }} <gggs-crm-chip [label]="row.status" [tone]="tones[row.status]" /></h3>
              <p>{{ typeLabel[row.type] }} · {{ row.ownerName ?? 'No owner' }}{{ row.startOn ? ' · from ' + date(row.startOn) : '' }}</p>
              <div class="crm-counts">
                <div><span class="crm-sub">Leads</span><b>{{ row.leads }}</b></div>
                <div><span class="crm-sub">Pipeline</span><b>{{ money(row.pipeline, l.currency) }}</b></div>
              </div>
            </a>
          } @empty {
            <div class="crm-card crm-empty">No campaigns yet.</div>
          }
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="6" />
      }
    </div>
    <gggs-crm-campaign-dialog #dialog />
  `,
})
export class CrmCampaignsPage {
  private readonly api = inject(CrmApi);
  private readonly router = inject(Router);
  protected readonly canManage = inject(PermissionStore).has('crm.campaign.manage');
  protected readonly tones = CAMPAIGN_TONE;
  protected readonly typeLabel = CAMPAIGN_TYPE_LABEL;
  protected readonly list = signal<CampaignList | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly openDetail = (detail: CampaignDetail): void => void this.router.navigate(['/crm/campaigns', detail.row.id]);

  constructor() {
    this.api.campaigns().then((list) => this.list.set(list), (error: unknown) => this.error.set(errorText(error, 'The campaigns could not be loaded.')));
  }

  protected money(value: number, currency: string): string {
    return money(value, currency);
  }

  protected date(iso: string): string {
    return shortDate(iso);
  }
}

/** A campaign: its funnel from reach to won deals, and what that cost. */
@Component({
  selector: 'gggs-crm-campaign-page',
  imports: [RouterLink, Skeleton, CrmChip, CrmCampaignDialog],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-flow.css', './styles/crm-doc.css', './styles/crm-edit.css'],
  template: `
    <div class="crm">
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (detail(); as d) {
        <div class="crm-head">
          <div>
            <a class="crm-sub" routerLink="/crm/campaigns">← Campaigns</a>
            <h1>{{ d.row.name }}</h1>
            <p>{{ typeLabel[d.row.type] }} · <gggs-crm-chip [label]="d.row.status" [tone]="tones[d.row.status]" /> {{ d.row.description ?? '' }}</p>
          </div>
          @if (canManage) {
            <div class="crm-acts"><button type="button" class="btn" (click)="dialog.open(d.row, reload)"><i class="pi pi-pencil" aria-hidden="true"></i> Edit</button></div>
          }
        </div>
        <div class="crm-kpis">
          <div class="crm-card crm-kpi"><span>Pipeline brought</span><b>{{ money(d.row.pipeline, d.currency) }}</b></div>
          <div class="crm-card crm-kpi"><span>Won</span><b>{{ money(d.row.wonAmount, d.currency) }}</b><span>{{ d.row.wonDeals }} deals</span></div>
          <div class="crm-card crm-kpi"><span>Budget</span><b>{{ money(d.row.budget, d.currency) }}</b></div>
          <div class="crm-card crm-kpi"><span>Cost per lead</span><b>{{ d.row.leads ? full(d.row.budget / d.row.leads, d.currency) : '—' }}</b></div>
          <div class="crm-card crm-kpi"><span>Return on spend</span><b>{{ d.row.budget ? (d.row.pipeline / d.row.budget).toFixed(1) + '×' : '—' }}</b><span>pipeline ÷ budget</span></div>
        </div>
        <section class="crm-card">
          <h3>Funnel</h3>
          <div class="crm-fun">
            @for (step of funnel(); track step.label) {
              <div><span>{{ step.label }}</span><span class="crm-bar"><i [style.width.%]="step.share"></i></span><em>{{ step.value }}</em></div>
            }
          </div>
        </section>
        <div class="crm-g2">
          <section class="crm-card">
            <h3>Leads</h3>
            @for (lead of d.leads; track lead.id) {
              <a class="crm-mini" [routerLink]="['/crm/leads', lead.id]"><b>{{ lead.name }} <gggs-crm-chip [label]="leadLabel[lead.status]" [tone]="leadTone[lead.status]" /></b><span class="crm-sub">{{ lead.title ?? '' }} · {{ lead.companyName ?? '' }}</span></a>
            } @empty {
              <p class="crm-hint">No leads name this campaign yet.</p>
            }
          </section>
          <section class="crm-card">
            <h3>Deals</h3>
            @for (deal of d.deals; track deal.id) {
              <a class="crm-mini" [routerLink]="['/crm/pipeline', deal.id]"><b>{{ deal.name }} <span>{{ money(deal.amount, deal.currency) }}</span></b><span class="crm-sub">{{ deal.companyName }} · {{ deal.stageName }}</span></a>
            } @empty {
              <p class="crm-hint">No deals yet.</p>
            }
          </section>
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="8" />
      }
    </div>
    <gggs-crm-campaign-dialog #dialog />
  `,
})
export class CrmCampaignPage {
  private readonly api = inject(CrmApi);
  readonly id = input.required<string>();
  protected readonly canManage = inject(PermissionStore).has('crm.campaign.manage');
  protected readonly tones = CAMPAIGN_TONE;
  protected readonly typeLabel = CAMPAIGN_TYPE_LABEL;
  protected readonly leadLabel = LEAD_LABEL;
  protected readonly leadTone = LEAD_TONE;
  protected readonly detail = signal<CampaignDetail | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly reload = (detail: CampaignDetail): void => this.detail.set(detail);
  protected readonly funnel = computed(() => {
    const row = this.detail()?.row;
    if (!row) {
      return [];
    }

    const steps = [['Reached', row.reached], ['Opened', row.opened], ['Clicked', row.clicked], ['Became leads', row.leads], ['Became deals', row.deals], ['Won', row.wonDeals]] as const;
    const top = Math.max(1, ...steps.map(([, value]) => value));
    return steps.map(([label, value]) => ({ label, value, share: Math.max(1.5, (value / top) * 100) }));
  });

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => this.api.campaign(id).then((d) => this.detail.set(d), (error: unknown) => this.error.set(errorText(error, 'The campaign could not be loaded.'))));
    });
  }

  protected money(value: number, currency: string): string {
    return money(value, currency);
  }

  protected full(value: number, currency: string): string {
    return fullMoney(value, currency);
  }
}

/** CRM › Audiences: saved segments of contacts, counted live, never including anyone suppressed. */
@Component({
  selector: 'gggs-crm-audiences-page',
  imports: [FormsModule, Skeleton, FormDialog],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css'],
  template: `
    <div class="crm">
      <div class="crm-head">
        <div><h1>Audiences</h1><p>Contacts with an email at the companies that match. Counted each time you open the page; suppressed addresses are left out.</p></div>
        @if (canManage) {
          <div class="crm-acts"><button type="button" class="btn btn--primary" (click)="edit(null)"><i class="pi pi-plus" aria-hidden="true"></i> New audience</button></div>
        }
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (rows(); as list) {
        <div class="table-wrap">
          <table class="table crm-table">
            <thead><tr><th>Audience</th><th>Who is in it</th><th class="crm-r">Contacts</th><th><span class="sr-only">Actions</span></th></tr></thead>
            <tbody>
              @for (row of list; track row.id) {
                <tr>
                  <td><b>{{ row.name }}</b><span class="crm-sub">{{ row.description ?? '' }}</span></td>
                  <td>{{ describe(row.filter) }}</td>
                  <td class="crm-r"><button type="button" class="btn btn--link" (click)="members(row)">{{ row.count }}</button></td>
                  <td class="crm-r">
                    @if (canManage) {
                      <button type="button" class="btn btn--sm" (click)="edit(row)">Edit</button>
                      <button type="button" class="btn btn--sm btn--ghost" (click)="remove(row)" aria-label="Delete audience"><i class="pi pi-trash" aria-hidden="true"></i></button>
                    }
                  </td>
                </tr>
              } @empty {
                <tr><td colspan="4" class="crm-empty">No audiences yet.</td></tr>
              }
            </tbody>
          </table>
        </div>
        @if (shown(); as s) {
          <section class="crm-card">
            <h3>{{ s.name }}: {{ people().length }} contacts <button type="button" class="btn btn--sm" (click)="shown.set(null)">Close</button></h3>
            <div class="table-wrap">
              <table class="table crm-table">
                <thead><tr><th>Name</th><th>Title</th><th>Email</th><th>Company</th></tr></thead>
                <tbody>
                  @for (person of people(); track person.contactId) {
                    <tr><td>{{ person.name }}</td><td>{{ person.title ?? '—' }}</td><td>{{ person.email }}</td><td>{{ person.companyName }}</td></tr>
                  }
                </tbody>
              </table>
            </div>
          </section>
        }
      } @else if (!error()) {
        <gggs-skeleton [lines]="5" />
      }
    </div>
    <gggs-form-dialog [(visible)]="open" [title]="editing() ? 'Edit audience' : 'New audience'" size="lg" [busy]="busy()" [error]="formError()" (save)="save()">
      <div class="form-grid">
        <label class="field form-grid__full"><span class="field__label field__label--required">Name</span><input type="text" maxlength="200" [(ngModel)]="name" name="name" /></label>
        <label class="field form-grid__full"><span class="field__label">Description</span><input type="text" maxlength="1000" [(ngModel)]="description" name="description" /></label>
        <label class="field form-grid__full"><span class="field__label">Industries (comma-separated; empty for any)</span><input type="text" [(ngModel)]="industries" name="industries" list="crm-aud-industries" /></label>
        <datalist id="crm-aud-industries">@for (item of options()?.industries ?? []; track item) {<option [value]="item"></option>}</datalist>
        <label class="field"><span class="field__label">Job title contains (comma-separated)</span><input type="text" [(ngModel)]="title" name="title" placeholder="director, head, cto" /></label>
        <label class="field"><span class="field__label">City</span><input type="text" [(ngModel)]="city" name="city" /></label>
        <fieldset class="field form-grid__full" style="border: 0; padding: 0; margin: 0">
          <legend class="field__label">Lifecycle stages (none for any)</legend>
          <div class="crm-filters">@for (stage of lifecycles; track stage) {<button type="button" class="crm-pill" [attr.aria-pressed]="stages().includes(stage)" (click)="toggleStage(stage)">{{ stage }}</button>}</div>
        </fieldset>
        @if (options()?.territories?.length) {
          <fieldset class="field form-grid__full" style="border: 0; padding: 0; margin: 0">
            <legend class="field__label">Territories (none for any)</legend>
            <div class="crm-filters">@for (item of options()!.territories; track item.id) {<button type="button" class="crm-pill" [attr.aria-pressed]="territories().includes(item.id)" (click)="toggleTerritory(item.id)">{{ item.name }}</button>}</div>
          </fieldset>
        }
      </div>
    </gggs-form-dialog>
  `,
})
export class CrmAudiencesPage {
  private readonly api = inject(CrmApi);
  protected readonly canManage = inject(PermissionStore).has('crm.campaign.manage');
  protected readonly lifecycles = LIFECYCLE;
  protected readonly rows = signal<readonly AudienceItem[] | null>(null);
  protected readonly options = signal<CrmOptions | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly formError = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly open = signal(false);
  protected readonly editing = signal<AudienceItem | null>(null);
  protected readonly shown = signal<AudienceItem | null>(null);
  protected readonly people = signal<readonly AudienceMember[]>([]);
  protected readonly stages = signal<readonly LifecycleStage[]>([]);
  protected readonly territories = signal<readonly string[]>([]);
  protected name = '';
  protected description = '';
  protected industries = '';
  protected title = '';
  protected city = '';

  constructor() {
    void this.load();
    void this.api.options().then((options) => this.options.set(options));
  }

  private async load(): Promise<void> {
    try {
      this.rows.set(await this.api.audiences());
    } catch (error) {
      this.error.set(errorText(error, 'The audiences could not be loaded.'));
    }
  }

  protected describe(filter: AudienceFilter): string {
    const parts = [
      filter.industries.length ? `Industry is ${filter.industries.join(' or ')}` : '',
      filter.lifecycles.length ? `Lifecycle is ${filter.lifecycles.join(' or ')}` : '',
      filter.titleContains ? `Title contains ${filter.titleContains}` : '',
      filter.city ? `City is ${filter.city}` : '',
      filter.territoryIds.length ? `${filter.territoryIds.length} territories` : '',
    ].filter(Boolean);
    return parts.length ? parts.join(' · ') : 'Every contact with an email';
  }

  protected edit(row: AudienceItem | null): void {
    this.editing.set(row);
    this.name = row?.name ?? '';
    this.description = row?.description ?? '';
    this.industries = row?.filter.industries.join(', ') ?? '';
    this.title = row?.filter.titleContains ?? '';
    this.city = row?.filter.city ?? '';
    this.stages.set(row?.filter.lifecycles ?? []);
    this.territories.set(row?.filter.territoryIds ?? []);
    this.formError.set(null);
    this.open.set(true);
  }

  protected toggleStage(stage: LifecycleStage): void {
    this.stages.update((list) => (list.includes(stage) ? list.filter((item) => item !== stage) : [...list, stage]));
  }

  protected toggleTerritory(id: string): void {
    this.territories.update((list) => (list.includes(id) ? list.filter((item) => item !== id) : [...list, id]));
  }

  protected async save(): Promise<void> {
    if (!this.name.trim()) {
      this.formError.set('Give the audience a name.');
      return;
    }

    this.busy.set(true);
    try {
      await this.api.saveAudience(this.editing()?.id ?? null, {
        name: this.name.trim(),
        description: this.description || null,
        filter: { industries: this.industries.split(',').map((item) => item.trim()).filter(Boolean), lifecycles: this.stages(), territoryIds: this.territories(), titleContains: this.title || null, city: this.city || null },
      });
      this.open.set(false);
      await this.load();
    } catch (error) {
      this.formError.set(errorText(error, 'The audience could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected async remove(row: AudienceItem): Promise<void> {
    try {
      await this.api.deleteAudience(row.id);
      await this.load();
    } catch (error) {
      this.error.set(errorText(error, 'The audience could not be deleted.'));
    }
  }

  protected async members(row: AudienceItem): Promise<void> {
    try {
      this.people.set(await this.api.audienceMembers(row.id));
      this.shown.set(row);
    } catch (error) {
      this.error.set(errorText(error, 'The contacts could not be loaded.'));
    }
  }
}

/** CRM › Sequences: cadences of touches; each due step becomes a task for the lead's owner. */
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

/** CRM › Suppression list: addresses and domains no campaign or sequence may reach. */
@Component({
  selector: 'gggs-crm-suppression-page',
  imports: [FormsModule, Skeleton],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-flow.css'],
  template: `
    <div class="crm">
      <div class="crm-head"><div><h1>Suppression list</h1><p>Unsubscribes, people who asked not to be contacted and whole domains. Adding one stops the sequences of every lead it covers.</p></div></div>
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
        <div class="table-wrap">
          <table class="table crm-table">
            <thead><tr><th>Email or domain</th><th>Reason</th><th>Added</th><th><span class="sr-only">Remove</span></th></tr></thead>
            <tbody>
              @for (row of list; track row.id) {
                <tr>
                  <td><b>{{ row.value }}</b></td><td>{{ row.reason }}</td><td>{{ date(row.addedAt) }}</td>
                  <td class="crm-r">@if (canManage) {<button type="button" class="btn btn--sm btn--ghost" (click)="remove(row)" aria-label="Remove"><i class="pi pi-trash" aria-hidden="true"></i></button>}</td>
                </tr>
              } @empty {
                <tr><td colspan="4" class="crm-empty">The list is empty.</td></tr>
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
  protected readonly reasons = ['Unsubscribed', 'Asked not to be contacted', 'Bounced', 'Competitor domain', 'Legal request'];
  protected readonly rows = signal<readonly SuppressionItem[] | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected value = '';
  protected reason = 'Unsubscribed';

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
