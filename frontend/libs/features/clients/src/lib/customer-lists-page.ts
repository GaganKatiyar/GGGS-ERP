import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { PermissionStore } from '@gggs/core/permissions';
import { MasterDataApi } from '@gggs/shared/master-data';
import type { LookupValue } from '@gggs/shared/models';
import { PageHeader, Skeleton } from '@gggs/shared/ui';
import { CUSTOMER_LISTS, message } from './customer-shared';

/** A code from a label: capitals, words joined by underscores (as the seeded values are). */
function codeFor(label: string): string {
  return label
    .toUpperCase()
    .replace(/[^A-Z0-9]+/g, '_')
    .replace(/^_+|_+$/g, '')
    .slice(0, 64);
}

/** The values behind the customer, project and partner dropdowns, kept in master data. */
@Component({
  selector: 'gggs-customer-lists-page',
  imports: [PageHeader, Skeleton],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./customers.css'],
  styles: `
    .ls { display: grid; grid-template-columns: 16rem minmax(0, 1fr); gap: var(--gggs-space-4, 1.25rem); align-items: start; }
    @media (max-width: 52rem) { .ls { grid-template-columns: 1fr; } }
    .ls-nav { padding: 0.5rem; }
    .ls-nav h3 { margin: 0; padding: 0.6rem 0.6rem 0.25rem; font-size: 0.72rem; letter-spacing: 0.05em; text-transform: uppercase; color: var(--gggs-color-text-muted); }
    .ls-nav button { display: block; width: 100%; text-align: start; border: 0; background: none; padding: 0.45rem 0.6rem; border-radius: 0.45rem; cursor: pointer; color: var(--gggs-color-text); }
    .ls-nav button:hover { background: var(--gggs-color-surface-hover); }
    .ls-nav button[aria-current='true'] { color: var(--gggs-color-primary); font-weight: 600; background: var(--gggs-color-surface-hover); box-shadow: inset 0 1px 3px rgb(16 24 40 / 12%); }
    .ls-add { display: flex; flex-wrap: wrap; gap: 0.5rem; margin-block: 0.75rem; }
    .ls-add input, .ls-add select { flex: 1 1 12rem; }
    .ls-off { color: var(--gggs-color-text-muted); }
  `,
  template: `
    <gggs-page-header title="Customer lists" subtitle="The values behind every dropdown on the customer, project and partner forms. Switch a value off to hide it from new entries; records that use it keep it." />

    <div class="ls">
      <nav class="panel ls-nav" aria-label="Lists">
        @for (group of groups; track group) {
          <h3>{{ group }}</h3>
          @for (list of listsIn(group); track list.code) {
            <button type="button" [attr.aria-current]="list.code === selected().code" (click)="choose(list.code)">{{ list.label }}</button>
          }
        }
      </nav>

      <section class="panel">
        <h2 style="margin: 0; font-size: 1rem">{{ selected().label }}</h2>
        <span class="cu-sub">Used on: {{ selected().usedOn }}</span>

        @if (canManage) {
          <form class="ls-add" (submit)="$event.preventDefault(); add()">
            <input type="text" maxlength="200" [placeholder]="'New ' + selected().label.toLowerCase() + ' value'" aria-label="New value" [value]="newLabel()" (input)="newLabel.set($any($event.target).value)" />
            @if (selected().parent) {
              <select [attr.aria-label]="parentLabel()" [value]="newParent()" (change)="newParent.set($any($event.target).value)">
                <option value="">Under which {{ parentLabel().toLowerCase() }}?</option>
                @for (option of parents(); track option.code) {
                  <option [value]="option.code" [selected]="option.code === newParent()">{{ option.label }}</option>
                }
              </select>
            }
            <button type="submit" class="btn btn--primary" [disabled]="busy() || !newLabel().trim() || (!!selected().parent && !newParent())"><i class="pi pi-plus" aria-hidden="true"></i> Add</button>
          </form>
        }

        @if (loaded()) {
          <div class="cu-table-wrap">
            <table class="cu-table" style="min-width: 32rem">
              <thead><tr><th>Value</th>@if (selected().parent) {<th>{{ parentLabel() }}</th>}<th>Code</th><th>Active</th><th></th></tr></thead>
              <tbody>
                @for (value of values(); track value.id) {
                  <tr style="cursor: default">
                    <td>
                      @if (renaming() === value.id) {
                        <input type="text" maxlength="200" aria-label="Value" [value]="renameTo()" (input)="renameTo.set($any($event.target).value)" (keydown.enter)="$event.preventDefault(); rename(value)" />
                      } @else {
                        <span [class.ls-off]="!value.isActive">{{ value.label }}</span>
                      }
                    </td>
                    @if (selected().parent) {
                      <td>{{ parentName(value.parentCode) }}</td>
                    }
                    <td class="cu-sub" style="display: table-cell">{{ value.code }}</td>
                    <td>
                      <label class="cu-sub" style="display: inline-flex; gap: 0.35rem; align-items: center">
                        <input type="checkbox" [checked]="value.isActive" [disabled]="!canManage || busy()" (change)="toggle(value, $any($event.target).checked)" [attr.aria-label]="value.label + ' active'" />
                        {{ value.isActive ? 'On' : 'Off' }}
                      </label>
                    </td>
                    <td style="text-align: end; white-space: nowrap">
                      @if (canManage) {
                        @if (renaming() === value.id) {
                          <button type="button" class="btn btn--sm btn--primary" [disabled]="busy() || !renameTo().trim()" (click)="rename(value)">Save</button>
                          <button type="button" class="btn btn--sm" (click)="renaming.set(null)">Cancel</button>
                        } @else {
                          <button type="button" class="btn btn--sm" (click)="startRename(value)">Rename</button>
                        }
                      }
                    </td>
                  </tr>
                } @empty {
                  <tr><td colspan="5" class="cu-empty">No values yet.{{ canManage ? ' Add the first one above.' : '' }}</td></tr>
                }
              </tbody>
            </table>
          </div>
          <p class="cu-sub" style="margin-block-start: 0.6rem">{{ values().length }} values · {{ offCount() }} switched off. Codes are fixed once created, so renaming is safe.</p>
        } @else {
          <gggs-skeleton [lines]="6" />
        }
        @if (error()) {
          <p class="alert alert--danger" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i><span>{{ error() }}</span></p>
        }
      </section>
    </div>
  `,
})
export class CustomerListsPage {
  private readonly api = inject(MasterDataApi);

  protected readonly canManage = inject(PermissionStore).has('master-data.lookup.manage');
  protected readonly groups = [...new Set(CUSTOMER_LISTS.map((list) => list.group))];
  protected readonly selectedCode = signal(CUSTOMER_LISTS[0]!.code);
  protected readonly values = signal<readonly LookupValue[]>([]);
  protected readonly parents = signal<readonly LookupValue[]>([]);
  protected readonly loaded = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly newLabel = signal('');
  protected readonly newParent = signal('');
  protected readonly renaming = signal<string | null>(null);
  protected readonly renameTo = signal('');

  protected readonly selected = computed(() => CUSTOMER_LISTS.find((list) => list.code === this.selectedCode()) ?? CUSTOMER_LISTS[0]!);
  protected readonly parentLabel = computed(() => CUSTOMER_LISTS.find((list) => list.code === this.selected().parent)?.label ?? 'Parent');
  protected readonly offCount = computed(() => this.values().filter((value) => !value.isActive).length);

  constructor() {
    void this.load();
  }

  protected listsIn(group: string) {
    return CUSTOMER_LISTS.filter((list) => list.group === group);
  }

  protected parentName(code: string | undefined): string {
    return code ? (this.parents().find((value) => value.code === code)?.label ?? code) : '—';
  }

  protected choose(code: string): void {
    this.selectedCode.set(code);
    this.newLabel.set('');
    this.newParent.set('');
    this.renaming.set(null);
    void this.load();
  }

  protected startRename(value: LookupValue): void {
    this.renaming.set(value.id);
    this.renameTo.set(value.label);
  }

  protected async add(): Promise<void> {
    const label = this.newLabel().trim();
    const code = codeFor(label);
    if (!code) {
      this.error.set('Use letters or digits in the value.');
      return;
    }

    if (this.values().some((value) => value.code === code || value.label.toLowerCase() === label.toLowerCase())) {
      this.error.set(`${label} is already in ${this.selected().label}.`);
      return;
    }

    await this.run(() => this.api.create(this.selected().code, { code, label, parentCode: this.selected().parent ? this.newParent() : null }), 'The value could not be added.');
    this.newLabel.set('');
  }

  protected async rename(value: LookupValue): Promise<void> {
    await this.run(() => this.api.update(this.selected().code, value.id, { label: this.renameTo().trim(), sortOrder: value.sortOrder }), 'The value could not be renamed.');
    this.renaming.set(null);
  }

  protected async toggle(value: LookupValue, active: boolean): Promise<void> {
    await this.run(() => this.api.setActive(this.selected().code, value.id, active), 'The value could not be changed.');
  }

  private async run(action: () => Promise<void>, fallback: string): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await action();
      await this.load();
    } catch (error) {
      this.error.set(message(error, fallback));
    } finally {
      this.busy.set(false);
    }
  }

  private async load(): Promise<void> {
    const list = this.selected();
    try {
      const [values, parents] = await Promise.all([this.api.allValues(list.code), list.parent ? this.api.allValues(list.parent) : Promise.resolve([])]);
      if (this.selected().code === list.code) {
        this.values.set([...values].sort((a, b) => a.sortOrder - b.sortOrder || a.label.localeCompare(b.label)));
        this.parents.set(parents.filter((value) => value.isActive));
      }
    } catch (error) {
      this.error.set(message(error, 'The list could not be loaded.'));
    } finally {
      this.loaded.set(true);
    }
  }
}
