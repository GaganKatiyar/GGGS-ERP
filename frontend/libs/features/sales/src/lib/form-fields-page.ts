import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { SalesApi } from '@gggs/shared/delivery';
import { MasterDataApi } from '@gggs/shared/master-data';
import type { FormFieldItem, FormFieldType, LookupList } from '@gggs/shared/models';
import { SidePanel } from '@gggs/shared/ui';
import { message } from './sales-shared';

const SECTIONS = ['Booking', 'Sales team', 'Customer', 'Contacts', 'Project', 'Billing', 'Documents', 'Notes', 'Additional details'] as const;

const TYPE_LABEL: Readonly<Record<FormFieldType, string>> = {
  Text: 'Text',
  LongText: 'Long text',
  Number: 'Number',
  Money: 'Money',
  Date: 'Date',
  Dropdown: 'Dropdown',
  MultiSelect: 'Multi-select',
  YesNo: 'Yes / no',
  Person: 'Person',
};

/** What the booking form asks for: switch standard fields off, and add, edit or remove your own. */
@Component({
  selector: 'gggs-form-fields-page',
  imports: [ReactiveFormsModule, SidePanel],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./sales-3d.css', './sales-list.css', './sales-form.css'],
  styles: `
    .ff { display: grid; grid-template-columns: 13rem minmax(0, 1fr) 18rem; gap: 0.9rem; align-items: start; }
    @media (max-width: 1180px) { .ff { grid-template-columns: 12rem minmax(0, 1fr); } .ff-help { grid-column: 1 / -1; } }
    @media (max-width: 760px) { .ff { grid-template-columns: 1fr; } }
    .ff-main { display: grid; gap: 0.75rem; min-width: 0; }
    .ff-nav { display: grid; padding: 0.35rem; }
    .ff-nav button { display: flex; justify-content: space-between; gap: 0.5rem; border: 0; background: none; padding: 0.5rem 0.6rem; border-radius: 0.5rem; cursor: pointer; text-align: start; color: var(--gggs-color-text-subtle); }
    .ff-nav button:hover { background: var(--gggs-color-surface-sunken); }
    .ff-nav button[aria-current='true'] { background: var(--gggs-color-primary-subtle); color: var(--gggs-color-primary); font-weight: 600; }
    .ff-kind { font-size: 0.66rem; font-weight: 700; letter-spacing: 0.04em; text-transform: uppercase; padding: 0.05rem 0.4rem; border-radius: 0.3rem; border: 1px solid currentColor; }
    .ff-kind--Core { color: var(--gggs-color-text-muted); }
    .ff-kind--Standard { color: var(--gggs-color-text-subtle); }
    .ff-kind--Custom { color: var(--gggs-color-info); }
    .ff-preview { border: 1px dashed var(--gggs-color-border-strong); border-radius: 0.65rem; padding: 0.75rem; background: var(--gggs-color-surface); }
    .ff-help ul { margin: 0; padding-inline-start: 1.1rem; display: grid; gap: 0.3rem; font-size: 0.8125rem; }
    .ff-check { display: flex; gap: 0.5rem; align-items: center; }
    .ff-acts { text-align: end; white-space: nowrap; }
  `,
  template: `
    <div class="s-head">
      <h1>Form fields</h1>
      <span class="small muted">Choose what the booking form asks for. Changes apply to bookings from now on.</span>
      <div class="s-end"><button class="btn btn--primary" type="button" (click)="openPanel(null)"><i class="pi pi-plus" aria-hidden="true"></i> Add field</button></div>
    </div>

    @if (error()) {
      <p class="s-note s-note--crit" role="alert">{{ error() }}</p>
    }

    <div class="ff">
      <nav class="s-card ff-nav" aria-label="Form sections">
        @for (name of sections; track name) {
          <button type="button" [attr.aria-current]="section() === name" (click)="section.set(name)">
            <span>{{ name }}</span><span class="muted xs num">{{ shownIn(name) }}</span>
          </button>
        }
      </nav>

      <div class="ff-main">
        <section class="s-card">
          <div class="s-bar">
            <h2 style="flex: 1">{{ section() }}</h2>
            <span class="xs muted"><span class="ff-kind ff-kind--Core">core</span> always asked · <span class="ff-kind ff-kind--Standard">standard</span> can be switched off · <span class="ff-kind ff-kind--Custom">custom</span> added by you</span>
          </div>
          <table class="s-table">
            <colgroup><col style="width: 38%" /><col style="width: 15%" /><col style="width: 13%" /><col style="width: 11%" /><col style="width: 11%" /><col style="width: 12%" /></colgroup>
            <thead><tr><th>Field</th><th>Type</th><th>Kind</th><th>Required</th><th>Shown</th><th></th></tr></thead>
            <tbody>
              @if (loading()) {
                <tr><td colspan="6" class="s-empty">Loading…</td></tr>
              } @else {
                @for (field of inSection(); track field.id) {
                  <tr>
                    <td [title]="field.label"><span class="s-two">{{ field.label }}</span>@if (field.help) {<span class="s-two">{{ field.help }}</span>}</td>
                    <td>{{ typeLabel[field.type] }}</td>
                    <td><span [class]="'ff-kind ff-kind--' + field.kind">{{ field.kind === 'Standard' ? 'standard' : field.kind.toLowerCase() }}</span></td>
                    <td><label class="s-sw"><input type="checkbox" [checked]="field.required" [disabled]="field.kind === 'Core' || busy()" [attr.aria-label]="field.label + ' required'" (change)="configure(field, field.visible, $any($event.target).checked)" /><span></span></label></td>
                    <td><label class="s-sw"><input type="checkbox" [checked]="field.visible" [disabled]="field.kind === 'Core' || busy()" [attr.aria-label]="field.label + ' shown'" (change)="configure(field, $any($event.target).checked, field.required)" /><span></span></label></td>
                    <td class="ff-acts">
                      @if (field.kind === 'Custom') {
                        <button class="s-x" type="button" [attr.aria-label]="'Edit ' + field.label" (click)="openPanel(field)"><i class="pi pi-pencil" aria-hidden="true"></i></button>
                        <button class="s-x" type="button" [attr.aria-label]="'Remove ' + field.label" (click)="remove(field, true)"><i class="pi pi-trash" aria-hidden="true"></i></button>
                      } @else if (field.kind === 'Core') {
                        <span class="xs muted">locked</span>
                      }
                    </td>
                  </tr>
                } @empty {
                  <tr><td colspan="6" class="s-empty">No fields in this section yet.</td></tr>
                }
              }
            </tbody>
          </table>
          @if (removedInSection().length) {
            <div class="s-foot">
              <span>Removed:</span>
              @for (field of removedInSection(); track field.id) {
                <span class="s-chip">{{ field.label }}<button type="button" [attr.aria-label]="'Restore ' + field.label" title="Restore" (click)="remove(field, false)">↺</button></span>
              }
              <span>Their saved answers are kept.</span>
            </div>
          }
        </section>

        <section class="s-card s-card--pad">
          <h3>Preview of “{{ section() }}”</h3>
          <div class="ff-preview">
            <div class="s-grid">
              @for (field of previewFields(); track field.id) {
                <div class="s-f">
                  <span>{{ field.label }} @if (field.required) {<b class="s-req">*</b>}@if (field.kind === 'Custom') {<span class="s-custom">custom</span>}</span>
                  @switch (field.type) {
                    @case ('LongText') {
                      <textarea disabled></textarea>
                    }
                    @case ('Dropdown') {
                      <select disabled><option>{{ field.options.length ? field.options[0] : 'Select' }}</option></select>
                    }
                    @case ('Person') {
                      <select disabled><option>Search people</option></select>
                    }
                    @default {
                      <input type="text" disabled [placeholder]="typeLabel[field.type]" />
                    }
                  }
                </div>
              } @empty {
                <p class="s-hint">Nothing shown in this section.</p>
              }
            </div>
          </div>
        </section>
      </div>

      <aside class="s-card s-card--pad ff-help">
        <h3>How form fields work</h3>
        <ul>
          <li><b>Core fields</b> create the customer, project and milestones on approval, so they are always asked.</li>
          <li><b>Standard fields</b> exist in every organisation; switch them off or make them optional if you don't use them.</li>
          <li><b>Custom fields</b> are yours: text, number, money, date, dropdown (your options or a list from Lists), multi-select, yes/no or a person.</li>
          <li>Answers are saved with each booking. Removing a field hides it from the form but keeps old answers.</li>
          <li>Required fields must be filled in before a booking can be submitted.</li>
        </ul>
        <p class="s-note">The customer code is a standard field that starts hidden: the approver gives it when reviewing.</p>
      </aside>
    </div>

    <gggs-side-panel [(visible)]="panelOpen" [title]="editing() ? 'Edit field' : 'Add field'" subtitle="Booking form" [saveLabel]="editing() ? 'Save field' : 'Add field'" [busy]="busy()" [error]="panelError()" (save)="saveField()">
      <div [formGroup]="fieldForm" style="display: grid; gap: 0.75rem">
        <label class="s-f"><span>Label <b class="s-req">*</b></span><input type="text" formControlName="label" maxlength="100" placeholder="For example: Main competitor" /></label>
        <div class="s-grid">
          <label class="s-f">
            <span>Type</span>
            <select formControlName="type">
              @for (type of types; track type) {
                <option [value]="type">{{ typeLabel[type] }}</option>
              }
            </select>
          </label>
          <label class="s-f">
            <span>Section</span>
            <select formControlName="section">
              @for (name of sections; track name) {
                <option [value]="name">{{ name }}</option>
              }
            </select>
          </label>
        </div>
        @if (fieldForm.controls.type.value === 'Dropdown' || fieldForm.controls.type.value === 'MultiSelect') {
          <label class="s-f">
            <span>Choices from a list</span>
            <select formControlName="listCode">
              <option value="">My own options (below)</option>
              @for (list of lookupLists(); track list.code) {
                <option [value]="list.code">{{ list.name }}</option>
              }
            </select>
          </label>
          @if (!fieldForm.controls.listCode.value) {
            <label class="s-f"><span>Options (one per line) <b class="s-req">*</b></span><textarea formControlName="options" rows="5"></textarea></label>
          }
        }
        <label class="s-f"><span>Help text</span><input type="text" formControlName="help" maxlength="200" placeholder="Shown under the field" /></label>
        <label class="ff-check"><span class="s-sw"><input type="checkbox" formControlName="required" /><span></span></span> Required to submit</label>
      </div>
    </gggs-side-panel>
  `,
})
export class FormFieldsPage {
  private readonly api = inject(SalesApi);
  private readonly masterData = inject(MasterDataApi);

  protected readonly sections = SECTIONS;
  protected readonly typeLabel = TYPE_LABEL;
  protected readonly types = Object.keys(TYPE_LABEL) as FormFieldType[];

  protected readonly section = signal<string>('Additional details');
  protected readonly fields = signal<readonly FormFieldItem[]>([]);
  protected readonly lookupLists = signal<readonly LookupList[]>([]);
  protected readonly loading = signal(true);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly panelOpen = signal(false);
  protected readonly panelError = signal<string | null>(null);
  protected readonly editing = signal<FormFieldItem | null>(null);

  protected readonly fieldForm = new FormGroup({
    label: new FormControl('', { nonNullable: true }),
    type: new FormControl<FormFieldType>('Text', { nonNullable: true }),
    section: new FormControl('Additional details', { nonNullable: true }),
    listCode: new FormControl('', { nonNullable: true }),
    options: new FormControl('', { nonNullable: true }),
    help: new FormControl('', { nonNullable: true }),
    required: new FormControl(false, { nonNullable: true }),
  });

  protected readonly inSection = computed(() => this.fields().filter((field) => field.section === this.section() && !field.isRemoved));
  protected readonly removedInSection = computed(() => this.fields().filter((field) => field.section === this.section() && field.isRemoved));
  protected readonly previewFields = computed(() => this.inSection().filter((field) => field.visible));

  constructor() {
    void this.load();
    void this.masterData.lists().then((lists) => this.lookupLists.set(lists)).catch(() => undefined);
  }

  protected shownIn(section: string): number {
    return this.fields().filter((field) => field.section === section && field.visible && !field.isRemoved).length;
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    try {
      this.fields.set(await this.api.formFields(true));
    } catch (error) {
      this.error.set(message(error, 'The form fields could not be loaded.'));
    } finally {
      this.loading.set(false);
    }
  }

  protected async configure(field: FormFieldItem, visible: boolean, required: boolean): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await this.api.configureFormField(field.id, visible, required);
      this.fields.set(await this.api.formFields(true));
    } catch (error) {
      this.error.set(message(error, 'The field could not be changed.'));
      this.fields.set([...this.fields()]);
    } finally {
      this.busy.set(false);
    }
  }

  protected async remove(field: FormFieldItem, remove: boolean): Promise<void> {
    if (remove && !confirm(`Remove “${field.label}” from the booking form? Answers already given are kept.`)) {
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    try {
      await this.api.removeFormField(field.id, remove);
      this.fields.set(await this.api.formFields(true));
    } catch (error) {
      this.error.set(message(error, 'The field could not be changed.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected openPanel(field: FormFieldItem | null): void {
    this.editing.set(field);
    this.panelError.set(null);
    this.fieldForm.reset({
      label: field?.label ?? '',
      type: field?.type ?? 'Text',
      section: field?.section ?? (this.section() === 'Booking' ? 'Additional details' : this.section()),
      listCode: field?.listCode ?? '',
      options: field?.options.join('\n') ?? '',
      help: field?.help ?? '',
      required: field?.required ?? false,
    });
    this.panelOpen.set(true);
  }

  protected async saveField(): Promise<void> {
    const value = this.fieldForm.getRawValue();
    if (!value.label.trim()) {
      this.panelError.set('Give the field a label.');
      return;
    }

    const choices = value.type === 'Dropdown' || value.type === 'MultiSelect';
    const options = choices && !value.listCode ? value.options.split('\n').map((option) => option.trim()).filter(Boolean) : [];
    this.busy.set(true);
    this.panelError.set(null);
    try {
      await this.api.saveFormField(this.editing()?.id ?? null, {
        section: value.section,
        label: value.label.trim(),
        type: value.type,
        required: value.required,
        help: value.help.trim() || null,
        listCode: choices && value.listCode ? value.listCode : null,
        options,
      });
      this.fields.set(await this.api.formFields(true));
      this.section.set(value.section);
      this.panelOpen.set(false);
    } catch (error) {
      this.panelError.set(message(error, 'The field could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }
}
