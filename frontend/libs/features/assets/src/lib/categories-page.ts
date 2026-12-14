import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { AssetsApi } from '@gggs/shared/experience';
import type { AssetCategoryItem, AssignTarget, InventoryModule, InventoryTracking } from '@gggs/shared/models';
import { PageHeader, SidePanel, Skeleton } from '@gggs/shared/ui';
import { MODULE_SHORT, TARGETS, message } from './inv-shared';

interface CategoryForm {
  id: string | null;
  code: string;
  name: string;
  module: InventoryModule;
  tracking: InventoryTracking;
  tagPrefix: string;
  depreciationYears: number;
  requiresSerial: boolean;
  assignableTo: AssignTarget[];
  collectAtExit: boolean;
  isActive: boolean;
}

/** Inventory categories: which module each belongs to, how it is counted and where its items may go. */
@Component({
  selector: 'gggs-inventory-categories-page',
  imports: [PageHeader, SidePanel, Skeleton],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./inv-base.css'],
  styles: `
    :host { display: grid; gap: var(--gggs-space-4, 1.25rem); }
    gggs-page-header { position: absolute; }
    .ct-add { margin-inline-start: auto; }
    .ct-choice { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 9rem), 1fr)); gap: 0.5rem; }
    .ct-choice label { position: relative; display: grid; gap: 0.1rem; padding: 0.6rem 0.75rem; border: 1px solid var(--gggs-color-border-strong); border-radius: var(--gggs-radius-md, 0.5rem); cursor: pointer; font-size: 0.875rem; }
    .ct-choice small { color: var(--gggs-color-text-muted); font-size: 0.75rem; }
    .ct-choice input { position: absolute; opacity: 0; pointer-events: none; }
    .ct-choice label:has(input:checked) { border-color: var(--gggs-color-text); box-shadow: inset 0 0 0 1px var(--gggs-color-text); }
    .ct-fieldset { border: 1px solid var(--gggs-color-border); border-radius: var(--gggs-radius-md, 0.5rem); padding: 0.85rem; margin: 0; display: flex; flex-wrap: wrap; gap: 0.5rem 1rem; }
    .ct-fieldset legend { padding: 0 0.35rem; font-size: 0.75rem; font-weight: 500; color: var(--gggs-color-text-muted); }
  `,
  template: `
    <gggs-page-header title="Inventory categories" subtitle="Each category belongs to IT equipment or Admin, and is tracked one by one or counted by quantity." />

    <section class="iv-panel">
      <div class="iv-filters">
        <select aria-label="Module" [value]="moduleFilter()" (change)="moduleFilter.set($any($event.target).value)">
          <option value="">Both modules</option>
          <option value="It">IT equipment</option>
          <option value="Admin">Admin</option>
        </select>
        @if (canManage) {
          <button type="button" class="btn btn--primary ct-add" (click)="edit(null)"><i class="pi pi-plus" aria-hidden="true"></i> Add category</button>
        }
      </div>
      @if (loaded()) {
        <div class="iv-table-wrap">
          <table class="iv-table">
            <thead><tr><th>Category</th><th>Module</th><th>Tracking</th><th>Tag prefix</th><th>Depreciation</th><th>Can go to</th><th>Items</th><th></th></tr></thead>
            <tbody>
              @for (category of shown(); track category.id) {
                <tr>
                  <td><span class="iv-main">{{ category.name }}</span><span class="iv-sub">{{ category.code }}{{ category.isActive ? '' : ' · off' }}</span></td>
                  <td>{{ moduleLabel[category.module ?? 'It'] }}</td>
                  <td>{{ category.tracking === 'Quantity' ? 'By quantity' : category.requiresSerial ? 'One by one (serial)' : 'One by one' }}</td>
                  <td class="iv-num">{{ category.tagPrefix ?? '—' }}</td>
                  <td class="iv-num">{{ category.depreciationYears ? category.depreciationYears + ' years' : '—' }}</td>
                  <td class="iv-meta">{{ targetNames(category.assignableTo) }}</td>
                  <td class="iv-num">{{ category.tracking === 'Quantity' ? (category.stockItems ?? 0) + ' stock' : category.assets }}</td>
                  <td>@if (canManage) {<div class="iv-actions"><button type="button" class="btn btn--sm" (click)="edit(category)">Edit</button></div>}</td>
                </tr>
              } @empty {
                <tr><td colspan="8" class="iv-empty">No categories.</td></tr>
              }
            </tbody>
          </table>
        </div>
      } @else {
        <gggs-skeleton [lines]="6" />
      }
      @if (error()) {
        <p class="alert alert--danger" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i><span>{{ error() }}</span></p>
      }
    </section>

    <gggs-side-panel [visible]="!!form()" (visibleChange)="!$event && form.set(null)" [title]="form()?.id ? 'Edit category' : 'New category'" subtitle="Inventory categories" saveLabel="Save category" [busy]="busy()" [error]="formError()" (save)="save()">
      @if (form(); as f) {
        <div class="iv-grid2">
          <label class="field"><span class="field__label">Name <b class="iv-req">*</b></span><input type="text" maxlength="100" [value]="f.name" (input)="patch({ name: $any($event.target).value })" /></label>
          <label class="field"><span class="field__label">Code <b class="iv-req">*</b></span><input type="text" maxlength="30" [value]="f.code" (input)="patch({ code: $any($event.target).value.toUpperCase() })" /></label>
          <label class="field">
            <span class="field__label">Module <b class="iv-req">*</b></span>
            <select [value]="f.module" (change)="patch({ module: $any($event.target).value })">
              <option value="It">IT equipment</option>
              <option value="Admin">Admin</option>
            </select>
          </label>
          @if (f.tracking === 'Tracked') {
            <label class="field"><span class="field__label">Tag prefix</span><input type="text" maxlength="12" placeholder="For example: IT-LAP" [value]="f.tagPrefix" (input)="patch({ tagPrefix: $any($event.target).value.toUpperCase() })" /><span class="field__hint">Tags are numbered after it: {{ (f.tagPrefix || 'AST-' + f.code.slice(0, 4)) }}-0001</span></label>
          }
        </div>
        <div class="field">
          <span class="field__label">Tracking <b class="iv-req">*</b></span>
          <div class="ct-choice" role="radiogroup" aria-label="Tracking">
            <label><input type="radio" name="ct-track" [checked]="f.tracking === 'Tracked'" (change)="setTracking('Tracked')" />One by one<small>Each item has a tag; assigned and returned</small></label>
            <label><input type="radio" name="ct-track" [checked]="f.tracking === 'Quantity'" (change)="setTracking('Quantity')" />By quantity<small>Counted per store; issued, not returned</small></label>
          </div>
          @if (f.id && hasItems()) { <span class="field__hint">Items are recorded under this category, so tracking cannot change.</span> }
        </div>
        @if (f.tracking === 'Tracked') {
          <div class="iv-grid2">
            <label class="field"><span class="field__label">Depreciation (years)</span><input type="number" min="0" max="20" [value]="f.depreciationYears" (input)="patch({ depreciationYears: +$any($event.target).value })" /></label>
            <label class="iv-flag" style="align-self: end"><input type="checkbox" [checked]="f.requiresSerial" (change)="patch({ requiresSerial: $any($event.target).checked })" /> Needs a serial number</label>
          </div>
        }
        <fieldset class="ct-fieldset">
          <legend>{{ f.tracking === 'Quantity' ? 'Can be issued to' : 'Can be assigned to' }}</legend>
          @for (target of targetsFor(f.tracking); track target.value) {
            <label class="iv-flag"><input type="checkbox" [checked]="f.assignableTo.includes(target.value)" (change)="toggleTarget(target.value)" /> {{ target.label }}</label>
          }
        </fieldset>
        @if (f.tracking === 'Tracked') {
          <label class="iv-flag"><input type="checkbox" [checked]="f.collectAtExit" (change)="patch({ collectAtExit: $any($event.target).checked })" /> Collect at exit clearance</label>
        }
        <label class="iv-flag"><input type="checkbox" [checked]="f.isActive" (change)="patch({ isActive: $any($event.target).checked })" /> Active</label>
      }
    </gggs-side-panel>
  `,
})
export class CategoriesPage {
  private readonly api = inject(AssetsApi);

  protected readonly canManage = inject(PermissionStore).has('asset.category.manage');
  protected readonly moduleLabel = MODULE_SHORT;
  /** Who a category can go to, by the names the screens use (a customer is stored as "Client"). */
  protected readonly targetNames = (targets: readonly string[] | null | undefined) =>
    (targets ?? []).map((target) => TARGETS.find((option) => option.value === target)?.label ?? target).join(', ');
  protected readonly categories = signal<readonly AssetCategoryItem[]>([]);
  protected readonly moduleFilter = signal('');
  protected readonly loaded = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly formError = signal<string | null>(null);
  protected readonly form = signal<CategoryForm | null>(null);

  protected readonly shown = computed(() => this.categories().filter((category) => !this.moduleFilter() || (category.module ?? 'It') === this.moduleFilter()));
  protected readonly hasItems = computed(() => {
    const current = this.categories().find((category) => category.id === this.form()?.id);
    return !!current && (current.assets > 0 || (current.stockItems ?? 0) > 0);
  });

  constructor() {
    this.api.categories().then(
      (categories) => {
        this.categories.set(categories);
        this.loaded.set(true);
      },
      (error: unknown) => {
        this.error.set(message(error, 'The categories could not be loaded.'));
        this.loaded.set(true);
      },
    );
  }

  protected targetsFor(tracking: InventoryTracking) {
    return TARGETS.filter((target) => (tracking === 'Quantity' ? ['Employee', 'Room', 'Department'].includes(target.value) : target.value !== 'Department'));
  }

  protected edit(category: AssetCategoryItem | null): void {
    this.formError.set(null);
    this.form.set(
      category
        ? {
            id: category.id,
            code: category.code,
            name: category.name,
            module: category.module ?? 'It',
            tracking: category.tracking ?? 'Tracked',
            tagPrefix: category.tagPrefix ?? '',
            depreciationYears: category.depreciationYears,
            requiresSerial: category.requiresSerial,
            assignableTo: [...(category.assignableTo ?? ['Employee'])],
            collectAtExit: category.collectAtExit ?? true,
            isActive: category.isActive,
          }
        : { id: null, code: '', name: '', module: 'It', tracking: 'Tracked', tagPrefix: '', depreciationYears: 3, requiresSerial: true, assignableTo: ['Employee', 'Desk', 'Room', 'Client'], collectAtExit: true, isActive: true },
    );
  }

  protected patch(change: Partial<CategoryForm>): void {
    this.form.update((form) => (form ? { ...form, ...change } : form));
  }

  protected setTracking(tracking: InventoryTracking): void {
    const allowed = this.targetsFor(tracking).map((target) => target.value);
    const kept = (this.form()?.assignableTo ?? []).filter((target) => allowed.includes(target));
    this.patch({ tracking, assignableTo: kept.length ? kept : [allowed[0]!], requiresSerial: tracking === 'Quantity' ? false : (this.form()?.requiresSerial ?? false) });
  }

  protected toggleTarget(target: AssignTarget): void {
    const list = this.form()?.assignableTo ?? [];
    this.patch({ assignableTo: list.includes(target) ? list.filter((one) => one !== target) : [...list, target] });
  }

  protected async save(): Promise<void> {
    const form = this.form();
    if (!form) {
      return;
    }

    if (!form.code.trim() || !form.name.trim()) {
      this.formError.set('Give the category a code and a name.');
      return;
    }

    this.busy.set(true);
    this.formError.set(null);
    try {
      this.categories.set(
        await this.api.saveCategory(form.id, {
          code: form.code,
          name: form.name,
          depreciationYears: form.tracking === 'Quantity' ? 0 : form.depreciationYears,
          requiresSerial: form.requiresSerial,
          isActive: form.isActive,
          module: form.module,
          tracking: form.tracking,
          tagPrefix: form.tagPrefix || null,
          assignableTo: form.assignableTo,
          collectAtExit: form.collectAtExit,
        }),
      );
      this.form.set(null);
    } catch (error) {
      this.formError.set(message(error, 'The category could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }
}

/** Old links (`/assets/{id}`, global search) open the item in its module. */
@Component({
  selector: 'gggs-inventory-item-redirect',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<p class="iv-meta">Opening…</p>`,
})
export class ItemRedirect {
  constructor() {
    const id = inject(ActivatedRoute).snapshot.paramMap.get('id') ?? '';
    const router = inject(Router);
    inject(AssetsApi)
      .asset(id)
      .then(
        (view) => router.navigate(['/assets', view.asset.module === 'Admin' ? 'admin' : 'it'], { queryParams: { item: id }, replaceUrl: true }),
        () => router.navigate(['/assets/it'], { replaceUrl: true }),
      );
  }
}
