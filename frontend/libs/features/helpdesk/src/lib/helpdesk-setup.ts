import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HelpdeskApi } from '@gggs/shared/experience';
import type { HelpdeskApproval, HelpdeskCategoryInput, HelpdeskCategoryItem, HelpdeskRequestTypeItem, HelpdeskTeamItem, RequestFieldKind, TeamAssignment } from '@gggs/shared/models';
import { HELPDESK_APPROVALS, REQUEST_FIELD_KINDS, TEAM_ASSIGNMENTS } from '@gggs/shared/models';
import { PageHeader, PersonPicker, SidePanel, Skeleton } from '@gggs/shared/ui';
import type { PickedPerson } from '@gggs/shared/ui';
import { message } from './helpdesk-shared';

interface FieldRow {
  label: string;
  kind: RequestFieldKind;
  required: boolean;
  options: string;
}

interface SubForm {
  name: string;
  description: string;
  teamId: string;
  approval: HelpdeskApproval;
  ownTargets: boolean;
  responseHours: number;
  resolutionHours: number;
  isActive: boolean;
  sortOrder: number;
  fields: FieldRow[];
}

interface TeamForm {
  name: string;
  lead: PickedPerson | null;
  assignment: TeamAssignment;
  members: PickedPerson[];
  isActive: boolean;
}

const APPROVAL_TEXT: Record<HelpdeskApproval, string> = { None: 'None', ReportingManager: 'Reporting manager', ProjectManager: 'Project manager', DeskOwner: 'Type owner' };

const blankType = (): HelpdeskCategoryInput => ({ code: '', name: '', description: null, ownerEmployeeId: null, responseHours: 8, resolutionHours: 48, isConfidential: false, isActive: true, defaultTeamId: null, color: null, icon: null });

/** Helpdesk set-up: types with their sub types and extra fields, and the teams that work them. */
@Component({
  selector: 'gggs-helpdesk-setup-page',
  imports: [RouterLink, PageHeader, Skeleton, PersonPicker, SidePanel],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./hd-base.css'],
  styles: `
    :host { display: grid; gap: var(--gggs-space-4, 1.25rem); }
    .su { display: grid; grid-template-columns: 16rem minmax(0, 1fr); gap: var(--gggs-space-4, 1.25rem); align-items: start; }
    .su-main { display: grid; gap: var(--gggs-space-4, 1.25rem); min-width: 0; }
    .su-list { padding: 0.35rem; display: grid; gap: 2px; }
    .su-list button { display: flex; justify-content: space-between; gap: 0.5rem; align-items: center; width: 100%; padding: 0.55rem 0.65rem; border: 0; border-radius: 0.4rem; background: none; text-align: start; color: var(--gggs-color-text-muted); cursor: pointer; }
    .su-list button:hover { background: var(--gggs-color-surface-hover); }
    .su-list button[aria-pressed='true'] { background: var(--gggs-color-surface-sunken); color: var(--gggs-color-text); font-weight: 500; }
    .su-list small { font-variant-numeric: tabular-nums; color: var(--gggs-color-text-muted); }
    .su-form { padding: 1rem 1.25rem; display: grid; gap: 0.9rem; }
    .su-form__head { display: flex; justify-content: space-between; align-items: center; gap: 0.5rem; flex-wrap: wrap; }
    .su-form__head h2 { margin: 0; font-size: var(--gggs-font-size-md); font-weight: 600; }
    .su-off { color: var(--gggs-color-text-muted); }
    .su-top { min-width: 0; display: flex; align-items: center; gap: 0.75rem; border-block-end: 1px solid var(--gggs-color-border); }
    .su-top gggs-page-header { position: absolute; }
    .su-top > .btn { flex: none; }
    .su-tabs { flex: 1 1 auto; min-width: 0; padding-inline: 0; margin-block-end: -1px; border-block-end: 0; }
    .su-fields { border: 1px solid var(--gggs-color-border); border-radius: var(--gggs-radius-md, 0.5rem); padding: 0.85rem; margin: 0; display: grid; gap: 0.6rem; }
    .su-fields legend { padding: 0 0.35rem; font-size: 0.75rem; font-weight: 500; color: var(--gggs-color-text-muted); }
    .su-field { display: grid; grid-template-columns: minmax(0, 1.4fr) minmax(0, 1fr) auto auto; gap: 0.5rem; align-items: center; }
    .su-field .su-options { grid-column: 1 / -1; }
    .su-pair { display: flex; gap: 0.75rem; flex-wrap: wrap; }
    .su-pair label { display: flex; gap: 0.35rem; align-items: center; font-size: 0.875rem; }
    .su-pair input { width: 5rem; }
    .su-team-table { min-width: 48rem; }
    @media (max-width: 60rem) { .su { grid-template-columns: minmax(0, 1fr); } .su-field { grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); } }
  `,
  template: `
    <div class="su-top">
      <gggs-page-header title="Helpdesk setup" subtitle="Types and sub types decide who gets each ticket, how fast it must be answered and who approves it first." />
      <div class="hd-tabs su-tabs" role="tablist" aria-label="Setup">
        <button type="button" role="tab" [attr.aria-selected]="tab() === 'types'" (click)="tab.set('types')">Types &amp; sub types</button>
        <button type="button" role="tab" [attr.aria-selected]="tab() === 'teams'" (click)="tab.set('teams')">Resolver teams<small>{{ teams().length }}</small></button>
      </div>
      <a class="btn btn--sm" routerLink="/helpdesk">Back to helpdesk</a>
    </div>

    @if (error()) {
      <p class="alert alert--danger" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i><span>{{ error() }}</span></p>
    }

    @if (!loaded()) {
      <gggs-skeleton [lines]="8" />
    } @else if (tab() === 'types') {
      <div class="su">
        <section class="hd-panel">
          <div class="hd-panel__head"><h2>Types</h2><button type="button" class="btn btn--sm" (click)="selectType(null)">Add type</button></div>
          <div class="su-list">
            @for (type of types(); track type.id) {
              <button type="button" [attr.aria-pressed]="type.id === typeId()" (click)="selectType(type)"><span [class.su-off]="!type.isActive">{{ type.name }}</span><small>{{ type.requestTypes?.length ?? 0 }}</small></button>
            }
          </div>
        </section>

        <div class="su-main">
          <section class="hd-panel su-form">
            <div class="su-form__head">
              <h2>{{ typeId() ? typeForm().name || 'Type' : 'New type' }}</h2>
              <span class="su-pair">
                <label class="hd-flag"><input type="checkbox" [checked]="typeForm().isActive" (change)="patchType({ isActive: $any($event.target).checked })" /> Active</label>
                <button type="button" class="btn btn--primary btn--sm" [disabled]="busy() || !typeForm().code.trim() || !typeForm().name.trim()" (click)="saveType()">Save type</button>
              </span>
            </div>
            <div class="hd-grid2">
              <label class="field"><span class="field__label">Type name <b class="hd-req">*</b></span><input type="text" maxlength="100" [value]="typeForm().name" (input)="patchType({ name: $any($event.target).value })" /></label>
              <label class="field"><span class="field__label">Code <b class="hd-req">*</b></span><input type="text" maxlength="30" [value]="typeForm().code" (input)="patchType({ code: $any($event.target).value.toUpperCase() })" /></label>
              <div class="field">
                <span class="field__label">Owner</span>
                @if (owner(); as person) {
                  <span class="hd-chips"><span class="hd-chip">{{ person.name }}<button type="button" aria-label="Remove owner" (click)="setOwner(null)">×</button></span></span>
                } @else {
                  <gggs-person-picker [search]="people" label="Owner" placeholder="Search by name or code" (picked)="setOwner($event)" />
                }
                <span class="field__hint">Gets escalations; approves where a sub type asks.</span>
              </div>
              <label class="field">
                <span class="field__label">Default team</span>
                <select [value]="typeForm().defaultTeamId ?? ''" (change)="patchType({ defaultTeamId: $any($event.target).value || null })">
                  <option value="">None (the owner)</option>
                  @for (team of teams(); track team.id) { <option [value]="team.id" [selected]="team.id === (typeForm().defaultTeamId ?? '')">{{ team.name }}</option> }
                </select>
                <span class="field__hint">Used when a sub type has no team.</span>
              </label>
              <label class="field"><span class="field__label">Reply within (hours)</span><input type="number" min="1" max="720" [value]="typeForm().responseHours" (input)="patchType({ responseHours: +$any($event.target).value })" /></label>
              <label class="field"><span class="field__label">Resolve within (hours)</span><input type="number" min="1" max="2160" [value]="typeForm().resolutionHours" (input)="patchType({ resolutionHours: +$any($event.target).value })" /><span class="field__hint">At medium priority. Urgent is a quarter, high half, low double.</span></label>
              <label class="field" style="grid-column: 1 / -1"><span class="field__label">Description</span><input type="text" maxlength="500" placeholder="What people ask for under this type" [value]="typeForm().description ?? ''" (input)="patchType({ description: $any($event.target).value || null })" /></label>
            </div>
            <label class="hd-flag"><input type="checkbox" [checked]="typeForm().isConfidential" (change)="patchType({ isConfidential: $any($event.target).checked })" /> Confidential: only helpdesk managers and the ticket's team see these tickets</label>
          </section>

          @if (selectedType(); as type) {
            <section class="hd-panel">
              <div class="hd-panel__head"><h2>Sub types <span class="hd-meta" style="display:inline">· {{ type.requestTypes?.length ?? 0 }}</span></h2><button type="button" class="btn btn--sm" (click)="editSub(null)">Add sub type</button></div>
              <div class="hd-table-wrap">
                <table class="hd-table" style="min-width: 44rem">
                  <thead><tr><th>Sub type</th><th>Team</th><th>Approval</th><th>Reply / resolve</th><th>Extra fields</th><th>Status</th><th></th></tr></thead>
                  <tbody>
                    @for (sub of type.requestTypes ?? []; track sub.id) {
                      <tr>
                        <td>{{ sub.name }}</td>
                        <td>{{ sub.teamName ?? '' }}@if (!sub.teamName) {<span class="hd-sub">{{ type.defaultTeamName ? type.defaultTeamName + ' (default)' : 'Owner' }}</span>}</td>
                        <td [class.hd-meta]="sub.approval === 'None'">{{ approvalText[sub.approval] }}</td>
                        <td class="hd-num">{{ sub.effectiveResponseHours }} h / {{ sub.effectiveResolutionHours }} h</td>
                        <td [class.hd-meta]="!sub.fields.length">{{ sub.fields.length ? sub.fields.length + (sub.fields.length > 1 ? ' fields' : ' field') : 'None' }}</td>
                        <td><span [class]="'hd-status ' + (sub.isActive ? 'hd-status--res' : 'hd-status--closed')">{{ sub.isActive ? 'Active' : 'Off' }}</span></td>
                        <td><button type="button" class="btn btn--sm" (click)="editSub(sub)">Edit</button></td>
                      </tr>
                    } @empty {
                      <tr><td colspan="7" class="hd-empty">No sub types yet. Tickets go to the type as a whole.</td></tr>
                    }
                  </tbody>
                </table>
              </div>
            </section>
          }
        </div>
      </div>
    } @else {
      <section class="hd-panel">
        <div class="hd-panel__head"><h2>Resolver teams</h2><button type="button" class="btn btn--sm" (click)="editTeam(null)">New team</button></div>
        <div class="hd-table-wrap">
          <table class="hd-table su-team-table">
            <thead><tr><th>Team</th><th>Lead</th><th>Members</th><th>Assign tickets by</th><th>Open tickets</th><th>Serves</th><th></th></tr></thead>
            <tbody>
              @for (team of teams(); track team.id) {
                <tr>
                  <td [class.su-off]="!team.isActive">{{ team.name }}@if (!team.isActive) {<span class="hd-sub">Off</span>}</td>
                  <td>{{ team.leadName ?? '—' }}</td>
                  <td>{{ team.members.length }}<span class="hd-sub">{{ memberNames(team) }}</span></td>
                  <td>{{ ruleText(team.assignment) }}</td>
                  <td class="hd-num">{{ openOf(team) }}</td>
                  <td class="hd-meta">{{ team.desks.length ? team.desks.join(', ') : 'Not used yet' }}</td>
                  <td><button type="button" class="btn btn--sm" (click)="editTeam(team)">Edit</button></td>
                </tr>
              } @empty {
                <tr><td colspan="7" class="hd-empty">No teams yet. Create one, then choose it on a type or sub type.</td></tr>
              }
            </tbody>
          </table>
        </div>
      </section>
    }

    <gggs-side-panel [(visible)]="subOpen" [title]="subId() ? 'Edit sub type' : 'New sub type'" [subtitle]="selectedType()?.name ?? ''" saveLabel="Save sub type" [busy]="busy()" [error]="formError()" [saveDisabled]="!subForm().name.trim()" (save)="saveSub()">
      <div class="hd-grid2">
        <label class="field"><span class="field__label">Sub type name <b class="hd-req">*</b></span><input type="text" maxlength="100" placeholder="For example: JIRA access" [value]="subForm().name" (input)="patchSub({ name: $any($event.target).value })" /></label>
        <label class="field">
          <span class="field__label">Resolver team</span>
          <select [value]="subForm().teamId" (change)="patchSub({ teamId: $any($event.target).value })">
            <option value="">The type's default team</option>
            @for (team of teams(); track team.id) { <option [value]="team.id" [selected]="team.id === subForm().teamId">{{ team.name }}</option> }
          </select>
        </label>
        <label class="field">
          <span class="field__label">Approval</span>
          <select [value]="subForm().approval" (change)="patchSub({ approval: $any($event.target).value })">
            @for (option of approvals; track option.value) { <option [value]="option.value" [selected]="option.value === subForm().approval">{{ option.value === 'DeskOwner' ? 'Type owner' : option.label }}</option> }
          </select>
          <span class="field__hint">Project manager approval asks the requester for the project.</span>
        </label>
        <label class="field">
          <span class="field__label">Targets</span>
          <select [value]="subForm().ownTargets ? 'own' : 'type'" (change)="patchSub({ ownTargets: $any($event.target).value === 'own' })">
            <option value="type">Same as the type</option>
            <option value="own">Own targets</option>
          </select>
        </label>
      </div>
      @if (subForm().ownTargets) {
        <div class="su-pair">
          <label>Reply within <input type="number" min="1" max="720" [value]="subForm().responseHours" (input)="patchSub({ responseHours: +$any($event.target).value })" /> hours</label>
          <label>Resolve within <input type="number" min="1" max="2160" [value]="subForm().resolutionHours" (input)="patchSub({ resolutionHours: +$any($event.target).value })" /> hours</label>
        </div>
      }
      <label class="field"><span class="field__label">Hint for people raising it</span><input type="text" maxlength="300" [value]="subForm().description" (input)="patchSub({ description: $any($event.target).value })" /></label>
      <fieldset class="su-fields">
        <legend>Extra fields asked when raising</legend>
        @for (field of subForm().fields; track $index; let index = $index) {
          <div class="su-field">
            <input type="text" maxlength="80" placeholder="Label, for example: Repository URL" aria-label="Field label" [value]="field.label" (input)="patchField(index, { label: $any($event.target).value })" />
            <select aria-label="Field type" [value]="field.kind" (change)="patchField(index, { kind: $any($event.target).value })">
              @for (kind of kinds; track kind.value) { <option [value]="kind.value" [selected]="kind.value === field.kind">{{ kind.label }}</option> }
            </select>
            <label class="hd-flag"><input type="checkbox" [checked]="field.required" (change)="patchField(index, { required: $any($event.target).checked })" /> Required</label>
            <button type="button" class="btn btn--sm" (click)="removeField(index)">Remove</button>
            @if (field.kind === 'Choice') {
              <input class="su-options" type="text" placeholder="Choices, separated by commas: Read, Write, Admin" aria-label="Choices" [value]="field.options" (input)="patchField(index, { options: $any($event.target).value })" />
            }
          </div>
        } @empty {
          <p class="hd-meta">No extra fields. The form asks for title, description, priority and attachments.</p>
        }
        <button type="button" class="btn btn--sm" style="justify-self:start" [disabled]="subForm().fields.length >= 10" (click)="addField()">Add field</button>
      </fieldset>
      <label class="hd-flag"><input type="checkbox" [checked]="subForm().isActive" (change)="patchSub({ isActive: $any($event.target).checked })" /> Active</label>
    </gggs-side-panel>

    <gggs-side-panel [(visible)]="teamOpen" [title]="teamId() ? 'Edit team' : 'New team'" subtitle="Resolver team" saveLabel="Save team" [busy]="busy()" [error]="formError()" [saveDisabled]="!teamForm().name.trim()" (save)="saveTeam()">
      <label class="field"><span class="field__label">Team name <b class="hd-req">*</b></span><input type="text" maxlength="100" placeholder="For example: Desktop support" [value]="teamForm().name" (input)="patchTeam({ name: $any($event.target).value })" /></label>
      <div class="field">
        <span class="field__label">Team lead</span>
        @if (teamForm().lead; as lead) {
          <span class="hd-chips"><span class="hd-chip">{{ lead.name }}<button type="button" aria-label="Remove lead" (click)="patchTeam({ lead: null })">×</button></span></span>
        } @else {
          <gggs-person-picker [search]="people" label="Team lead" (picked)="patchTeam({ lead: $event })" />
        }
        <span class="field__hint">Hears when the team's tickets miss a target.</span>
      </div>
      <label class="field">
        <span class="field__label">Assign new tickets by</span>
        <select [value]="teamForm().assignment" (change)="patchTeam({ assignment: $any($event.target).value })">
          @for (rule of rules; track rule.value) { <option [value]="rule.value" [selected]="rule.value === teamForm().assignment">{{ rule.label }}</option> }
        </select>
        <span class="field__hint">{{ ruleHint(teamForm().assignment) }}</span>
      </label>
      <div class="field">
        <span class="field__label">Members</span>
        @if (teamForm().members.length) {
          <div class="hd-chips">
            @for (member of teamForm().members; track member.id) {
              <span class="hd-chip">{{ member.name }}<button type="button" [attr.aria-label]="'Remove ' + member.name" (click)="removeMember(member.id)">×</button></span>
            }
          </div>
        }
        <gggs-person-picker [search]="people" label="Add member" placeholder="Add a member" (picked)="addMember($event)" />
      </div>
      <label class="hd-flag"><input type="checkbox" [checked]="teamForm().isActive" (change)="patchTeam({ isActive: $any($event.target).checked })" /> Active</label>
    </gggs-side-panel>
  `,
})
export class HelpdeskSetupPage {
  private readonly api = inject(HelpdeskApi);

  protected readonly people = (term: string) => this.api.people(term);

  protected readonly approvals = HELPDESK_APPROVALS;
  protected readonly approvalText = APPROVAL_TEXT;
  protected readonly kinds = REQUEST_FIELD_KINDS;
  protected readonly rules = TEAM_ASSIGNMENTS;

  protected readonly tab = signal<'types' | 'teams'>('types');
  protected readonly types = signal<readonly HelpdeskCategoryItem[]>([]);
  protected readonly teams = signal<readonly HelpdeskTeamItem[]>([]);
  protected readonly loaded = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly formError = signal<string | null>(null);

  protected readonly typeId = signal<string | null>(null);
  protected readonly typeForm = signal<HelpdeskCategoryInput>(blankType());
  protected readonly owner = signal<PickedPerson | null>(null);
  protected readonly selectedType = computed(() => this.types().find((type) => type.id === this.typeId()) ?? null);

  protected readonly subOpen = signal(false);
  protected readonly subId = signal<string | null>(null);
  protected readonly subForm = signal<SubForm>(this.blankSub());

  protected readonly teamOpen = signal(false);
  protected readonly teamId = signal<string | null>(null);
  protected readonly teamForm = signal<TeamForm>({ name: '', lead: null, assignment: 'RoundRobin', members: [], isActive: true });

  constructor() {
    Promise.all([this.api.categories(), this.api.teams()]).then(
      ([types, teams]) => {
        this.types.set(types);
        this.teams.set(teams);
        this.loaded.set(true);
        this.selectType(types[0] ?? null);
      },
      (error: unknown) => {
        this.error.set(message(error, 'The helpdesk setup could not be loaded.'));
        this.loaded.set(true);
      },
    );
  }

  protected ruleText(rule: TeamAssignment): string {
    return TEAM_ASSIGNMENTS.find((row) => row.value === rule)?.label ?? rule;
  }

  protected ruleHint(rule: TeamAssignment): string {
    return TEAM_ASSIGNMENTS.find((row) => row.value === rule)?.hint ?? '';
  }

  protected memberNames(team: HelpdeskTeamItem): string {
    return team.members.map((member) => member.name ?? 'Someone').join(', ');
  }

  protected openOf(team: HelpdeskTeamItem): number {
    return team.members.reduce((sum, member) => sum + member.openTickets, 0);
  }

  // ----- Types --------------------------------------------------------------------------------

  protected selectType(type: HelpdeskCategoryItem | null): void {
    this.typeId.set(type?.id ?? null);
    this.owner.set(type?.ownerEmployeeId ? { id: type.ownerEmployeeId, name: type.ownerName ?? 'Owner' } : null);
    this.typeForm.set(
      type
        ? {
            code: type.code,
            name: type.name,
            description: type.description ?? null,
            ownerEmployeeId: type.ownerEmployeeId ?? null,
            responseHours: type.responseHours,
            resolutionHours: type.resolutionHours,
            isConfidential: type.isConfidential,
            isActive: type.isActive,
            defaultTeamId: type.defaultTeamId ?? null,
            color: type.color ?? null,
            icon: type.icon ?? null,
          }
        : blankType(),
    );
  }

  protected patchType(change: Partial<HelpdeskCategoryInput>): void {
    this.typeForm.update((form) => ({ ...form, ...change }));
  }

  protected setOwner(person: PickedPerson | null): void {
    this.owner.set(person);
    this.patchType({ ownerEmployeeId: person?.id ?? null });
  }

  protected saveType(): Promise<void> {
    const code = this.typeForm().code.trim().toUpperCase();
    return this.run(async () => {
      const types = await this.api.saveCategory(this.typeId(), this.typeForm());
      this.types.set(types);
      this.selectType(types.find((type) => type.code === code) ?? null);
    }, false);
  }

  // ----- Sub types ----------------------------------------------------------------------------

  protected editSub(sub: HelpdeskRequestTypeItem | null): void {
    const type = this.selectedType();
    this.subId.set(sub?.id ?? null);
    this.subForm.set(
      sub
        ? {
            name: sub.name,
            description: sub.description ?? '',
            teamId: sub.teamId ?? '',
            approval: sub.approval,
            ownTargets: (sub.responseHours ?? null) !== null,
            responseHours: sub.effectiveResponseHours,
            resolutionHours: sub.effectiveResolutionHours,
            isActive: sub.isActive,
            sortOrder: sub.sortOrder,
            fields: sub.fields.map((field) => ({ label: field.label, kind: field.kind, required: field.required, options: (field.options ?? []).join(', ') })),
          }
        : { ...this.blankSub(), responseHours: type?.responseHours ?? 8, resolutionHours: type?.resolutionHours ?? 48 },
    );
    this.formError.set(null);
    this.subOpen.set(true);
  }

  protected patchSub(change: Partial<SubForm>): void {
    this.subForm.update((form) => ({ ...form, ...change }));
  }

  protected addField(): void {
    this.patchSub({ fields: [...this.subForm().fields, { label: '', kind: 'Text', required: false, options: '' }] });
  }

  protected patchField(index: number, change: Partial<FieldRow>): void {
    this.patchSub({ fields: this.subForm().fields.map((field, at) => (at === index ? { ...field, ...change } : field)) });
  }

  protected removeField(index: number): void {
    this.patchSub({ fields: this.subForm().fields.filter((_, at) => at !== index) });
  }

  protected saveSub(): Promise<void> {
    const type = this.selectedType();
    const form = this.subForm();
    if (!type) {
      return Promise.resolve();
    }

    return this.run(async () => {
      this.types.set(
        await this.api.saveRequestType(type.id, this.subId(), {
          name: form.name,
          description: form.description.trim() || null,
          teamId: form.teamId || null,
          approval: form.approval,
          responseHours: form.ownTargets ? form.responseHours : null,
          resolutionHours: form.ownTargets ? form.resolutionHours : null,
          fields: form.fields.map((field) => ({
            label: field.label,
            kind: field.kind,
            required: field.required,
            options: field.kind === 'Choice' ? field.options.split(',').map((option) => option.trim()).filter(Boolean) : null,
          })),
          sortOrder: form.sortOrder,
          isActive: form.isActive,
        }),
      );
      this.subOpen.set(false);
    });
  }

  // ----- Teams --------------------------------------------------------------------------------

  protected editTeam(team: HelpdeskTeamItem | null): void {
    this.teamId.set(team?.id ?? null);
    this.teamForm.set(
      team
        ? {
            name: team.name,
            lead: team.leadEmployeeId ? { id: team.leadEmployeeId, name: team.leadName ?? 'Lead' } : null,
            assignment: team.assignment,
            members: team.members.map((member) => ({ id: member.employeeId, name: member.name ?? 'Member' })),
            isActive: team.isActive,
          }
        : { name: '', lead: null, assignment: 'RoundRobin', members: [], isActive: true },
    );
    this.formError.set(null);
    this.teamOpen.set(true);
  }

  protected patchTeam(change: Partial<TeamForm>): void {
    this.teamForm.update((form) => ({ ...form, ...change }));
  }

  protected addMember(person: PickedPerson): void {
    if (!this.teamForm().members.some((member) => member.id === person.id)) {
      this.patchTeam({ members: [...this.teamForm().members, person] });
    }
  }

  protected removeMember(id: string): void {
    this.patchTeam({ members: this.teamForm().members.filter((member) => member.id !== id) });
  }

  protected saveTeam(): Promise<void> {
    const form = this.teamForm();
    return this.run(async () => {
      this.teams.set(
        await this.api.saveTeam(this.teamId(), {
          name: form.name,
          leadEmployeeId: form.lead?.id ?? null,
          assignment: form.assignment,
          memberEmployeeIds: form.members.map((member) => member.id),
          isActive: form.isActive,
        }),
      );
      this.types.set(await this.api.categories());
      this.teamOpen.set(false);
    });
  }

  private blankSub(): SubForm {
    return { name: '', description: '', teamId: '', approval: 'None', ownTargets: false, responseHours: 8, resolutionHours: 48, isActive: true, sortOrder: 0, fields: [] };
  }

  private async run(work: () => Promise<void>, inPanel = true): Promise<void> {
    this.busy.set(true);
    this.formError.set(null);
    this.error.set(null);
    try {
      await work();
    } catch (error) {
      const text = message(error, 'That could not be saved.');
      if (inPanel) {
        this.formError.set(text);
      } else {
        this.error.set(text);
      }
    } finally {
      this.busy.set(false);
    }
  }
}
