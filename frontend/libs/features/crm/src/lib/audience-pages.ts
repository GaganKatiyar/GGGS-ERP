import { ChangeDetectionStrategy, Component, ViewEncapsulation, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { FormDialog, Skeleton } from '@gggs/shared/ui';
import { CrmApi } from './crm-api';
import type { AudienceFilter, CrmOptions, ImportPreview, LifecycleStage } from './crm-models';
import { CrmChip, LIFECYCLE, errorText } from './crm-shared';
import { MarketingApi } from './marketing-api';
import type { AudiencePeople, AudienceSummary, PeopleImportResult } from './marketing-models';

/** The CRM part of an audience in words: "Leads in Retail, title has IT". */
export function describeAudience(filter: AudienceFilter, added: number): string {
  if (filter.peopleOnly) {
    return `${added} people added by hand or from a file`;
  }

  const parts = [
    filter.industries.length ? filter.industries.join(' or ') : '',
    filter.lifecycles.length ? filter.lifecycles.join(' or ') : '',
    filter.titleContains ? `title has “${filter.titleContains}”` : '',
    filter.city ? `in ${filter.city}` : '',
  ].filter(Boolean);
  return (parts.length ? `CRM contacts: ${parts.join(' · ')}` : 'Every CRM contact with an email') + (added ? ` · plus ${added} added` : '');
}

/** Making or changing an audience: its name, and which CRM contacts it takes in (or none, for a list of added people only). */
@Component({
  selector: 'gggs-crm-audience-dialog',
  imports: [FormsModule, FormDialog],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <gggs-form-dialog [(visible)]="visible" [title]="editing() ? 'Change audience' : 'New audience'" size="lg" [busy]="busy()" [error]="error()" (save)="save()">
      <div class="form-grid">
        <label class="field form-grid__full"><span class="field__label field__label--required">Name</span><input type="text" maxlength="200" [(ngModel)]="name" name="name" placeholder="Retail IT leaders" /></label>
        <label class="field form-grid__full"><span class="field__label">What it is for</span><input type="text" maxlength="1000" [(ngModel)]="description" name="description" /></label>
        <fieldset class="field form-grid__full" style="border: 0; padding: 0; margin: 0">
          <legend class="field__label">Who is in it</legend>
          <div class="crm-filters">
            <button type="button" class="crm-pill" [attr.aria-pressed]="!peopleOnly()" (click)="peopleOnly.set(false)">CRM contacts, plus anyone added</button>
            <button type="button" class="crm-pill" [attr.aria-pressed]="peopleOnly()" (click)="peopleOnly.set(true)">Only people added by hand or from a file</button>
          </div>
        </fieldset>
        @if (!peopleOnly()) {
          <label class="field form-grid__full"><span class="field__label">Industries <small class="crm-sub" style="display: inline">comma-separated; empty for any</small></span><input type="text" [(ngModel)]="industries" name="industries" list="mk-aud-industries" /></label>
          <datalist id="mk-aud-industries">@for (item of options()?.industries ?? []; track item) {<option [value]="item"></option>}</datalist>
          <label class="field"><span class="field__label">Job title has <small class="crm-sub" style="display: inline">comma-separated</small></span><input type="text" [(ngModel)]="title" name="title" placeholder="director, head, cto" /></label>
          <label class="field"><span class="field__label">City</span><input type="text" [(ngModel)]="city" name="city" /></label>
          <fieldset class="field form-grid__full" style="border: 0; padding: 0; margin: 0">
            <legend class="field__label">Company stage <small class="crm-sub" style="display: inline">none for any</small></legend>
            <div class="crm-filters">@for (stage of lifecycles; track stage) {<button type="button" class="crm-pill" [attr.aria-pressed]="stages().includes(stage)" (click)="toggle(stage)">{{ stage }}</button>}</div>
          </fieldset>
          <p class="crm-hint form-grid__full" style="margin: 0">The CRM part keeps itself up to date: new contacts that match are on the list next time it is used.</p>
        }
      </div>
    </gggs-form-dialog>
  `,
})
export class CrmAudienceDialog {
  private readonly crm = inject(CrmApi);
  readonly visible = signal(false);
  protected readonly editing = signal<AudienceSummary | null>(null);
  protected readonly options = signal<CrmOptions | null>(null);
  protected readonly lifecycles = LIFECYCLE;
  protected readonly stages = signal<readonly LifecycleStage[]>([]);
  protected readonly peopleOnly = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected name = '';
  protected description = '';
  protected industries = '';
  protected title = '';
  protected city = '';
  private done: ((id: string) => void) | null = null;

  open(row: AudienceSummary | null, done: (id: string) => void): void {
    void this.crm.options().then((options) => this.options.set(options), () => undefined);
    this.editing.set(row);
    this.name = row?.name ?? '';
    this.description = row?.description ?? '';
    this.industries = row?.filter.industries.join(', ') ?? '';
    this.title = row?.filter.titleContains ?? '';
    this.city = row?.filter.city ?? '';
    this.stages.set(row?.filter.lifecycles ?? []);
    this.peopleOnly.set(row?.filter.peopleOnly ?? false);
    this.done = done;
    this.error.set(null);
    this.visible.set(true);
  }

  protected toggle(stage: LifecycleStage): void {
    this.stages.update((list) => (list.includes(stage) ? list.filter((item) => item !== stage) : [...list, stage]));
  }

  protected async save(): Promise<void> {
    if (!this.name.trim()) {
      this.error.set('Give the audience a name.');
      return;
    }

    this.busy.set(true);
    try {
      const saved = await this.crm.saveAudience(this.editing()?.id ?? null, {
        name: this.name.trim(),
        description: this.description.trim() || null,
        filter: {
          industries: this.industries.split(',').map((item) => item.trim()).filter(Boolean),
          lifecycles: this.stages(),
          titleContains: this.title.trim() || null,
          city: this.city.trim() || null,
          peopleOnly: this.peopleOnly(),
        },
      });
      this.visible.set(false);
      this.done?.(saved.id);
    } catch (error) {
      this.error.set(errorText(error, 'The audience could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }
}

/** Marketing › Audiences: lists of people to email, from CRM filters, a file, or typed in by hand. */
@Component({
  selector: 'gggs-crm-audiences-page',
  imports: [Skeleton, CrmAudienceDialog],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css'],
  template: `
    <div class="crm">
      <div class="crm-head">
        <div><h1>Audiences</h1><p>Lists of people to email. A list can take people from the CRM by filters, and keeps itself up to date; you can add more from a file or by hand. Anyone unsubscribed is skipped on their own.</p></div>
        @if (canManage) {
          <div class="crm-acts"><button type="button" class="btn btn--primary" (click)="dialog.open(null, opened)"><i class="pi pi-plus" aria-hidden="true"></i> New audience</button></div>
        }
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (rows(); as list) {
        <div class="table-wrap">
          <table class="table crm-table">
            <thead><tr><th>Audience</th><th>Who is in it</th><th class="crm-r">People</th><th class="crm-r">Can be emailed</th></tr></thead>
            <tbody>
              @for (row of list; track row.id) {
                <tr class="crm-link" tabindex="0" (click)="open(row.id)" (keydown.enter)="open(row.id)">
                  <td><b>{{ row.name }}</b>@if (row.description) {<span class="crm-sub">{{ row.description }}</span>}</td>
                  <td class="crm-sub">{{ describe(row) }}</td>
                  <td class="crm-r">{{ row.people }}</td>
                  <td class="crm-r">{{ row.canEmail }}</td>
                </tr>
              } @empty {
                <tr><td colspan="4" class="crm-empty">No audiences yet. Make one, then pick it when you write a campaign.</td></tr>
              }
            </tbody>
          </table>
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="5" />
      }
    </div>
    <gggs-crm-audience-dialog #dialog />
  `,
})
export class CrmAudiencesPage {
  private readonly api = inject(MarketingApi);
  private readonly router = inject(Router);
  protected readonly canManage = inject(PermissionStore).has('crm.campaign.manage');
  protected readonly rows = signal<readonly AudienceSummary[] | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly opened = (id: string): void => this.open(id);

  constructor() {
    this.api.audiences().then((rows) => this.rows.set(rows), (error: unknown) => this.error.set(errorText(error, 'The audiences could not be loaded.')));
  }

  protected describe(row: AudienceSummary): string {
    return describeAudience(row.filter, row.added);
  }

  protected open(id: string): void {
    void this.router.navigate(['/crm/audiences', id]);
  }
}

type Show = 'all' | 'mailable' | 'skipped';

/** One audience: who is in it and why, with people added from a file or by hand. */
@Component({
  selector: 'gggs-crm-audience-page',
  imports: [FormsModule, RouterLink, Skeleton, FormDialog, CrmChip, CrmAudienceDialog],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-mkt2.css'],
  template: `
    <div class="crm">
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (data(); as d) {
        <div class="crm-head">
          <div>
            <a class="crm-sub" routerLink="/crm/audiences">← Audiences</a>
            <h1>{{ d.audience.name }}</h1>
            <p>{{ d.audience.people }} people · {{ d.audience.canEmail }} can be emailed@if (d.audience.people > d.audience.canEmail) { · {{ d.audience.people - d.audience.canEmail }} unsubscribed or bounced, skipped on their own}</p>
          </div>
          @if (canManage) {
            <div class="crm-acts">
              <button type="button" class="btn" (click)="dialog.open(d.audience, reloadAfterEdit)"><i class="pi pi-pencil" aria-hidden="true"></i> Change</button>
              <button type="button" class="btn btn--ghost" (click)="deleting.set(true)" aria-label="Delete audience"><i class="pi pi-trash" aria-hidden="true"></i></button>
            </div>
          }
        </div>
        <div class="mk-two">
          <section class="crm-card">
            <h3>From the CRM</h3>
            <p class="crm-hint" style="margin: 0">{{ d.audience.filter.peopleOnly ? 'Not used: this list only has the people added to it.' : crmText() + '. Keeps itself up to date.' }}</p>
          </section>
          <section class="crm-card">
            <h3>Added people <span class="crm-sub">{{ d.audience.added }}</span></h3>
            <p class="crm-hint" style="margin: 0 0 0.6rem">For people who are not in the CRM. Duplicates and unsubscribed addresses are left out on their own.</p>
            @if (canManage) {
              <div class="crm-acts">
                <button type="button" class="btn" (click)="openUpload()"><i class="pi pi-upload" aria-hidden="true"></i> Upload a CSV file</button>
                <button type="button" class="btn" (click)="openAdd()"><i class="pi pi-user-plus" aria-hidden="true"></i> Add one person</button>
              </div>
            }
          </section>
        </div>
        @if (result(); as r) {
          <p class="crm-note crm-note--ok">{{ r.added }} added@if (r.alreadyThere) { · {{ r.alreadyThere }} already on the list}@if (r.suppressed) { · {{ r.suppressed }} unsubscribed, left out}@if (r.invalid) { · {{ r.invalid }} without a valid email}.</p>
        }
        <div class="crm-filters">
          <button type="button" class="crm-pill" [attr.aria-pressed]="show() === 'all'" (click)="show.set('all')">All {{ d.audience.people }}</button>
          <button type="button" class="crm-pill" [attr.aria-pressed]="show() === 'mailable'" (click)="show.set('mailable')">Can be emailed {{ d.audience.canEmail }}</button>
          <button type="button" class="crm-pill" [attr.aria-pressed]="show() === 'skipped'" (click)="show.set('skipped')">Skipped {{ d.audience.people - d.audience.canEmail }}</button>
          <input class="grow" type="search" placeholder="Search name, email or company" [ngModel]="search()" (ngModelChange)="search.set($event)" aria-label="Search people" />
        </div>
        <div class="table-wrap">
          <table class="table crm-table">
            <thead><tr><th>Name</th><th>Email</th><th>Company</th><th>From</th><th><span class="sr-only">Actions</span></th></tr></thead>
            <tbody>
              @for (person of shown(); track person.email) {
                <tr>
                  <td>{{ person.name ?? '—' }} @if (person.blocked) {<gggs-crm-chip label="Skipped" tone="warn" />}@if (person.blocked) {<span class="crm-sub">{{ person.blocked }}</span>}</td>
                  <td>{{ person.email }}</td>
                  <td>{{ person.company ?? '—' }}</td>
                  <td class="crm-sub">{{ person.from === 'CRM' ? 'CRM filter' : person.from }}</td>
                  <td class="crm-r">@if (canManage && person.personId) {<button type="button" class="btn btn--sm btn--ghost" (click)="remove(person.personId!)">Remove</button>}</td>
                </tr>
              } @empty {
                <tr><td colspan="5" class="crm-empty">Nobody here.</td></tr>
              }
            </tbody>
          </table>
        </div>
        @if (d.cut) {
          <p class="crm-hint">Showing the first 2,000 people. Every one of them is still on the list.</p>
        }
      } @else if (!error()) {
        <gggs-skeleton [lines]="8" />
      }
    </div>
    <gggs-crm-audience-dialog #dialog />
    <gggs-form-dialog [(visible)]="adding" title="Add one person" saveLabel="Add" [busy]="busy()" [error]="formError()" (save)="add()">
      <div class="form-grid">
        <label class="field form-grid__full"><span class="field__label field__label--required">Email</span><input type="email" [(ngModel)]="person.email" name="email" /></label>
        <label class="field"><span class="field__label">First name</span><input type="text" [(ngModel)]="person.firstName" name="first" /></label>
        <label class="field"><span class="field__label">Last name</span><input type="text" [(ngModel)]="person.lastName" name="last" /></label>
        <label class="field"><span class="field__label">Company</span><input type="text" [(ngModel)]="person.company" name="company" /></label>
        <label class="field"><span class="field__label">City</span><input type="text" [(ngModel)]="person.city" name="city" /></label>
      </div>
    </gggs-form-dialog>
    <gggs-form-dialog [(visible)]="uploading" title="Upload a CSV file" size="lg" [saveLabel]="preview() ? 'Add these people' : 'Read the file'" [busy]="busy()" [error]="formError()" (save)="upload()">
      @if (!preview()) {
        <label class="field"><span class="field__label field__label--required">CSV file</span><input type="file" accept=".csv,.txt,text/csv" (change)="choose($event)" /></label>
        <p class="crm-hint">One person per row, with a heading row. From Excel: File › Save as › CSV UTF-8.</p>
      } @else {
        @if (preview(); as p) {
          <p class="crm-hint">{{ file?.name }} · {{ p.rows }} rows. We guessed the columns: check them before anything is saved.</p>
          <div class="table-wrap">
            <table class="table crm-table">
              <thead><tr><th>Your column</th><th>Example</th><th>Is</th></tr></thead>
              <tbody>
                @for (column of p.columns; track column.header) {
                  <tr>
                    <td>{{ column.header }}</td>
                    <td class="crm-sub">{{ column.sample ?? '—' }}</td>
                    <td><select [ngModel]="mapping()[column.header] ?? ''" (ngModelChange)="map(column.header, $event)" [attr.aria-label]="'What ' + column.header + ' is'">
                      <option value="">Leave out</option>
                      @for (field of p.fields; track field.key) {<option [value]="field.key">{{ field.label }}</option>}
                    </select></td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      }
    </gggs-form-dialog>
    <gggs-form-dialog [(visible)]="deleting" title="Delete this audience?" saveLabel="Delete" [danger]="true" [busy]="busy()" [error]="formError()" (save)="deleteAudience()">
      <p>Campaigns already sent keep their list of who got them.</p>
    </gggs-form-dialog>
  `,
})
export class CrmAudiencePage {
  private readonly api = inject(MarketingApi);
  private readonly crm = inject(CrmApi);
  private readonly router = inject(Router);
  readonly id = input.required<string>();
  protected readonly canManage = inject(PermissionStore).has('crm.campaign.manage');
  protected readonly data = signal<AudiencePeople | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly formError = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly show = signal<Show>('all');
  protected readonly search = signal('');
  protected readonly adding = signal(false);
  protected readonly uploading = signal(false);
  protected readonly deleting = signal(false);
  protected readonly preview = signal<ImportPreview | null>(null);
  protected readonly mapping = signal<Record<string, string | null>>({});
  protected readonly result = signal<PeopleImportResult | null>(null);
  protected person = { email: '', firstName: '', lastName: '', company: '', city: '' };
  protected file: File | null = null;
  protected readonly reloadAfterEdit = (): void => void this.load(this.id());
  protected readonly crmText = computed(() => {
    const d = this.data();
    return d ? describeAudience({ ...d.audience.filter, peopleOnly: false }, 0) : '';
  });

  protected readonly shown = computed(() => {
    const term = this.search().trim().toLowerCase();
    const show = this.show();
    return (this.data()?.people ?? []).filter((person) =>
      (show === 'all' || (show === 'mailable' ? !person.blocked : !!person.blocked))
      && (!term || [person.name, person.email, person.company].some((value) => value?.toLowerCase().includes(term))));
  });

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => void this.load(id));
    });
  }

  protected openAdd(): void {
    this.person = { email: '', firstName: '', lastName: '', company: '', city: '' };
    this.formError.set(null);
    this.adding.set(true);
  }

  protected async add(): Promise<void> {
    await this.run(async () => {
      this.data.set(await this.api.addPerson(this.id(), {
        email: this.person.email.trim(), firstName: this.person.firstName.trim() || null, lastName: this.person.lastName.trim() || null,
        company: this.person.company.trim() || null, city: this.person.city.trim() || null,
      }));
      this.adding.set(false);
    }, 'The person could not be added.');
  }

  protected async remove(personId: string): Promise<void> {
    try {
      this.data.set(await this.api.removePerson(this.id(), personId));
    } catch (error) {
      this.error.set(errorText(error, 'The person could not be removed.'));
    }
  }

  protected openUpload(): void {
    this.file = null;
    this.preview.set(null);
    this.mapping.set({});
    this.formError.set(null);
    this.uploading.set(true);
  }

  protected choose(event: Event): void {
    this.file = (event.target as HTMLInputElement).files?.[0] ?? null;
  }

  protected map(header: string, field: string): void {
    this.mapping.update((current) => ({ ...current, [header]: field || null }));
  }

  protected async upload(): Promise<void> {
    if (!this.file) {
      this.formError.set('Choose a CSV file.');
      return;
    }

    const file = this.file;
    if (!this.preview()) {
      await this.run(async () => {
        const preview = await this.api.previewPeople(file);
        this.preview.set(preview);
        this.mapping.set(Object.fromEntries(preview.columns.map((column) => [column.header, column.field])));
      }, 'The file could not be read.');
      return;
    }

    if (!Object.values(this.mapping()).includes('email')) {
      this.formError.set('Say which column holds the email address.');
      return;
    }

    await this.run(async () => {
      this.result.set(await this.api.importPeople(this.id(), file, this.mapping()));
      this.uploading.set(false);
      await this.load(this.id());
    }, 'The people could not be added.');
  }

  protected async deleteAudience(): Promise<void> {
    await this.run(async () => {
      await this.crm.deleteAudience(this.id());
      this.deleting.set(false);
      await this.router.navigate(['/crm/audiences']);
    }, 'The audience could not be deleted.');
  }

  private async load(id: string): Promise<void> {
    try {
      this.data.set(await this.api.people(id));
    } catch (error) {
      this.error.set(errorText(error, 'The audience could not be loaded.'));
    }
  }

  private async run(work: () => Promise<void>, failure: string): Promise<void> {
    this.busy.set(true);
    this.formError.set(null);
    try {
      await work();
    } catch (error) {
      this.formError.set(errorText(error, failure));
    } finally {
      this.busy.set(false);
    }
  }
}
