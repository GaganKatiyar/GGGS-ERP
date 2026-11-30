import { ChangeDetectionStrategy, Component, ViewEncapsulation, computed, effect, inject, input, model, output, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { SessionStore } from '@gggs/core/auth';
import { EmployeeSelect } from '@gggs/shared/employee-reference';
import { FormDialog } from '@gggs/shared/ui';
import { CrmApi } from './crm-api';
import type { CompanyDetail, CompanyInput, CompanyRow, ContactItem, CrmOptions, DealDetail, DealInput, LeadDetail, LeadInput, LifecycleStage } from './crm-models';
import { LIFECYCLE, addDays, errorText, today } from './crm-shared';

/** What a deal dialog opens with: a new deal, a lead being qualified, or an existing deal to edit. */
export interface DealDialogSeed {
  readonly title: string;
  readonly dealId?: string;
  readonly leadId?: string;
  readonly values: Partial<DealInput>;
}

/** Creating, editing or qualifying into a deal. */
@Component({
  selector: 'gggs-crm-deal-dialog',
  imports: [FormsModule, FormDialog, EmployeeSelect],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  template: `
    <gggs-form-dialog [(visible)]="visible" [title]="seed()?.title ?? 'Deal'" size="lg" [busy]="busy()" [error]="error()" [saveLabel]="seed()?.dealId ? 'Save deal' : 'Create deal'" (save)="save()">
      <div class="form-grid">
        <label class="field form-grid__full"><span class="field__label field__label--required">Deal name</span><input type="text" maxlength="200" [ngModel]="name()" (ngModelChange)="name.set($event)" /></label>
        <label class="field">
          <span class="field__label field__label--required">Company</span>
          <select [ngModel]="companyId()" (ngModelChange)="pickCompany($event)">
            <option value="">{{ seed()?.leadId ? 'Add the lead’s company to the CRM' : 'Choose a company' }}</option>
            @for (company of companies(); track company.id) {
              <option [value]="company.id">{{ company.name }}</option>
            }
          </select>
        </label>
        <label class="field">
          <span class="field__label">Main contact</span>
          <select [ngModel]="contactId()" (ngModelChange)="contactId.set($event)">
            <option value="">None</option>
            @for (contact of contacts(); track contact.id) {
              <option [value]="contact.id">{{ contact.name }}{{ contact.title ? ' · ' + contact.title : '' }}</option>
            }
          </select>
        </label>
        <label class="field"><span class="field__label field__label--required">Amount</span><input type="number" min="0" step="1000" [ngModel]="amount()" (ngModelChange)="amount.set(+$event || 0)" /></label>
        <label class="field"><span class="field__label">Currency</span><input type="text" maxlength="3" [ngModel]="currency()" (ngModelChange)="currency.set($event.toUpperCase())" /></label>
        <label class="field"><span class="field__label field__label--required">Expected close</span><input type="date" [ngModel]="closeOn()" (ngModelChange)="closeOn.set($event)" /></label>
        <label class="field"><span class="field__label">Owner</span><gggs-employee-select [ngModel]="ownerId()" (ngModelChange)="ownerId.set($event)" /></label>
        @if (!seed()?.dealId) {
          <label class="field">
            <span class="field__label">Stage</span>
            <select [ngModel]="stageId()" (ngModelChange)="stageId.set($event)">
              @for (stage of openStages(); track stage.id) {
                <option [value]="stage.id">{{ stage.name }} · {{ stage.probability }}%</option>
              }
            </select>
          </label>
        }
        <label class="field">
          <span class="field__label">Source</span>
          <select [ngModel]="source()" (ngModelChange)="source.set($event)">
            <option value="">Not set</option>
            @for (item of options()?.sources ?? []; track item) {
              <option [value]="item">{{ item }}</option>
            }
          </select>
        </label>
        <label class="field">
          <span class="field__label">Campaign</span>
          <select [ngModel]="campaignId()" (ngModelChange)="campaignId.set($event)">
            <option value="">None</option>
            @for (item of options()?.campaigns ?? []; track item.id) {
              <option [value]="item.id">{{ item.name }}</option>
            }
          </select>
        </label>
        <label class="field form-grid__full"><span class="field__label">Next step</span><input type="text" maxlength="500" [ngModel]="nextStep()" (ngModelChange)="nextStep.set($event)" /></label>
        @if (options()?.competitors?.length) {
          <fieldset class="field form-grid__full" style="border: 0; padding: 0; margin: 0">
            <legend class="field__label">Competing against</legend>
            <div class="crm-filters">
              @for (item of options()!.competitors; track item.id) {
                <button type="button" class="crm-pill" [attr.aria-pressed]="competitors().includes(item.id)" (click)="toggleCompetitor(item.id)">{{ item.name }}</button>
              }
            </div>
          </fieldset>
        }
        <label class="field form-grid__full"><span class="field__label">What they need</span><textarea rows="3" maxlength="2000" [ngModel]="description()" (ngModelChange)="description.set($event)"></textarea></label>
      </div>
    </gggs-form-dialog>
  `,
})
export class CrmDealDialog {
  private readonly api = inject(CrmApi);
  private readonly me = inject(SessionStore).user()?.employeeId ?? null;

  readonly visible = model(false);
  readonly seed = input<DealDialogSeed | null>(null);
  readonly saved = output<DealDetail>();

  protected readonly options = signal<CrmOptions | null>(null);
  protected readonly companies = signal<readonly CompanyRow[]>([]);
  protected readonly contacts = signal<readonly ContactItem[]>([]);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly name = signal('');
  protected readonly companyId = signal('');
  protected readonly contactId = signal('');
  protected readonly amount = signal(0);
  protected readonly currency = signal('INR');
  protected readonly closeOn = signal(addDays(today(), 60));
  protected readonly ownerId = signal<string | null>(null);
  protected readonly stageId = signal('');
  protected readonly source = signal('');
  protected readonly campaignId = signal('');
  protected readonly nextStep = signal('');
  protected readonly description = signal('');
  protected readonly competitors = signal<readonly string[]>([]);
  protected readonly openStages = computed(() => (this.options()?.stages ?? []).filter((stage) => stage.kind === 'Open'));

  constructor() {
    effect(() => {
      if (this.visible()) {
        const seed = this.seed();
        untracked(() => void this.prepare(seed));
      }
    });
  }

  private async prepare(seed: DealDialogSeed | null): Promise<void> {
    const values = seed?.values ?? {};
    this.error.set(null);
    this.name.set(values.name ?? '');
    this.companyId.set(values.companyId ?? '');
    this.contactId.set(values.contactId ?? '');
    this.amount.set(values.amount ?? 0);
    this.closeOn.set(values.closeOn ?? addDays(today(), 60));
    this.ownerId.set(values.ownerEmployeeId ?? this.me);
    this.source.set(values.source ?? '');
    this.campaignId.set(values.campaignId ?? '');
    this.nextStep.set(values.nextStep ?? '');
    this.description.set(values.description ?? '');
    this.competitors.set(values.competitorIds ?? []);
    try {
      const [options, companies] = await Promise.all([this.api.options(), this.api.companies()]);
      this.options.set(options);
      this.companies.set(companies.items);
      this.currency.set(values.currency ?? options.settings.currency);
      this.stageId.set(values.stageId ?? options.stages.find((stage) => stage.kind === 'Open')?.id ?? '');
      if (this.companyId()) {
        await this.loadContacts(this.companyId());
      }
    } catch (error) {
      this.error.set(errorText(error, 'The form could not be loaded.'));
    }
  }

  protected async pickCompany(id: string): Promise<void> {
    this.companyId.set(id);
    this.contactId.set('');
    await this.loadContacts(id);
  }

  private async loadContacts(id: string): Promise<void> {
    this.contacts.set(id ? (await this.api.company(id).catch(() => null))?.contacts ?? [] : []);
  }

  protected toggleCompetitor(id: string): void {
    this.competitors.update((list) => (list.includes(id) ? list.filter((item) => item !== id) : [...list, id]));
  }

  protected async save(): Promise<void> {
    const seed = this.seed();
    if (!this.name().trim() || (!this.companyId() && !seed?.leadId) || !this.closeOn()) {
      this.error.set('Give the deal a name, a company and an expected close date.');
      return;
    }

    const body: DealInput = {
      name: this.name().trim(),
      // Qualifying a lead with no company record: the server adds the lead's company.
      companyId: this.companyId() || '00000000-0000-0000-0000-000000000000',
      contactId: this.contactId() || null,
      amount: this.amount(),
      currency: this.currency() || null,
      closeOn: this.closeOn(),
      nextStep: this.nextStep() || null,
      source: this.source() || null,
      description: this.description() || null,
      campaignId: this.campaignId() || null,
      competitorIds: this.competitors(),
      ownerEmployeeId: this.ownerId(),
      stageId: this.stageId() || null,
    };
    this.busy.set(true);
    this.error.set(null);
    try {
      const deal = seed?.leadId ? await this.api.qualify(seed.leadId, body) : await this.api.saveDeal(seed?.dealId ?? null, body);
      this.visible.set(false);
      this.saved.emit(deal);
    } catch (error) {
      this.error.set(errorText(error, 'The deal could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }
}

/** Marking a deal lost: why, and to whom. */
@Component({
  selector: 'gggs-crm-lost-dialog',
  imports: [FormsModule, FormDialog],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <gggs-form-dialog [(visible)]="visible" title="Mark the deal lost" description="The reason feeds the win and loss figures and the competitor cards." saveLabel="Mark lost" [danger]="true" [busy]="busy()" [error]="error()" (save)="save()">
      <div class="form-grid">
        <label class="field">
          <span class="field__label field__label--required">Reason</span>
          <select [ngModel]="reason()" (ngModelChange)="reason.set($event)">
            @for (item of options()?.lostReasons ?? []; track item) {
              <option [value]="item">{{ item }}</option>
            }
          </select>
        </label>
        <label class="field">
          <span class="field__label">Lost to</span>
          <select [ngModel]="competitorId()" (ngModelChange)="competitorId.set($event)">
            <option value="">No competitor</option>
            @for (item of options()?.competitors ?? []; track item.id) {
              <option [value]="item.id">{{ item.name }}</option>
            }
          </select>
        </label>
      </div>
    </gggs-form-dialog>
  `,
})
export class CrmLostDialog {
  private readonly api = inject(CrmApi);

  readonly visible = model(false);
  readonly dealId = input<string | null>(null);
  readonly saved = output<DealDetail>();

  protected readonly options = signal<CrmOptions | null>(null);
  protected readonly reason = signal('Price');
  protected readonly competitorId = signal('');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  constructor() {
    effect(() => {
      if (this.visible()) {
        untracked(() => {
          this.error.set(null);
          void this.api.options().then((options) => {
            this.options.set(options);
            this.reason.set(options.lostReasons[0] ?? 'Price');
          });
        });
      }
    });
  }

  protected async save(): Promise<void> {
    const id = this.dealId();
    if (!id) {
      return;
    }

    this.busy.set(true);
    try {
      const deal = await this.api.lose(id, this.reason(), this.competitorId() || null);
      this.visible.set(false);
      this.saved.emit(deal);
    } catch (error) {
      this.error.set(errorText(error, 'The deal could not be marked lost.'));
    } finally {
      this.busy.set(false);
    }
  }
}

/** Adding or editing a lead. Without an owner it lands in the inbound queue. */
@Component({
  selector: 'gggs-crm-lead-dialog',
  imports: [FormsModule, FormDialog, EmployeeSelect],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <gggs-form-dialog [(visible)]="visible" [title]="lead() ? 'Edit lead' : 'New lead'" size="lg" [busy]="busy()" [error]="error()" [saveLabel]="lead() ? 'Save lead' : 'Create lead'" (save)="save()">
      <div class="form-grid">
        <label class="field"><span class="field__label field__label--required">Name</span><input type="text" maxlength="200" [ngModel]="form().name" (ngModelChange)="set('name', $event)" /></label>
        <label class="field"><span class="field__label">Job title</span><input type="text" maxlength="150" [ngModel]="form().title" (ngModelChange)="set('title', $event)" /></label>
        <label class="field"><span class="field__label">Email</span><input type="email" maxlength="256" [ngModel]="form().email" (ngModelChange)="set('email', $event)" /></label>
        <label class="field"><span class="field__label">Phone</span><input type="text" maxlength="50" [ngModel]="form().phone" (ngModelChange)="set('phone', $event)" /></label>
        <label class="field">
          <span class="field__label">Company in the CRM</span>
          <select [ngModel]="form().companyId ?? ''" (ngModelChange)="set('companyId', $event || null)">
            <option value="">Not in the CRM yet</option>
            @for (company of companies(); track company.id) {
              <option [value]="company.id">{{ company.name }}</option>
            }
          </select>
        </label>
        @if (!form().companyId) {
          <label class="field"><span class="field__label">Company name</span><input type="text" maxlength="200" [ngModel]="form().companyName" (ngModelChange)="set('companyName', $event)" /></label>
        }
        <label class="field">
          <span class="field__label">Source</span>
          <select [ngModel]="form().source ?? ''" (ngModelChange)="set('source', $event || null)">
            <option value="">Not set</option>
            @for (item of options()?.sources ?? []; track item) {
              <option [value]="item">{{ item }}</option>
            }
          </select>
        </label>
        <label class="field">
          <span class="field__label">Campaign</span>
          <select [ngModel]="form().campaignId ?? ''" (ngModelChange)="set('campaignId', $event || null)">
            <option value="">None</option>
            @for (item of options()?.campaigns ?? []; track item.id) {
              <option [value]="item.id">{{ item.name }}</option>
            }
          </select>
        </label>
        <label class="field">
          <span class="field__label">Owner</span>
          <gggs-employee-select [ngModel]="form().ownerEmployeeId" (ngModelChange)="set('ownerEmployeeId', $event)" />
          <span class="field__hint">Leave empty to put it in the inbound queue.</span>
        </label>
        <label class="field form-grid__full"><span class="field__label">What they asked for</span><textarea rows="3" maxlength="2000" [ngModel]="form().message" (ngModelChange)="set('message', $event)"></textarea></label>
      </div>
    </gggs-form-dialog>
  `,
})
export class CrmLeadDialog {
  private readonly api = inject(CrmApi);

  readonly visible = model(false);
  readonly lead = input<LeadDetail | null>(null);
  readonly saved = output<LeadDetail>();

  protected readonly options = signal<CrmOptions | null>(null);
  protected readonly companies = signal<readonly CompanyRow[]>([]);
  protected readonly form = signal<LeadInput>(blankLead());
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  constructor() {
    effect(() => {
      if (this.visible()) {
        const lead = this.lead();
        untracked(() => {
          this.error.set(null);
          this.form.set(lead
            ? { name: lead.row.name, title: lead.row.title, email: lead.row.email, phone: lead.phone, companyId: lead.row.companyId, companyName: lead.row.companyName, source: lead.row.source, campaignId: lead.row.campaignId, message: lead.row.message, ownerEmployeeId: lead.row.ownerEmployeeId }
            : blankLead());
          void Promise.all([this.api.options(), this.api.companies()]).then(([options, companies]) => {
            this.options.set(options);
            this.companies.set(companies.items);
          });
        });
      }
    });
  }

  protected set<K extends keyof LeadInput>(key: K, value: LeadInput[K]): void {
    this.form.update((form) => ({ ...form, [key]: value }));
  }

  protected async save(): Promise<void> {
    const form = this.form();
    if (!form.name?.trim()) {
      this.error.set('Give the lead a name.');
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    try {
      const saved = await this.api.saveLead(this.lead()?.row.id ?? null, { ...form, email: form.email || null, title: form.title || null, phone: form.phone || null, companyName: form.companyName || null, message: form.message || null });
      this.visible.set(false);
      this.saved.emit(saved);
    } catch (error) {
      this.error.set(errorText(error, 'The lead could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }
}

function blankLead(): LeadInput {
  return { name: '', title: null, email: null, phone: null, companyId: null, companyName: null, source: null, campaignId: null, message: null, ownerEmployeeId: null };
}

/** Adding or editing a company. */
@Component({
  selector: 'gggs-crm-company-dialog',
  imports: [FormsModule, FormDialog, EmployeeSelect],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <gggs-form-dialog [(visible)]="visible" [title]="company() ? 'Edit company' : 'Add a company'" description="The website is checked against the companies already here." size="lg" [busy]="busy()" [error]="error()" (save)="save()">
      <div class="form-grid">
        <label class="field form-grid__full"><span class="field__label field__label--required">Company name</span><input type="text" maxlength="200" [ngModel]="form().name" (ngModelChange)="set('name', $event)" /></label>
        <label class="field"><span class="field__label">Website</span><input type="text" maxlength="200" placeholder="example.com" [ngModel]="form().website" (ngModelChange)="set('website', $event)" /></label>
        <label class="field"><span class="field__label">Industry</span><input type="text" maxlength="100" list="crm-industries" [ngModel]="form().industry" (ngModelChange)="set('industry', $event)" /></label>
        <datalist id="crm-industries">
          @for (item of options()?.industries ?? []; track item) {
            <option [value]="item"></option>
          }
        </datalist>
        <label class="field"><span class="field__label">City</span><input type="text" maxlength="100" [ngModel]="form().city" (ngModelChange)="set('city', $event)" /></label>
        <label class="field"><span class="field__label">Country</span><input type="text" maxlength="100" [ngModel]="form().country" (ngModelChange)="set('country', $event)" /></label>
        <label class="field"><span class="field__label">Employees</span><input type="number" min="0" [ngModel]="form().employeeCount" (ngModelChange)="set('employeeCount', $event === '' || $event === null ? null : +$event)" /></label>
        <label class="field"><span class="field__label">Phone</span><input type="text" maxlength="50" [ngModel]="form().phone" (ngModelChange)="set('phone', $event)" /></label>
        <label class="field">
          <span class="field__label">Lifecycle stage</span>
          <select [ngModel]="form().lifecycle" (ngModelChange)="set('lifecycle', $event)">
            @for (stage of lifecycles; track stage) {
              <option [value]="stage">{{ stage }}</option>
            }
          </select>
        </label>
        <label class="field">
          <span class="field__label">Territory</span>
          <select [ngModel]="form().territoryId ?? ''" (ngModelChange)="set('territoryId', $event || null)">
            <option value="">By city or country</option>
            @for (item of options()?.territories ?? []; track item.id) {
              <option [value]="item.id">{{ item.name }}</option>
            }
          </select>
        </label>
        <label class="field"><span class="field__label">Owner</span><gggs-employee-select [ngModel]="form().ownerEmployeeId" (ngModelChange)="set('ownerEmployeeId', $event)" /></label>
        <label class="field"><span class="field__label">Renewal date</span><input type="date" [ngModel]="form().renewalOn" (ngModelChange)="set('renewalOn', $event || null)" /></label>
        <label class="field form-grid__full"><span class="field__label">Notes</span><textarea rows="3" maxlength="2000" [ngModel]="form().notes" (ngModelChange)="set('notes', $event)"></textarea></label>
      </div>
    </gggs-form-dialog>
  `,
})
export class CrmCompanyDialog {
  private readonly api = inject(CrmApi);
  private readonly me = inject(SessionStore).user()?.employeeId ?? null;

  readonly visible = model(false);
  readonly company = input<CompanyDetail | null>(null);
  readonly saved = output<CompanyDetail>();

  protected readonly lifecycles = LIFECYCLE;
  protected readonly options = signal<CrmOptions | null>(null);
  protected readonly form = signal<CompanyInput>(this.blank());
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  constructor() {
    effect(() => {
      if (this.visible()) {
        const company = this.company();
        untracked(() => {
          this.error.set(null);
          this.form.set(company
            ? {
                name: company.row.name, website: company.row.domain, industry: company.row.industry, city: company.row.city, country: company.country,
                employeeCount: company.employeeCount, phone: company.phone, linkedIn: company.linkedIn, source: company.source, notes: company.notes,
                renewalOn: company.renewalOn, lifecycle: company.row.lifecycle, ownerEmployeeId: company.row.ownerEmployeeId, territoryId: company.row.territoryId,
              }
            : this.blank());
          void this.api.options().then((options) => this.options.set(options));
        });
      }
    });
  }

  private blank(): CompanyInput {
    return { name: '', website: null, industry: null, city: null, country: null, employeeCount: null, phone: null, linkedIn: null, source: 'Manual', notes: null, renewalOn: null, lifecycle: 'Raw' as LifecycleStage, ownerEmployeeId: this.me, territoryId: null };
  }

  protected set<K extends keyof CompanyInput>(key: K, value: CompanyInput[K]): void {
    this.form.update((form) => ({ ...form, [key]: value }));
  }

  protected async save(): Promise<void> {
    if (!this.form().name.trim()) {
      this.error.set('Give the company a name.');
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    try {
      const saved = await this.api.saveCompany(this.company()?.row.id ?? null, this.form());
      this.visible.set(false);
      this.api.forgetOptions();
      this.saved.emit(saved);
    } catch (error) {
      this.error.set(errorText(error, 'The company could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }
}
