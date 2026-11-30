import { ChangeDetectionStrategy, Component, ViewEncapsulation, computed, inject, signal } from '@angular/core';
import { PermissionStore } from '@gggs/core/permissions';
import { RewardsApi } from '@gggs/shared/experience';
import type { CatalogItem, CatalogItemInput } from '@gggs/shared/models';
import { FormDialog, StatusBadge } from '@gggs/shared/ui';
import { RewardArt } from './art/reward-art';
import { errorText } from './rewards-shared';
import { itemArt } from './store-page';

const NEW_ITEM: CatalogItemInput = { name: '', description: null, category: 'Vouchers', pointsCost: 500, stock: null, isActive: true };
const CATEGORIES = ['Vouchers', 'Merchandise', 'Electronics', 'Experiences'];

/** What points can buy: the programme team adds items, prices them and keeps stock. */
@Component({
  selector: 'gggs-rewards-catalogue-page',
  imports: [FormDialog, StatusBadge, RewardArt],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/sr-base.css', './styles/sr-parts.css', './styles/sr-store.css'],
  template: `
    <div class="sr">
      <div class="sr-head">
        <div>
          <span class="sr-eyebrow"><i></i>Programme team</span>
          <h2>Catalogue</h2>
          <p>What points can buy. Leave stock empty for things issued on demand, like vouchers.</p>
        </div>
        @if (canManage) {
          <div class="sr-acts"><button type="button" class="sr-btn sr-btn--red" (click)="edit(null)">New item</button></div>
        }
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      <div class="sr-items">
        @for (card of cards(); track card.item.id) {
          <article class="sr-item" [class.sr-item--off]="!card.item.isActive">
            <div class="sr-item__art {{ card.art.css }}"><span [gggsRewardArt]="card.art.svg"></span></div>
            <div class="sr-item__body">
              <span style="display: flex; gap: 6px; align-items: center"><span class="sr-tag">{{ card.item.category }}</span><gggs-status-badge [status]="card.item.isActive ? 'Active' : 'Inactive'" /></span>
              <b>{{ card.item.name }}</b>
              <p>{{ card.item.description ?? '' }}</p>
              <div class="sr-item__foot">
                <span class="sr-cost"><i class="sr-coin-ico"></i>{{ card.item.pointsCost }}</span>
                <span class="sr-role">{{ card.item.stock === undefined || card.item.stock === null ? 'Unlimited' : card.item.stock + ' in stock' }}</span>
                @if (canManage) {
                  <button type="button" class="sr-btn sr-btn--ghost sr-btn--sm" (click)="edit(card.item)">Edit</button>
                }
              </div>
            </div>
          </article>
        } @empty {
          <div class="sr-empty">No items yet.</div>
        }
      </div>
    </div>

    <gggs-form-dialog [(visible)]="open" [title]="editing() ? 'Edit item' : 'New item'" [busy]="busy()" [error]="formError()" [saveDisabled]="!form().name.trim() || !form().category.trim() || form().pointsCost < 1" (save)="save()">
      <div class="form-grid">
        <label class="field" style="grid-column: 1 / -1"><span class="field__label">Name</span><input type="text" maxlength="150" [value]="form().name" (input)="patch({ name: $any($event.target).value })" /></label>
        <label class="field">
          <span class="field__label">Category</span>
          <input type="text" maxlength="60" list="sr-categories" [value]="form().category" (input)="patch({ category: $any($event.target).value })" />
          <datalist id="sr-categories">@for (category of categories; track category) {<option [value]="category"></option>}</datalist>
        </label>
        <label class="field"><span class="field__label">Points</span><input type="number" min="1" [value]="form().pointsCost" (input)="patch({ pointsCost: +$any($event.target).value })" /></label>
        <label class="field" style="grid-column: 1 / -1"><span class="field__label">Description</span><input type="text" maxlength="1000" [value]="form().description ?? ''" (input)="patch({ description: $any($event.target).value || null })" /></label>
        <label class="field"><span class="field__label">Stock</span><input type="number" min="0" placeholder="Unlimited" [value]="form().stock ?? ''" (input)="patch({ stock: $any($event.target).value === '' ? null : +$any($event.target).value })" /><span class="field__hint">Leave empty for unlimited</span></label>
        <label class="sr-check sr" style="align-self: center"><input type="checkbox" [checked]="form().isActive" (change)="patch({ isActive: $any($event.target).checked })" /> Show in the store</label>
      </div>
    </gggs-form-dialog>
  `,
})
export class RewardsCataloguePage {
  private readonly api = inject(RewardsApi);

  protected readonly canManage = inject(PermissionStore).has('reward.catalog.manage');
  protected readonly categories = CATEGORIES;
  private readonly items = signal<readonly CatalogItem[]>([]);
  protected readonly cards = computed(() => this.items().map((item) => ({ item, art: itemArt(item) })));
  protected readonly open = signal(false);
  protected readonly editing = signal<CatalogItem | null>(null);
  protected readonly form = signal<CatalogItemInput>(NEW_ITEM);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly formError = signal<string | null>(null);

  constructor() {
    this.api.catalog(true).then((items) => this.items.set(items), (error: unknown) => this.error.set(errorText(error, 'The catalogue could not be loaded.')));
  }

  protected patch(change: Partial<CatalogItemInput>): void {
    this.form.update((form) => ({ ...form, ...change }));
  }

  protected edit(item: CatalogItem | null): void {
    this.editing.set(item);
    this.form.set(item ? { name: item.name, description: item.description ?? null, category: item.category, pointsCost: item.pointsCost, stock: item.stock ?? null, isActive: item.isActive } : NEW_ITEM);
    this.formError.set(null);
    this.open.set(true);
  }

  protected async save(): Promise<void> {
    this.busy.set(true);
    this.formError.set(null);
    try {
      this.items.set(await this.api.saveItem(this.editing()?.id ?? null, this.form()));
      this.open.set(false);
    } catch (error) {
      this.formError.set(errorText(error, 'The item could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }
}
