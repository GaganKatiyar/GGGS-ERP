import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { AssetsApi } from '@gggs/shared/experience';
import type { AssetCategoryItem, AssetItem, InventoryPlaceItem, PlaceKind, StockItemView } from '@gggs/shared/models';
import { PageHeader, PersonPicker, SidePanel, Skeleton } from '@gggs/shared/ui';
import type { PickedPerson } from '@gggs/shared/ui';
import { AssetPanel } from './asset-panel';
import type { PanelRequest } from './asset-panel';
import { MODULE_SHORT, PLACE_LABEL, STATUS_LABEL, STATUS_TONE, childKinds, message, shortDate } from './inv-shared';

interface PlaceForm {
  id: string | null;
  parentId: string | null;
  kind: PlaceKind;
  name: string;
  notes: string;
  capacity: string;
  occupant: PickedPerson | null;
  isActive: boolean;
}

/** Offices, floors, rooms, desks and stores, and everything placed in each. */
@Component({
  selector: 'gggs-inventory-locations-page',
  imports: [RouterLink, PageHeader, Skeleton, SidePanel, PersonPicker, AssetPanel],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./inv-base.css'],
  styles: `
    :host { display: grid; gap: var(--gggs-space-4, 1.25rem); }
    .lc { display: grid; grid-template-columns: 19rem minmax(0, 1fr); gap: var(--gggs-space-4, 1.25rem); align-items: start; }
    .lc-main { display: grid; gap: var(--gggs-space-4, 1.25rem); min-width: 0; }
    .lc-tree { padding: 0.4rem; display: grid; gap: 1px; max-height: 70vh; overflow-y: auto; }
    .lc-tree button { display: flex; justify-content: space-between; gap: 0.5rem; align-items: center; width: 100%; padding: 0.45rem 0.55rem; border: 0; border-radius: 0.4rem; background: none; text-align: start; color: var(--gggs-color-text-muted); cursor: pointer; }
    .lc-tree button:hover { background: var(--gggs-color-surface-hover); }
    .lc-tree button[aria-pressed='true'] { background: var(--gggs-color-surface-sunken); color: var(--gggs-color-text); font-weight: 500; }
    .lc-tree small { font-variant-numeric: tabular-nums; }
    .lc-tree .lc-off { text-decoration: line-through; }
    .lc-tree i { font-size: 0.75rem; margin-inline-end: 0.35rem; opacity: 0.7; }
    .lc-head { padding: 1rem 1.25rem; display: grid; gap: 0.75rem; }
    .lc-head__top { display: flex; justify-content: space-between; gap: 0.75rem; flex-wrap: wrap; align-items: flex-start; }
    .lc-head h2 { margin: 0; font-size: var(--gggs-font-size-lg, 1.15rem); font-weight: 600; }
    .lc-kv { display: grid; grid-template-columns: 9rem minmax(0, 1fr); gap: 0.4rem 0.75rem; margin: 0; font-size: 0.875rem; }
    .lc-kv dt { color: var(--gggs-color-text-muted); }
    .lc-kv dd { margin: 0; }
    .lc-acts { display: flex; gap: 0.5rem; flex-wrap: wrap; }
    @media (max-width: 60rem) { .lc { grid-template-columns: minmax(0, 1fr); } }
  `,
  template: `
    <gggs-page-header title="Locations" subtitle="Offices, floors, rooms, desks and stores. Pick a place to see everything there.">
      <a class="btn" routerLink="/assets/it">IT equipment</a>
      <a class="btn" routerLink="/assets/admin">Admin inventory</a>
      @if (canManage) {
        <button type="button" class="btn btn--primary" (click)="addPlace(null)"><i class="pi pi-plus" aria-hidden="true"></i> Add office</button>
      }
    </gggs-page-header>

    @if (!loaded()) {
      <gggs-skeleton [lines]="8" />
    } @else {
      <div class="lc">
        <section class="iv-panel">
          <div class="iv-panel__head"><h2>Places</h2><span class="iv-meta">Items</span></div>
          <div class="lc-tree">
            @for (place of places(); track place.id) {
              <button type="button" [attr.aria-pressed]="place.id === selectedId()" [style.padding-inline-start.rem]="0.55 + place.depth * 1" (click)="select(place.id)">
                <span [class.lc-off]="!place.isActive"><i [class]="'pi ' + icon(place.kind)" aria-hidden="true"></i>{{ place.name }}</span>
                <small>{{ place.assets + place.stockItems || '' }}</small>
              </button>
            } @empty {
              <p class="iv-meta" style="padding: 0.75rem">No places yet. Add your first office, then its floors, rooms, desks and stores.</p>
            }
          </div>
        </section>

        <div class="lc-main">
          @if (selected(); as p) {
            <section class="iv-panel lc-head">
              <div class="lc-head__top">
                <div><h2>{{ p.name }}</h2><p class="iv-meta">{{ kindLabel[p.kind] }}{{ p.path ? ' · ' + p.path : '' }}{{ p.isActive ? '' : ' · not in use' }}</p></div>
                @if (canManage) {
                  <div class="lc-acts">
                    <button type="button" class="btn btn--sm" (click)="editPlace(p)">Edit</button>
                    @if (childKindsOf(p.kind).length) {
                      <button type="button" class="btn btn--sm" (click)="addPlace(p)">Add inside</button>
                    }
                    @if (p.kind === 'Desk' || p.kind === 'Room') {
                      <button type="button" class="btn btn--sm btn--primary" (click)="panel.set({ mode: 'assign', assetId: null, placeId: p.id })">Assign item here</button>
                    }
                  </div>
                }
              </div>
              <dl class="lc-kv">
                @if (p.occupantName) { <dt>Sits here</dt><dd>{{ p.occupantName }}</dd> }
                @if (p.capacity) { <dt>Seats</dt><dd>{{ p.capacity }}</dd> }
                @if (p.notes) { <dt>Notes</dt><dd>{{ p.notes }}</dd> }
                <dt>Inside</dt><dd>{{ insideText(p) }}</dd>
              </dl>
            </section>

            <section class="iv-panel">
              <div class="iv-panel__head"><h2>{{ p.kind === 'Store' ? 'Items in this store' : 'Items here' }}</h2><span class="iv-meta">{{ items().length }} item{{ items().length === 1 ? '' : 's' }}</span></div>
              <div class="iv-table-wrap">
                <table class="iv-table" style="min-width: 44rem">
                  <thead><tr><th>Item</th><th>Module</th><th>Category</th><th>Status</th><th>Since</th><th></th></tr></thead>
                  <tbody>
                    @for (item of items(); track item.id) {
                      <tr class="iv-row" tabindex="0" (click)="panel.set({ mode: 'detail', assetId: item.id })" (keydown.enter)="panel.set({ mode: 'detail', assetId: item.id })">
                        <td><span class="iv-main">{{ item.name }}</span><span class="iv-sub iv-num">{{ item.tag }}</span></td>
                        <td>{{ moduleLabel[item.module ?? 'It'] }}</td>
                        <td>{{ item.categoryName }}</td>
                        <td><span [class]="'iv-status iv-status--' + tone[item.status]">{{ statusLabel[item.status] }}</span></td>
                        <td class="iv-num iv-meta">{{ item.assignedOn ? date(item.assignedOn) : '' }}</td>
                        <td>
                          @if (canManage) {
                            <div class="iv-actions">
                              @if (item.status === 'Assigned') {
                                <button type="button" class="btn btn--sm" (click)="$event.stopPropagation(); panel.set({ mode: 'return', assetId: item.id })">Move or return</button>
                              } @else if (item.status === 'InStock') {
                                <button type="button" class="btn btn--sm btn--primary" (click)="$event.stopPropagation(); panel.set({ mode: 'assign', assetId: item.id })">Assign</button>
                              }
                            </div>
                          }
                        </td>
                      </tr>
                    } @empty {
                      <tr><td colspan="6" class="iv-empty">{{ p.kind === 'Desk' || p.kind === 'Room' || p.kind === 'Store' ? 'Nothing is placed here yet.' : 'Pick a room, desk or store to see its items.' }}</td></tr>
                    }
                  </tbody>
                </table>
              </div>
            </section>

            @if (p.kind === 'Store' && stock().length) {
              <section class="iv-panel">
                <div class="iv-panel__head"><h2>Stock kept here</h2><a class="btn btn--sm" routerLink="/assets/admin">Open stock</a></div>
                <div class="iv-table-wrap">
                  <table class="iv-table" style="min-width: 36rem">
                    <thead><tr><th>Stock item</th><th>Category</th><th>In stock</th><th>Reorder at</th></tr></thead>
                    <tbody>
                      @for (row of stock(); track row.id) {
                        <tr><td>{{ row.name }}</td><td>{{ row.categoryName }}</td><td class="iv-num" [class.iv-crit]="row.isLow">{{ row.quantity }} {{ row.unit }}</td><td class="iv-num iv-meta">{{ row.reorderLevel }} {{ row.unit }}</td></tr>
                      }
                    </tbody>
                  </table>
                </div>
              </section>
            }
          } @else {
            <section class="iv-panel lc-head"><p class="iv-meta">Pick a place on the left{{ canManage ? ', or add an office to start' : '' }}.</p></section>
          }
          @if (error()) {
            <p class="alert alert--danger" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i><span>{{ error() }}</span></p>
          }
        </div>
      </div>
    }

    <gggs-inv-asset-panel [(request)]="panel" [places]="places()" [categories]="categories()" (changed)="refresh()" />

    <gggs-side-panel [visible]="!!form()" (visibleChange)="!$event && form.set(null)" [title]="form()?.id ? 'Edit place' : 'Add place'" [subtitle]="parentText()" saveLabel="Save place" [busy]="busy()" [error]="formError()" (save)="savePlace()">
      @if (form(); as f) {
        <div class="iv-grid2">
          <label class="field">
            <span class="field__label">Kind <b class="iv-req">*</b></span>
            <select [value]="f.kind" [disabled]="!!f.id" (change)="patch({ kind: $any($event.target).value })">
              @for (kind of kindsForForm(); track kind) { <option [value]="kind" [selected]="kind === f.kind">{{ kindLabel[kind] }}</option> }
            </select>
          </label>
          <label class="field"><span class="field__label">Name <b class="iv-req">*</b></span><input type="text" maxlength="100" [placeholder]="namePlaceholder(f.kind)" [value]="f.name" (input)="patch({ name: $any($event.target).value })" /></label>
        </div>
        @if (f.kind === 'Room') {
          <label class="field"><span class="field__label">Seats</span><input type="number" min="0" [value]="f.capacity" (input)="patch({ capacity: $any($event.target).value })" /></label>
        }
        @if (f.kind === 'Desk') {
          <div class="field">
            <span class="field__label">Who sits here</span>
            @if (f.occupant; as person) {
              <span class="iv-chips"><span class="iv-chip">{{ person.name }}<button type="button" aria-label="Clear" (click)="patch({ occupant: null })">×</button></span></span>
            } @else {
              <gggs-person-picker [search]="people" label="Who sits here" placeholder="Leave empty for a hot desk" (picked)="patch({ occupant: $event })" />
            }
          </div>
        }
        <label class="field"><span class="field__label">Notes</span><input type="text" maxlength="500" [placeholder]="f.kind === 'Office' ? 'Address' : 'Anything worth knowing'" [value]="f.notes" (input)="patch({ notes: $any($event.target).value })" /></label>
        @if (f.id) {
          <label class="iv-flag"><input type="checkbox" [checked]="f.isActive" (change)="patch({ isActive: $any($event.target).checked })" /> In use</label>
        }
      }
    </gggs-side-panel>
  `,
})
export class LocationsPage {
  private readonly api = inject(AssetsApi);

  protected readonly canManage = inject(PermissionStore).has('asset.asset.manage');
  protected readonly people = (term: string) => this.api.people(term);
  protected readonly kindLabel = PLACE_LABEL;
  protected readonly moduleLabel = MODULE_SHORT;
  protected readonly statusLabel = STATUS_LABEL;
  protected readonly tone = STATUS_TONE;
  protected readonly date = shortDate;
  protected readonly childKindsOf = childKinds;

  protected readonly places = signal<readonly InventoryPlaceItem[]>([]);
  protected readonly categories = signal<readonly AssetCategoryItem[]>([]);
  protected readonly items = signal<readonly AssetItem[]>([]);
  protected readonly stock = signal<readonly StockItemView[]>([]);
  protected readonly selectedId = signal<string | null>(null);
  protected readonly loaded = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly formError = signal<string | null>(null);
  protected readonly panel = signal<PanelRequest | null>(null);
  protected readonly form = signal<PlaceForm | null>(null);

  protected readonly selected = computed(() => this.places().find((place) => place.id === this.selectedId()) ?? null);
  private readonly formParent = computed(() => this.places().find((place) => place.id === this.form()?.parentId) ?? null);
  protected readonly kindsForForm = computed<readonly PlaceKind[]>(() => (this.form()?.id ? [this.form()!.kind] : childKinds(this.formParent()?.kind ?? null)));
  protected readonly parentText = computed(() => (this.formParent() ? `Inside ${this.formParent()!.path ? this.formParent()!.path + ' › ' : ''}${this.formParent()!.name}` : 'A top-level office'));

  constructor() {
    this.api.categories().then((categories) => this.categories.set(categories), () => undefined);
    this.api.places().then(
      (places) => {
        this.places.set(places);
        this.loaded.set(true);
        const first = places.find((place) => place.kind === 'Desk' || place.kind === 'Room') ?? places[0];
        if (first) {
          this.select(first.id);
        }
      },
      (error: unknown) => {
        this.error.set(message(error, 'The places could not be loaded.'));
        this.loaded.set(true);
      },
    );
  }

  protected icon(kind: PlaceKind): string {
    return { Office: 'pi-building', Floor: 'pi-clone', Room: 'pi-users', Desk: 'pi-desktop', Store: 'pi-box' }[kind];
  }

  protected insideText(place: InventoryPlaceItem): string {
    const children = this.places().filter((row) => row.parentId === place.id);
    if (!children.length) {
      return place.kind === 'Desk' || place.kind === 'Room' || place.kind === 'Store' ? `${place.assets} item${place.assets === 1 ? '' : 's'}` : 'Nothing added yet';
    }

    const counts = (['Floor', 'Room', 'Desk', 'Store'] as const).map((kind) => [kind, children.filter((row) => row.kind === kind).length] as const).filter(([, count]) => count);
    return counts.map(([kind, count]) => `${count} ${kind.toLowerCase()}${count === 1 ? '' : 's'}`).join(', ');
  }

  protected select(id: string): void {
    this.selectedId.set(id);
    this.loadContents();
  }

  protected refresh(): void {
    this.api.places().then((places) => this.places.set(places), () => undefined);
    this.loadContents();
  }

  protected namePlaceholder(kind: PlaceKind): string {
    return { Office: 'For example: Noida office', Floor: 'For example: Floor 3', Room: 'For example: Boardroom', Desk: 'For example: 3F-D12', Store: 'For example: IT store' }[kind];
  }

  protected addPlace(parent: InventoryPlaceItem | null): void {
    const kinds = childKinds(parent?.kind ?? null);
    this.formError.set(null);
    this.form.set({ id: null, parentId: parent?.id ?? null, kind: kinds[0] ?? 'Office', name: '', notes: '', capacity: '', occupant: null, isActive: true });
  }

  protected editPlace(place: InventoryPlaceItem): void {
    this.formError.set(null);
    this.form.set({
      id: place.id,
      parentId: place.parentId ?? null,
      kind: place.kind,
      name: place.name,
      notes: place.notes ?? '',
      capacity: place.capacity?.toString() ?? '',
      occupant: place.occupantEmployeeId ? { id: place.occupantEmployeeId, name: place.occupantName ?? 'Employee' } : null,
      isActive: place.isActive,
    });
  }

  protected patch(change: Partial<PlaceForm>): void {
    this.form.update((form) => (form ? { ...form, ...change } : form));
  }

  protected async savePlace(): Promise<void> {
    const form = this.form();
    if (!form) {
      return;
    }

    if (!form.name.trim()) {
      this.formError.set('Give the place a name.');
      return;
    }

    this.busy.set(true);
    this.formError.set(null);
    try {
      const places = await this.api.savePlace(form.id, {
        parentId: form.parentId,
        kind: form.kind,
        name: form.name,
        notes: form.notes || null,
        capacity: form.capacity === '' ? null : +form.capacity,
        occupantEmployeeId: form.occupant?.id ?? null,
        locationId: null,
        isActive: form.isActive,
      });
      this.places.set(places);
      const saved = places.find((place) => place.id === form.id) ?? places.find((place) => (place.parentId ?? null) === form.parentId && place.name === form.name.trim());
      if (saved) {
        this.select(saved.id);
      }

      this.form.set(null);
    } catch (error) {
      this.formError.set(message(error, 'The place could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }

  private loadContents(): void {
    const place = this.selected();
    if (!place) {
      return;
    }

    this.items.set([]);
    this.stock.set([]);
    if (place.kind === 'Desk' || place.kind === 'Room' || place.kind === 'Store') {
      this.api.assets({ placeId: place.id }).then((items) => this.items.set(items.filter((item) => item.status !== 'Retired' && item.status !== 'Lost')), () => undefined);
    }

    if (place.kind === 'Store') {
      this.api.stock(null, place.id).then((stock) => this.stock.set(stock), () => undefined);
    }
  }
}
