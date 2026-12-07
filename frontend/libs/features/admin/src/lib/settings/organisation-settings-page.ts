import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { HasPermissionDirective } from '@gggs/core/permissions';
import { AdminApi } from '@gggs/shared/identity';
import { EmptyState, PageHeader } from '@gggs/shared/ui';
import type { SettingItem } from '@gggs/shared/models';

/**
 * Organisation settings: a flat module + key + JSON value store
 * (`Gggs.Modules.Platform.Endpoints.SettingEndpoints`).
 *
 * No module has a defined settings schema yet - every value here is opaque JSON the server only
 * checks parses, not what shape it takes - so this screen is deliberately a raw editor rather than
 * a form per module. The first module to actually need typed settings gets its own screen for
 * them; until then, this is what "administration" has to offer for the organisation's configuration.
 */
@Component({
  selector: 'gggs-organisation-settings-page',
  imports: [ReactiveFormsModule, HasPermissionDirective, PageHeader, EmptyState],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <gggs-page-header title="Settings" subtitle="The organisation's configuration, by module and key.">
      <button
        type="button"
        class="btn btn--primary"
        *gggsHasPermission="'admin.setting.manage'"
        (click)="isFormOpen.set(!isFormOpen())"
      >
        {{ isFormOpen() ? 'Cancel' : 'Add or update setting' }}
      </button>
    </gggs-page-header>

    @if (isFormOpen()) {
      <form class="panel" [formGroup]="form" (ngSubmit)="submit()" novalidate>
        <div class="panel__grid">
          <label class="field">
            <span class="field__label">Module</span>
            <input type="text" formControlName="module" maxlength="50" required />
          </label>

          <label class="field">
            <span class="field__label">Key</span>
            <input type="text" formControlName="key" maxlength="100" required />
          </label>
        </div>

        <label class="field">
          <span class="field__label">Value (JSON)</span>
          <textarea formControlName="valueJson" rows="4" required></textarea>
        </label>

        @if (errorMessage()) {
          <p class="alert alert--danger" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i><span>{{ errorMessage() }}</span></p>
        }

        <button type="submit" class="btn btn--primary" [disabled]="isSaving()">
          {{ isSaving() ? 'Saving…' : 'Save' }}
        </button>
      </form>
    }

    @if (isLoading()) {
      <p>Loading…</p>
    } @else if (settings().length === 0) {
      <gggs-empty-state
        title="No settings yet"
        description="Nothing has been configured yet."
      />
    } @else {
      <table class="table list-table">
        <thead>
          <tr>
            <th scope="col">Module</th>
            <th scope="col">Key</th>
            <th scope="col">Value</th>
          </tr>
        </thead>
        <tbody>
          @for (setting of settings(); track setting.module + '.' + setting.key) {
            <tr>
              <td>{{ setting.module }}</td>
              <td>{{ setting.key }}</td>
              <td><code>{{ setting.valueJson }}</code></td>
            </tr>
          }
        </tbody>
      </table>
    }
  `,
  styles: `
    .panel {
      display: flex;
      flex-direction: column;
      gap: var(--gggs-space-4);
      margin-block-end: var(--gggs-space-4);
      max-width: 32rem;
    }

    .panel__grid {
      display: grid;
      gap: var(--gggs-space-3);
      grid-template-columns: repeat(auto-fit, minmax(10rem, 1fr));
    }

    .field {
      display: flex;
      flex-direction: column;
      gap: var(--gggs-space-1);
      font-size: var(--gggs-font-size-base);
    }

    .field__label {
      font-weight: 600;
    }

    textarea {
      font-family: ui-monospace, monospace;
      font-size: var(--gggs-font-size-sm);
    }

    .field__error {
      margin: 0;
      color: var(--gggs-color-danger);
      font-size: var(--gggs-font-size-base);
    }



    .list-table code {
      font-size: var(--gggs-font-size-sm);
      word-break: break-all;
    }
  `,
})
export class OrganisationSettingsPage {
  private readonly api = inject(AdminApi);
  private readonly formBuilder = inject(FormBuilder);

  protected readonly isFormOpen = signal(false);
  protected readonly isSaving = signal(false);
  protected readonly isLoading = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly settings = signal<readonly SettingItem[]>([]);

  protected readonly form = this.formBuilder.nonNullable.group({
    module: ['', [Validators.required, Validators.maxLength(50)]],
    key: ['', [Validators.required, Validators.maxLength(100)]],
    valueJson: ['', Validators.required],
  });

  constructor() {
    void this.load();
  }

  private async load(): Promise<void> {
    this.isLoading.set(true);

    try {
      this.settings.set(await this.api.listSettings());
    } finally {
      this.isLoading.set(false);
    }
  }

  protected async submit(): Promise<void> {
    if (this.form.invalid || this.isSaving()) {
      this.form.markAllAsTouched();
      return;
    }

    this.isSaving.set(true);
    this.errorMessage.set(null);

    const { module, key, valueJson } = this.form.getRawValue();

    if (!isValidJson(valueJson)) {
      this.errorMessage.set('The value must be valid JSON, for example "hello" or {"days": 5}.');
      this.isSaving.set(false);
      return;
    }

    try {
      await this.api.upsertSetting(module, key, { valueJson });
      this.form.reset();
      this.isFormOpen.set(false);
      await this.load();
    } catch {
      this.errorMessage.set('The setting could not be saved. Please try again.');
    } finally {
      this.isSaving.set(false);
    }
  }
}

export function isValidJson(value: string): boolean {
  try {
    JSON.parse(value);
    return true;
  } catch {
    return false;
  }
}
