import { ChangeDetectionStrategy, Component, computed, effect, inject, input, model, output, signal, untracked } from '@angular/core';
import { HelpdeskApi } from '@gggs/shared/experience';
import type { HelpdeskCategoryItem, HelpdeskRequestTypeItem, RequestField, TicketPriority, TicketRaiseContext } from '@gggs/shared/models';
import { PersonPicker, SidePanel } from '@gggs/shared/ui';
import type { PickedPerson } from '@gggs/shared/ui';
import { TICKET_PRIORITIES } from '@gggs/shared/models';
import { ATTACHMENT_TYPES, attachmentProblem, fileSize, hoursText, message, targetHours } from './helpdesk-shared';

/**
 * Raising a ticket, in a panel from the right: Type and Sub type, whom it is for, the details that
 * sub type asks for, attachments and people copied in, with a note on where it will go.
 */
@Component({
  selector: 'gggs-hd-raise-panel',
  imports: [SidePanel, PersonPicker],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./hd-base.css'],
  styles: `
    :host { display: contents; }
    .rp-fieldset { border: 1px solid var(--gggs-color-border); border-radius: var(--gggs-radius-md, 0.5rem); padding: 0.85rem; margin: 0; display: grid; gap: 0.75rem; }
    .rp-fieldset legend { padding: 0 0.35rem; font-size: 0.75rem; font-weight: 500; color: var(--gggs-color-text-muted); }
    .rp-radios { display: flex; gap: 1rem; flex-wrap: wrap; }
    .rp-radios label { display: flex; gap: 0.4rem; align-items: center; font-size: 0.875rem; cursor: pointer; }
    .rp-drop { position: relative; display: block; padding: 0.85rem; border: 1px dashed var(--gggs-color-border-strong); border-radius: var(--gggs-radius-md, 0.5rem); text-align: center; font-size: 0.8125rem; color: var(--gggs-color-text-muted); cursor: pointer; }
    .rp-drop b { color: var(--gggs-color-text); font-weight: 500; }
    .rp-drop input { position: absolute; inset: 0; opacity: 0; cursor: pointer; }
    .field__error { font-size: 0.75rem; color: var(--gggs-color-danger); }
  `,
  template: `
    <gggs-side-panel [(visible)]="visible" title="Raise a ticket" subtitle="Choose the type and sub type; the form asks only what that team needs." saveLabel="Submit" [busy]="busy()" [error]="error()" (save)="submit()">
      <div class="hd-grid2">
        <label class="field">
          <span class="field__label">Type <b class="hd-req">*</b></span>
          <select [value]="typeId()" (change)="pickType($any($event.target).value)" [class.is-invalid]="tried() && !typeId()">
            <option value="">Select</option>
            @for (type of types(); track type.id) {
              <option [value]="type.id" [selected]="type.id === typeId()">{{ type.name }}</option>
            }
          </select>
          @if (tried() && !typeId()) { <span class="field__error">Choose a type.</span> }
        </label>
        <label class="field">
          <span class="field__label">Sub type @if (subTypes().length) {<b class="hd-req">*</b>}</span>
          <select [value]="subId()" (change)="subId.set($any($event.target).value); answers.set({})" [disabled]="!subTypes().length" [class.is-invalid]="tried() && needsSub() && !subId()">
            <option value="">{{ !typeId() ? 'Choose a type first' : subTypes().length ? 'Select' : 'None for this type' }}</option>
            @for (sub of subTypes(); track sub.id) {
              <option [value]="sub.id" [selected]="sub.id === subId()">{{ sub.name }}</option>
            }
          </select>
          @if (tried() && needsSub() && !subId()) { <span class="field__error">Choose a sub type.</span> }
        </label>
      </div>

      <div class="field">
        <span class="field__label">Requested for</span>
        <div class="rp-radios" role="radiogroup" aria-label="Requested for">
          <label><input type="radio" name="hd-for" [checked]="!forOther()" (change)="setForOther(false)" /> Myself</label>
          <label><input type="radio" name="hd-for" [checked]="forOther()" (change)="setForOther(true)" /> Someone else</label>
        </div>
      </div>
      @if (forOther()) {
        <div class="field">
          <span class="field__label">Employee <b class="hd-req">*</b></span>
          @if (forPerson(); as person) {
            <span class="hd-chips"><span class="hd-chip">{{ person.name }}<button type="button" aria-label="Change employee" (click)="forPerson.set(null)">×</button></span></span>
          } @else {
            <gggs-person-picker [search]="people" label="Employee" placeholder="Search by name or employee code" (picked)="forPerson.set($event)" />
          }
          @if (tried() && !forPerson()) { <span class="field__error">Choose the employee.</span> }
        </div>
      }

      <label class="field">
        <span class="field__label">Title <b class="hd-req">*</b></span>
        <input type="text" maxlength="200" placeholder="Short summary of what you need" [value]="subject()" (input)="subject.set($any($event.target).value)" [class.is-invalid]="tried() && !subject().trim()" />
        @if (tried() && !subject().trim()) { <span class="field__error">Enter a title.</span> }
      </label>

      @if (sub()?.fields?.length) {
        <fieldset class="rp-fieldset">
          <legend>Needed for {{ sub()!.name }}</legend>
          <div class="hd-grid2">
            @for (field of sub()!.fields; track field.label) {
              <div class="field">
                <span class="field__label">{{ field.label }}@if (field.required) {<b class="hd-req"> *</b>}</span>
                @switch (field.kind) {
                  @case ('Choice') {
                    <select [attr.aria-label]="field.label" [value]="answer(field)" (change)="setAnswer(field, $any($event.target).value)">
                      <option value="">Select</option>
                      @for (option of field.options ?? []; track option) { <option [value]="option" [selected]="option === answer(field)">{{ option }}</option> }
                    </select>
                  }
                  @case ('YesNo') {
                    <select [attr.aria-label]="field.label" [value]="answer(field)" (change)="setAnswer(field, $any($event.target).value)">
                      <option value="">Select</option><option>Yes</option><option>No</option>
                    </select>
                  }
                  @default {
                    <input [attr.aria-label]="field.label" [type]="inputType(field)" maxlength="500" [value]="answer(field)" (input)="setAnswer(field, $any($event.target).value)" />
                  }
                }
                @if (tried() && field.required && !answer(field).trim()) { <span class="field__error">Fill this in.</span> }
              </div>
            }
          </div>
        </fieldset>
      }

      <label class="field">
        <span class="field__label">Description <b class="hd-req">*</b></span>
        <textarea rows="5" maxlength="4000" placeholder="What happened, since when, and what you have tried" [value]="description()" (input)="description.set($any($event.target).value)" [class.is-invalid]="tried() && !description().trim()"></textarea>
        @if (tried() && !description().trim()) { <span class="field__error">Describe the problem.</span> }
      </label>

      <div class="hd-grid2">
        <label class="field">
          <span class="field__label">Priority</span>
          <select [value]="priority()" (change)="priority.set($any($event.target).value)">
            @for (option of priorities; track option) { <option [value]="option" [selected]="option === priority()">{{ option }}</option> }
          </select>
        </label>
        @if (sub()?.approval === 'ProjectManager') {
          <label class="field">
            <span class="field__label">Project <b class="hd-req">*</b></span>
            <select [value]="projectId()" (change)="projectId.set($any($event.target).value)">
              <option value="">Select</option>
              @for (project of context()?.projects ?? []; track project.id) { <option [value]="project.id" [selected]="project.id === projectId()">{{ project.name }}</option> }
            </select>
            @if (context() && !context()!.projects.length) {
              <span class="field__hint">{{ forOther() ? 'They are' : 'You are' }} not on a project now, so this cannot be approved.</span>
            } @else if (tried() && !projectId()) {
              <span class="field__error">Choose the project.</span>
            }
          </label>
        }
      </div>

      <div class="field">
        <span class="field__label">Attachments</span>
        <label class="rp-drop"><b>Choose files</b> or drag them here<br />PDF, JPEG or PNG, up to 5 MB each<input type="file" multiple [accept]="accept" (change)="addFiles($event)" /></label>
        @if (files().length) {
          <div class="hd-chips">
            @for (file of files(); track file.name) {
              <span class="hd-chip">{{ file.name }} · {{ size(file.size) }}<button type="button" [attr.aria-label]="'Remove ' + file.name" (click)="removeFile(file)">×</button></span>
            }
          </div>
        }
      </div>

      <div class="field">
        <span class="field__label">CC</span>
        @if (cc().length) {
          <div class="hd-chips">
            @for (person of cc(); track person.id) {
              <span class="hd-chip">{{ person.name }}<button type="button" [attr.aria-label]="'Remove ' + person.name" (click)="removeCc(person.id)">×</button></span>
            }
          </div>
        }
        <gggs-person-picker [search]="people" label="CC" placeholder="Add colleagues who should get updates" (picked)="addCc($event)" />
      </div>

      @if (type(); as t) {
        <dl class="hd-note">
          <div><dt>Goes to</dt><dd>{{ team() }}</dd></div>
          <div><dt>Approval</dt><dd>{{ approver() }}</dd></div>
          <div><dt>First reply</dt><dd>Within {{ hours(reply()) }} at {{ priority() }} priority</dd></div>
          <div><dt>Resolution</dt><dd>Within {{ hours(resolve()) }}</dd></div>
        </dl>
      }
    </gggs-side-panel>
  `,
})
export class RaisePanel {
  private readonly api = inject(HelpdeskApi);

  protected readonly people = (term: string) => this.api.people(term);

  readonly visible = model(false);
  /** A title to start from, such as the question handed over by the help assistant. */
  readonly presetSubject = input<string | null>(null);
  readonly presetDescription = input<string | null>(null);
  readonly raised = output<string>();

  protected readonly priorities = TICKET_PRIORITIES;
  protected readonly accept = ATTACHMENT_TYPES;
  protected readonly size = fileSize;
  protected readonly hours = hoursText;

  protected readonly types = signal<readonly HelpdeskCategoryItem[]>([]);
  protected readonly context = signal<TicketRaiseContext | null>(null);
  protected readonly typeId = signal('');
  protected readonly subId = signal('');
  protected readonly forOther = signal(false);
  protected readonly forPerson = signal<PickedPerson | null>(null);
  protected readonly subject = signal('');
  protected readonly description = signal('');
  protected readonly priority = signal<TicketPriority>('Medium');
  protected readonly projectId = signal('');
  protected readonly answers = signal<Readonly<Record<string, string>>>({});
  protected readonly files = signal<readonly File[]>([]);
  protected readonly cc = signal<readonly PickedPerson[]>([]);
  protected readonly tried = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly type = computed(() => this.types().find((type) => type.id === this.typeId()) ?? null);
  protected readonly subTypes = computed(() => (this.type()?.requestTypes ?? []).filter((sub) => sub.isActive));
  protected readonly sub = computed<HelpdeskRequestTypeItem | null>(() => this.subTypes().find((sub) => sub.id === this.subId()) ?? null);
  protected readonly needsSub = computed(() => this.subTypes().length > 0);
  protected readonly reply = computed(() => targetHours(this.sub()?.effectiveResponseHours ?? this.type()?.responseHours ?? 8, this.priority()));
  protected readonly resolve = computed(() => targetHours(this.sub()?.effectiveResolutionHours ?? this.type()?.resolutionHours ?? 48, this.priority()));
  protected readonly team = computed(() => this.sub()?.teamName ?? this.type()?.defaultTeamName ?? this.type()?.ownerName ?? `The ${this.type()?.name ?? ''} queue`);

  protected readonly approver = computed(() => {
    const sub = this.sub();
    if (!sub) {
      return this.needsSub() ? 'Depends on the sub type' : 'Not needed';
    }

    switch (sub.approval) {
      case 'ReportingManager':
        return this.context()?.managerName ? `${this.context()!.managerName} (reporting manager)` : 'Reporting manager';
      case 'ProjectManager': {
        const project = this.context()?.projects.find((row) => row.id === this.projectId());
        return project?.managerName ? `${project.managerName} (project manager)` : 'The project manager of the project you choose';
      }
      case 'DeskOwner':
        return this.type()?.ownerName ? `${this.type()!.ownerName} (type owner)` : 'Type owner';
      default:
        return 'Not needed';
    }
  });

  private readonly valid = computed(
    () =>
      !!this.type() &&
      (!this.needsSub() || !!this.sub()) &&
      !!this.subject().trim() &&
      !!this.description().trim() &&
      (!this.forOther() || !!this.forPerson()) &&
      (this.sub()?.approval !== 'ProjectManager' || !!this.projectId()) &&
      (this.sub()?.fields ?? []).every((field) => !field.required || !!this.answers()[field.label]?.trim()),
  );

  constructor() {
    // A fresh form each time it opens.
    effect(() => {
      if (this.visible()) {
        untracked(() => this.reset());
      }
    });

    // The approver depends on whom it is for: their manager and their projects.
    effect(() => {
      const open = this.visible();
      const other = this.forOther();
      const person = this.forPerson()?.id ?? null;
      untracked(() => {
        this.context.set(null);
        this.projectId.set('');
        if (!open || (other && !person)) {
          return;
        }

        this.api.raiseContext(other ? person : null).then((context) => this.context.set(context), () => undefined);
      });
    });
  }

  protected pickType(id: string): void {
    this.typeId.set(id);
    this.subId.set('');
    this.answers.set({});
  }

  protected setForOther(value: boolean): void {
    this.forOther.set(value);
    if (!value) {
      this.forPerson.set(null);
    }
  }

  protected answer(field: RequestField): string {
    return this.answers()[field.label] ?? '';
  }

  protected setAnswer(field: RequestField, value: string): void {
    this.answers.update((answers) => ({ ...answers, [field.label]: value }));
  }

  protected inputType(field: RequestField): string {
    return field.kind === 'Number' ? 'number' : field.kind === 'Date' ? 'date' : field.kind === 'Month' ? 'month' : 'text';
  }

  protected addFiles(event: Event): void {
    const input = event.target as HTMLInputElement;
    const chosen = Array.from(input.files ?? []);
    input.value = '';
    this.error.set(chosen.map(attachmentProblem).find(Boolean) ?? null);
    const ok = chosen.filter((file) => !attachmentProblem(file) && !this.files().some((other) => other.name === file.name));
    this.files.set([...this.files(), ...ok].slice(0, 10));
  }

  protected removeFile(file: File): void {
    this.files.set(this.files().filter((other) => other !== file));
  }

  protected addCc(person: PickedPerson): void {
    if (!this.cc().some((other) => other.id === person.id)) {
      this.cc.set([...this.cc(), person]);
    }
  }

  protected removeCc(id: string): void {
    this.cc.set(this.cc().filter((person) => person.id !== id));
  }

  protected async submit(): Promise<void> {
    this.tried.set(true);
    if (!this.valid() || this.busy()) {
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    try {
      const view = await this.api.raise({
        categoryId: this.typeId(),
        requestTypeId: this.sub()?.id ?? null,
        subject: this.subject(),
        description: this.description(),
        priority: this.priority(),
        forEmployeeId: this.forOther() ? (this.forPerson()?.id ?? null) : null,
        projectId: this.projectId() || null,
        fields: this.answers(),
        cc: this.cc().map((person) => person.id),
      });
      const failed: string[] = [];
      for (const file of this.files()) {
        await this.api.attach(view.ticket.id, file).catch(() => failed.push(file.name));
      }

      this.visible.set(false);
      this.raised.emit(view.ticket.id);
      if (failed.length) {
        this.error.set(`The ticket was raised, but these files did not upload: ${failed.join(', ')}.`);
      }
    } catch (error) {
      this.error.set(message(error, 'The ticket could not be raised.'));
    } finally {
      this.busy.set(false);
    }
  }

  private reset(): void {
    this.typeId.set('');
    this.subId.set('');
    this.forOther.set(false);
    this.forPerson.set(null);
    this.subject.set((this.presetSubject() ?? '').slice(0, 200));
    this.description.set(this.presetDescription() ?? '');
    this.priority.set('Medium');
    this.answers.set({});
    this.files.set([]);
    this.cc.set([]);
    this.tried.set(false);
    this.error.set(null);
    if (!this.types().length) {
      this.api.categories().then((types) => this.types.set(types.filter((type) => type.isActive)), (error: unknown) => this.error.set(message(error, 'The ticket types could not be loaded.')));
    }
  }
}
