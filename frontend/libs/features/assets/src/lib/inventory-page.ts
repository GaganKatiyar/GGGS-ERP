import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { AssetsApi } from '@gggs/shared/experience';
import type { AssetCategoryItem, AssetCondition, AssetDashboard, AssetItem, AssetRequestItem, AssetStatus, HolderKind, InventoryModule, InventoryPlaceItem, IssueTarget, StockItemView, StockMovementItem } from '@gggs/shared/models';
import { ASSET_CONDITIONS } from '@gggs/shared/models';
import { PageHeader, PersonPicker, SidePanel, Skeleton } from '@gggs/shared/ui';
import type { PickedPerson } from '@gggs/shared/ui';
import { AssetPanel } from './asset-panel';
import type { PanelRequest } from './asset-panel';
import { MODULE_TITLE, STATUS_LABEL, STATUS_TONE, holderLabel, holderText, message, money, shortDate, whereText } from './inv-shared';

type Tab = 'items' | 'requests' | 'repairs' | 'stock' | 'log';
type StockAction = 'add' | 'receive' | 'issue' | 'count' | null;

interface RegisterForm {
  categoryId: string;
  name: string;
  make: string;
  model: string;
  serial: string;
  vendor: string;
  purchaseDate: string;
  cost: string;
  warranty: string;
  storeId: string;
  condition: AssetCondition;
}

const blankRegister = (): RegisterForm => ({ categoryId: '', name: '', make: '', model: '', serial: '', vendor: '', purchaseDate: '', cost: '', warranty: '', storeId: '', condition: 'New' });

/** One inventory module (IT equipment or Admin): counts, the items and who holds them, and its stock. */
@Component({
  selector: 'gggs-inventory-page',
  imports: [RouterLink, PageHeader, Skeleton, SidePanel, PersonPicker, AssetPanel],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./inv-base.css'],
  styles: `
    :host { display: grid; gap: var(--gggs-space-4, 1.25rem); }
    .iv-stats { display: grid; grid-template-columns: repeat(auto-fit, minmax(8.5rem, 1fr)); }
    .iv-stat { padding: 0.85rem 1.1rem; border-inline-end: 1px solid var(--gggs-color-border); }
    .iv-stat:last-child { border-inline-end: 0; }
    .iv-stat span { display: block; font-size: 0.75rem; color: var(--gggs-color-text-muted); }
    .iv-stat b { display: block; margin-top: 0.1rem; font-size: 1.25rem; font-weight: 600; font-variant-numeric: tabular-nums; }
    .iv-stat b.warn { color: var(--gggs-color-warning-strong, var(--gggs-color-warning)); }
    .iv-stat b.crit { color: var(--gggs-color-danger); }
    .iv-foot { display: flex; justify-content: space-between; gap: 0.5rem; padding: 0.6rem 0.75rem; }
    .iv-choice { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 6.5rem), 1fr)); gap: 0.5rem; }
    .iv-choice label { position: relative; padding: 0.55rem 0.75rem; border: 1px solid var(--gggs-color-border-strong); border-radius: var(--gggs-radius-md, 0.5rem); cursor: pointer; font-size: 0.875rem; }
    .iv-choice input { position: absolute; opacity: 0; pointer-events: none; }
    .iv-choice label:has(input:checked) { border-color: var(--gggs-color-text); box-shadow: inset 0 0 0 1px var(--gggs-color-text); }
    .iv-note { display: grid; grid-template-columns: 7rem minmax(0, 1fr); gap: 0.5rem; padding: 0.7rem 0.9rem; border: 1px solid var(--gggs-color-border); border-radius: var(--gggs-radius-md, 0.5rem); background: var(--gggs-color-surface-sunken); font-size: 0.8125rem; margin: 0; }
    .iv-note dt { color: var(--gggs-color-text-muted); }
    .iv-note dd { margin: 0; }
    @media (max-width: 40rem) { .iv-stat { border-inline-end: 0; border-block-end: 1px solid var(--gggs-color-border); } }
  `,
  template: `
    <gggs-page-header [title]="title" [subtitle]="isIt ? 'Devices with a serial number: where each one is and who holds it.' : 'Furniture, facilities and cards tracked one by one, and supplies counted by quantity.'">
      <a class="btn" routerLink="/assets/locations">Locations</a>
      @if (canManage) {
        @if (!isIt) {
          <button type="button" class="btn" (click)="openStock('add', null)">Add stock item</button>
        }
        <button type="button" class="btn btn--primary" (click)="openRegister()"><i class="pi pi-plus" aria-hidden="true"></i> {{ isIt ? 'Add equipment' : 'Add item' }}</button>
      }
    </gggs-page-header>

    @if (dashboard(); as d) {
      <div class="iv-panel iv-stats">
        <div class="iv-stat"><span>{{ isIt ? 'Total' : 'Tracked items' }}</span><b>{{ d.total }}</b></div>
        <div class="iv-stat"><span>Assigned</span><b>{{ d.assigned }}</b></div>
        <div class="iv-stat"><span>In store</span><b>{{ d.inStock }}</b></div>
        <div class="iv-stat"><span>In repair</span><b [class.warn]="d.inRepair > 0">{{ d.inRepair }}</b></div>
        <div class="iv-stat"><span>At desks and rooms</span><b>{{ d.atPlaces ?? 0 }}</b></div>
        <div class="iv-stat"><span>At customer sites</span><b>{{ d.atClients ?? 0 }}</b></div>
        @if (isIt) {
          <div class="iv-stat"><span>Warranty ending (60 days)</span><b [class.warn]="d.warrantyExpiring > 0">{{ d.warrantyExpiring }}</b></div>
        } @else {
          <div class="iv-stat"><span>Stock items low</span><b [class.crit]="(d.stockLow ?? 0) > 0">{{ d.stockLow ?? 0 }}</b></div>
        }
        <div class="iv-stat"><span>Open requests</span><b>{{ d.openRequests }}</b></div>
      </div>
    } @else if (!error()) {
      <gggs-skeleton [lines]="2" />
    }

    <section class="iv-panel">
      <div class="iv-tabs" role="tablist" aria-label="Views">
        @for (item of tabs(); track item.key) {
          <button type="button" role="tab" [attr.aria-selected]="tab() === item.key" (click)="selectTab(item.key)">{{ item.label }}@if (item.count !== null) {<small>{{ item.count }}</small>}</button>
        }
      </div>

      @switch (tab()) {
        @case ('items') {
          <div class="iv-filters">
            <input class="iv-search" type="search" [placeholder]="isIt ? 'Search tag, model, serial or holder' : 'Search tag, item or holder'" aria-label="Search" [value]="search()" (input)="search.set($any($event.target).value)" />
            <select aria-label="Category" [value]="categoryFilter()" (change)="categoryFilter.set($any($event.target).value)">
              <option value="">All categories</option>
              @for (category of trackedCategories(); track category.id) { <option [value]="category.id" [selected]="category.id === categoryFilter()">{{ category.name }}</option> }
            </select>
            <select aria-label="Status" [value]="statusFilter()" (change)="statusFilter.set($any($event.target).value)">
              <option value="">All</option>
              @for (status of statuses; track status) { <option [value]="status" [selected]="status === statusFilter()">{{ statusLabel[status] }}</option> }
            </select>
            <select aria-label="Assigned to" [value]="holderFilter()" (change)="holderFilter.set($any($event.target).value)">
              <option value="">Assigned to anyone</option>
              <option value="Employee">Employee</option>
              <option value="Place">Desk or room</option>
              <option value="Client">Customer</option>
            </select>
          </div>
          <div class="iv-table-wrap">
            <table class="iv-table">
              <thead><tr><th>{{ isIt ? 'Equipment' : 'Item' }}</th><th>Category</th>@if (isIt) {<th>Serial</th>}<th>Assigned to</th><th>Location</th><th>{{ isIt ? 'Warranty' : 'Condition' }}</th><th>Status</th><th></th></tr></thead>
              <tbody>
                @for (item of shown(); track item.id) {
                  <tr class="iv-row" tabindex="0" (click)="openItem(item.id)" (keydown.enter)="openItem(item.id)">
                    <td><span class="iv-main">{{ item.name }}</span><span class="iv-sub iv-num">{{ item.tag }}</span></td>
                    <td>{{ item.categoryName }}</td>
                    @if (isIt) {<td class="iv-num">{{ item.serialNumber ?? '—' }}</td>}
                    <td>
                      @if (holder(item); as h) {
                        <div class="iv-holder"><span class="iv-kind">{{ kindLabel(item) }}</span><div>{{ h.name }}<span class="iv-sub">{{ h.sub }}</span></div></div>
                      } @else {
                        <span class="iv-meta">Not assigned</span>
                      }
                    </td>
                    <td>{{ where(item) }}</td>
                    @if (isIt) {
                      <td [class.iv-warn]="item.warrantyExpiringSoon">{{ item.warrantyUntil ? date(item.warrantyUntil) : '—' }}</td>
                    } @else {
                      <td>{{ item.condition }}</td>
                    }
                    <td><span [class]="'iv-status iv-status--' + tone[item.status]">{{ statusLabel[item.status] }}</span></td>
                    <td>
                      @if (canManage) {
                        <div class="iv-actions">
                          @if (item.status === 'InStock') {
                            <button type="button" class="btn btn--sm btn--primary" (click)="$event.stopPropagation(); panel.set({ mode: 'assign', assetId: item.id })">Assign</button>
                          } @else if (item.status === 'Assigned') {
                            <button type="button" class="btn btn--sm" (click)="$event.stopPropagation(); panel.set({ mode: 'return', assetId: item.id })">Return</button>
                          }
                        </div>
                      }
                    </td>
                  </tr>
                } @empty {
                  <tr><td [attr.colspan]="isIt ? 8 : 7" class="iv-empty">{{ items().length ? 'Nothing matches these filters.' : 'Nothing recorded yet. Add the first item.' }}</td></tr>
                }
              </tbody>
            </table>
          </div>
          <div class="iv-foot"><span class="iv-meta">{{ shown().length }} of {{ items().length }} items</span></div>
        }
        @case ('requests') {
          <div class="iv-table-wrap">
            <table class="iv-table">
              <thead><tr><th>Request</th><th>For</th><th>Reason</th><th>Status</th><th>Raised</th><th></th></tr></thead>
              <tbody>
                @for (request of moduleRequests(); track request.id) {
                  <tr>
                    <td><span class="iv-main">{{ request.categoryName }}</span>@if (request.assetTag) {<span class="iv-sub">{{ request.assetTag }}</span>}</td>
                    <td>{{ request.employeeName }}</td>
                    <td>{{ request.reason }}@if (request.response) {<span class="iv-sub">{{ request.response }}</span>}</td>
                    <td><span [class]="'iv-status ' + (request.status === 'Requested' ? 'iv-status--repair' : request.status === 'Fulfilled' ? 'iv-status--stock' : 'iv-status--retired')">{{ request.status }}</span></td>
                    <td class="iv-num iv-meta">{{ date(request.createdDate) }}</td>
                    <td>
                      @if (canManage && request.status === 'Requested') {
                        <div class="iv-actions">
                          <button type="button" class="btn btn--sm" (click)="startReject(request)">Decline</button>
                          <button type="button" class="btn btn--sm btn--primary" (click)="fulfil(request)">Fulfil</button>
                        </div>
                      }
                    </td>
                  </tr>
                } @empty {
                  <tr><td colspan="6" class="iv-empty">No requests.</td></tr>
                }
              </tbody>
            </table>
          </div>
        }
        @case ('repairs') {
          <div class="iv-table-wrap">
            <table class="iv-table">
              <thead><tr><th>Item</th><th>Vendor</th><th>Expected back</th><th>Category</th><th></th></tr></thead>
              <tbody>
                @for (item of repairs(); track item.id) {
                  <tr class="iv-row" (click)="openItem(item.id)">
                    <td><span class="iv-main">{{ item.name }}</span><span class="iv-sub iv-num">{{ item.tag }}</span></td>
                    <td>{{ item.repairVendor ?? '—' }}</td>
                    <td [class.iv-crit]="overdue(item.repairDueOn)">{{ item.repairDueOn ? date(item.repairDueOn) : '—' }}{{ overdue(item.repairDueOn) ? ' · overdue' : '' }}</td>
                    <td>{{ item.categoryName }}</td>
                    <td>@if (canManage) {<div class="iv-actions"><button type="button" class="btn btn--sm" (click)="$event.stopPropagation(); panel.set({ mode: 'repaired', assetId: item.id })">Back from repair</button></div>}</td>
                  </tr>
                } @empty {
                  <tr><td colspan="5" class="iv-empty">Nothing is in repair.</td></tr>
                }
              </tbody>
            </table>
          </div>
        }
        @case ('stock') {
          <div class="iv-table-wrap">
            <table class="iv-table">
              <thead><tr><th>Stock item</th><th>Category</th><th>Store</th><th>In stock</th><th>Reorder at</th><th>Level</th><th></th></tr></thead>
              <tbody>
                @for (item of stock(); track item.id) {
                  <tr>
                    <td><span class="iv-main">{{ item.name }}</span>@if (!item.isActive) {<span class="iv-sub">Off</span>}</td>
                    <td>{{ item.categoryName }}</td>
                    <td>{{ item.storeName }}<span class="iv-sub">{{ item.storePath }}</span></td>
                    <td class="iv-num" [class.iv-crit]="item.isLow">{{ qty(item.quantity) }} {{ item.unit }}</td>
                    <td class="iv-num iv-meta">{{ qty(item.reorderLevel) }} {{ item.unit }}</td>
                    <td><div class="iv-bar"><i [class.iv-bar--low]="item.isLow" [style.width.%]="level(item)"></i></div>@if (item.isLow) {<span class="iv-sub iv-crit">Reorder now</span>}</td>
                    <td>
                      @if (canManage) {
                        <div class="iv-actions">
                          <button type="button" class="btn btn--sm" (click)="openStock('count', item)">Count</button>
                          <button type="button" class="btn btn--sm" (click)="openStock('receive', item)">Receive</button>
                          <button type="button" class="btn btn--sm btn--primary" [disabled]="item.quantity <= 0" (click)="openStock('issue', item)">Issue</button>
                        </div>
                      }
                    </td>
                  </tr>
                } @empty {
                  <tr><td colspan="7" class="iv-empty">No stock items yet. Add supplies such as paper, pens or pantry items.</td></tr>
                }
              </tbody>
            </table>
          </div>
        }
        @case ('log') {
          <div class="iv-table-wrap">
            <table class="iv-table">
              <thead><tr><th>When</th><th>Item</th><th>Movement</th><th>Quantity</th><th>To / from</th><th>By</th></tr></thead>
              <tbody>
                @for (row of log(); track row.id) {
                  <tr>
                    <td class="iv-num iv-meta">{{ date(row.on) }}</td>
                    <td>{{ row.itemName }}</td>
                    <td>{{ row.kind }}</td>
                    <td class="iv-num">{{ row.quantity > 0 ? '+' : '' }}{{ qty(row.quantity) }} {{ row.unit }}</td>
                    <td>{{ row.targetName ?? row.vendor ?? '' }}@if (row.purpose || row.note) {<span class="iv-sub">{{ row.purpose ?? row.note }}</span>}</td>
                    <td class="iv-meta">{{ row.byName ?? '' }}</td>
                  </tr>
                } @empty {
                  <tr><td colspan="6" class="iv-empty">Nothing received or issued yet.</td></tr>
                }
              </tbody>
            </table>
          </div>
        }
      }
      @if (error()) {
        <p class="alert alert--danger" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i><span>{{ error() }}</span></p>
      }
    </section>

    <gggs-inv-asset-panel [(request)]="panel" [places]="places()" [categories]="categories()" (changed)="reload()" />

    <gggs-side-panel [(visible)]="registerOpen" [title]="isIt ? 'Add equipment' : 'Add item'" [subtitle]="title" saveLabel="Save" [busy]="busy()" [error]="formError()" (save)="register()">
      <div class="iv-grid2">
        <label class="field">
          <span class="field__label">Category <b class="iv-req">*</b></span>
          <select [value]="form().categoryId" (change)="patch({ categoryId: $any($event.target).value })">
            <option value="">Select</option>
            @for (category of trackedCategories(); track category.id) { <option [value]="category.id" [selected]="category.id === form().categoryId">{{ category.name }}</option> }
          </select>
          @if (formCategory(); as c) { <span class="field__hint">Tag starts {{ c.tagPrefix }}-</span> }
        </label>
        <label class="field"><span class="field__label">Name <b class="iv-req">*</b></span><input type="text" maxlength="200" [placeholder]="isIt ? 'For example: Dell Latitude 7450' : 'For example: Ergonomic chair'" [value]="form().name" (input)="patch({ name: $any($event.target).value })" /></label>
        <label class="field"><span class="field__label">Serial number @if (formCategory()?.requiresSerial) {<b class="iv-req">*</b>}</span><input type="text" maxlength="100" [value]="form().serial" (input)="patch({ serial: $any($event.target).value })" /></label>
        <label class="field"><span class="field__label">Make</span><input type="text" maxlength="100" [value]="form().make" (input)="patch({ make: $any($event.target).value })" /></label>
        <label class="field"><span class="field__label">Model</span><input type="text" maxlength="100" [value]="form().model" (input)="patch({ model: $any($event.target).value })" /></label>
        <label class="field"><span class="field__label">Vendor</span><input type="text" maxlength="200" [value]="form().vendor" (input)="patch({ vendor: $any($event.target).value })" /></label>
        <label class="field"><span class="field__label">Bought on</span><input type="date" [value]="form().purchaseDate" (change)="patch({ purchaseDate: $any($event.target).value })" /></label>
        <label class="field"><span class="field__label">Cost (₹)</span><input type="number" min="0" [value]="form().cost" (input)="patch({ cost: $any($event.target).value })" /></label>
        @if (isIt) {
          <label class="field"><span class="field__label">Warranty until</span><input type="date" [value]="form().warranty" (change)="patch({ warranty: $any($event.target).value })" /></label>
        }
        <label class="field">
          <span class="field__label">Condition</span>
          <select [value]="form().condition" (change)="patch({ condition: $any($event.target).value })">
            @for (option of conditions; track option) { <option [value]="option" [selected]="option === form().condition">{{ option }}</option> }
          </select>
        </label>
      </div>
      <label class="field">
        <span class="field__label">Goes to store</span>
        <select [value]="form().storeId" (change)="patch({ storeId: $any($event.target).value })">
          <option value="">No store yet</option>
          @for (store of stores(); track store.id) { <option [value]="store.id" [selected]="store.id === form().storeId">{{ store.path ? store.path + ' › ' : '' }}{{ store.name }}</option> }
        </select>
      </label>
    </gggs-side-panel>

    <gggs-side-panel [visible]="!!stockAction()" (visibleChange)="!$event && stockAction.set(null)" [title]="stockTitle()" [subtitle]="stockItem() ? stockItem()!.name + ' · ' + qty(stockItem()!.quantity) + ' ' + stockItem()!.unit + ' in ' + stockItem()!.storeName : 'Admin Inventory'" [saveLabel]="stockSave()" [busy]="busy()" [error]="formError()" (save)="saveStock()">
      @switch (stockAction()) {
        @case ('add') {
          <div class="iv-grid2">
            <label class="field">
              <span class="field__label">Category <b class="iv-req">*</b></span>
              <select [value]="stockCategory()" (change)="stockCategory.set($any($event.target).value)">
                <option value="">Select</option>
                @for (category of quantityCategories(); track category.id) { <option [value]="category.id" [selected]="category.id === stockCategory()">{{ category.name }}</option> }
              </select>
            </label>
            <label class="field"><span class="field__label">Name <b class="iv-req">*</b></span><input type="text" maxlength="200" placeholder="For example: A4 paper (ream of 500)" [value]="stockName()" (input)="stockName.set($any($event.target).value)" /></label>
            <label class="field"><span class="field__label">Unit <b class="iv-req">*</b></span><input type="text" maxlength="30" placeholder="reams, boxes, pcs" [value]="stockUnit()" (input)="stockUnit.set($any($event.target).value)" /></label>
            <label class="field">
              <span class="field__label">Store <b class="iv-req">*</b></span>
              <select [value]="stockStore()" (change)="stockStore.set($any($event.target).value)">
                <option value="">Select</option>
                @for (store of stores(); track store.id) { <option [value]="store.id" [selected]="store.id === stockStore()">{{ store.name }}</option> }
              </select>
            </label>
            <label class="field"><span class="field__label">Reorder when at</span><input type="number" min="0" [value]="reorder()" (input)="reorder.set(+$any($event.target).value)" /></label>
            <label class="field"><span class="field__label">Opening stock</span><input type="number" min="0" [value]="quantity()" (input)="quantity.set(+$any($event.target).value)" /></label>
          </div>
          @if (!stores().length) { <p class="iv-meta">Add a store under Locations first.</p> }
        }
        @case ('receive') {
          <div class="iv-grid2">
            <label class="field"><span class="field__label">Quantity <b class="iv-req">*</b></span><input type="number" min="1" [value]="quantity()" (input)="quantity.set(+$any($event.target).value)" /></label>
            <label class="field"><span class="field__label">Unit cost (₹)</span><input type="number" min="0" [value]="unitCost() ?? ''" (input)="unitCost.set($any($event.target).value === '' ? null : +$any($event.target).value)" /></label>
            <label class="field"><span class="field__label">Vendor</span><input type="text" maxlength="200" [value]="stockVendor()" (input)="stockVendor.set($any($event.target).value)" /></label>
            <label class="field"><span class="field__label">Invoice no.</span><input type="text" maxlength="50" [value]="invoice()" (input)="invoice.set($any($event.target).value)" /></label>
          </div>
        }
        @case ('issue') {
          <label class="field"><span class="field__label">Quantity <b class="iv-req">*</b></span><input type="number" min="1" [max]="stockItem()?.quantity ?? 0" [value]="quantity()" (input)="quantity.set(+$any($event.target).value)" /></label>
          <div class="field">
            <span class="field__label">Issue to <b class="iv-req">*</b></span>
            <div class="iv-choice" role="radiogroup" aria-label="Issue to">
              @for (target of issueTargets(); track target) {
                <label><input type="radio" name="iv-issue" [checked]="issueTo() === target" (change)="issueTo.set(target)" />{{ target }}</label>
              }
            </div>
          </div>
          @switch (issueTo()) {
            @case ('Employee') {
              <div class="field">
                <span class="field__label">Employee <b class="iv-req">*</b></span>
                @if (issueEmployee(); as person) {
                  <span class="iv-chips"><span class="iv-chip">{{ person.name }}<button type="button" aria-label="Change employee" (click)="issueEmployee.set(null)">×</button></span></span>
                } @else {
                  <gggs-person-picker [search]="people" label="Employee" (picked)="issueEmployee.set($event)" />
                }
              </div>
            }
            @case ('Room') {
              <label class="field">
                <span class="field__label">Room <b class="iv-req">*</b></span>
                <select [value]="issueRoom()" (change)="issueRoom.set($any($event.target).value)">
                  <option value="">Select</option>
                  @for (room of rooms(); track room.id) { <option [value]="room.id" [selected]="room.id === issueRoom()">{{ room.path ? room.path + ' › ' : '' }}{{ room.name }}</option> }
                </select>
              </label>
            }
            @default {
              <label class="field">
                <span class="field__label">Department <b class="iv-req">*</b></span>
                <select [value]="issueDepartment()" (change)="issueDepartment.set($any($event.target).value)">
                  <option value="">Select</option>
                  @for (department of departments(); track department.id) { <option [value]="department.id" [selected]="department.id === issueDepartment()">{{ department.name }}</option> }
                </select>
              </label>
            }
          }
          <label class="field">
            <span class="field__label">Purpose</span>
            <select [value]="purpose()" (change)="purpose.set($any($event.target).value)">
              <option>Daily use</option><option>Joining kit</option><option>Event or meeting</option><option>Replacement</option>
            </select>
          </label>
          @if (stockItem(); as s) {
            <dl class="iv-note"><dt>After issue</dt><dd>{{ qty(s.quantity - quantity()) }} {{ s.unit }} left{{ s.quantity - quantity() <= s.reorderLevel ? ', at or below the reorder level' : '' }}</dd></dl>
          }
        }
        @case ('count') {
          <label class="field"><span class="field__label">Counted quantity <b class="iv-req">*</b></span><input type="number" min="0" [value]="quantity()" (input)="quantity.set(+$any($event.target).value)" /><span class="field__hint">The difference is recorded in the issue log.</span></label>
        }
      }
      @if (stockAction() !== 'add') {
        <label class="field"><span class="field__label">Note</span><input type="text" maxlength="500" [value]="stockNote()" (input)="stockNote.set($any($event.target).value)" /></label>
      }
    </gggs-side-panel>

    <gggs-side-panel [visible]="!!rejecting()" (visibleChange)="!$event && rejecting.set(null)" title="Decline request" [subtitle]="rejecting() ? rejecting()!.categoryName + ' for ' + rejecting()!.employeeName : ''" saveLabel="Decline" [danger]="true" [busy]="busy()" [error]="formError()" (save)="reject()">
      <label class="field"><span class="field__label">Why <b class="iv-req">*</b></span><textarea rows="4" maxlength="1000" [value]="stockNote()" (input)="stockNote.set($any($event.target).value)"></textarea></label>
    </gggs-side-panel>
  `,
})
export class InventoryPage {
  private readonly api = inject(AssetsApi);
  private readonly route = inject(ActivatedRoute);

  protected readonly module: InventoryModule = this.route.snapshot.data['module'] === 'Admin' ? 'Admin' : 'It';
  protected readonly isIt = this.module === 'It';
  protected readonly title = MODULE_TITLE[this.module];
  protected readonly canManage = inject(PermissionStore).has('asset.asset.manage');
  protected readonly people = (term: string) => this.api.people(term);
  protected readonly statuses: readonly AssetStatus[] = ['InStock', 'Assigned', 'InRepair', 'Retired', 'Lost'];
  protected readonly statusLabel = STATUS_LABEL;
  protected readonly tone = STATUS_TONE;
  protected readonly conditions = ASSET_CONDITIONS;
  protected readonly holder = holderText;
  protected readonly kindLabel = holderLabel;
  protected readonly where = whereText;
  protected readonly date = shortDate;
  protected readonly money = money;

  protected readonly dashboard = signal<AssetDashboard | null>(null);
  protected readonly items = signal<readonly AssetItem[]>([]);
  protected readonly categories = signal<readonly AssetCategoryItem[]>([]);
  protected readonly requests = signal<readonly AssetRequestItem[]>([]);
  protected readonly places = signal<readonly InventoryPlaceItem[]>([]);
  protected readonly stock = signal<readonly StockItemView[]>([]);
  protected readonly log = signal<readonly StockMovementItem[]>([]);
  protected readonly departments = signal<readonly { id: string; name: string }[]>([]);
  protected readonly error = signal<string | null>(null);
  protected readonly formError = signal<string | null>(null);
  protected readonly busy = signal(false);

  protected readonly tab = signal<Tab>('items');
  protected readonly search = signal('');
  protected readonly categoryFilter = signal('');
  protected readonly statusFilter = signal('');
  protected readonly holderFilter = signal('');
  protected readonly panel = signal<PanelRequest | null>(null);

  protected readonly registerOpen = signal(false);
  protected readonly form = signal<RegisterForm>(blankRegister());

  protected readonly stockAction = signal<StockAction>(null);
  protected readonly stockItem = signal<StockItemView | null>(null);
  protected readonly stockCategory = signal('');
  protected readonly stockName = signal('');
  protected readonly stockUnit = signal('');
  protected readonly stockStore = signal('');
  protected readonly reorder = signal(0);
  protected readonly quantity = signal(1);
  protected readonly unitCost = signal<number | null>(null);
  protected readonly stockVendor = signal('');
  protected readonly invoice = signal('');
  protected readonly issueTo = signal<IssueTarget>('Employee');
  protected readonly issueEmployee = signal<PickedPerson | null>(null);
  protected readonly issueRoom = signal('');
  protected readonly issueDepartment = signal('');
  protected readonly purpose = signal('Daily use');
  protected readonly stockNote = signal('');
  protected readonly rejecting = signal<AssetRequestItem | null>(null);

  protected readonly moduleCategories = computed(() => this.categories().filter((category) => (category.module ?? 'It') === this.module));
  protected readonly trackedCategories = computed(() => this.moduleCategories().filter((category) => (category.tracking ?? 'Tracked') === 'Tracked' && category.isActive));
  protected readonly quantityCategories = computed(() => this.moduleCategories().filter((category) => category.tracking === 'Quantity' && category.isActive));
  protected readonly formCategory = computed(() => this.categories().find((category) => category.id === this.form().categoryId) ?? null);
  protected readonly moduleRequests = computed(() => this.requests().filter((request) => (request.module ?? 'It') === this.module));
  protected readonly repairs = computed(() => this.items().filter((item) => item.status === 'InRepair'));
  protected readonly stores = computed(() => this.places().filter((place) => place.kind === 'Store' && place.isActive));
  protected readonly rooms = computed(() => this.places().filter((place) => place.kind === 'Room' && place.isActive));

  protected readonly tabs = computed(() => {
    const open = this.moduleRequests().filter((request) => request.status === 'Requested').length;
    const tabs: { key: Tab; label: string; count: number | null }[] = [{ key: 'items', label: this.isIt ? 'Equipment' : 'Tracked items', count: this.items().filter((item) => item.status !== 'Retired' && item.status !== 'Lost').length }];
    if (!this.isIt) {
      tabs.push({ key: 'stock', label: 'Stock items', count: this.stock().length }, { key: 'log', label: 'Issue log', count: null });
    }

    tabs.push({ key: 'requests', label: 'Requests', count: open }, { key: 'repairs', label: 'Repairs', count: this.repairs().length });
    return tabs;
  });

  protected readonly shown = computed(() => {
    const term = this.search().trim().toLowerCase();
    const category = this.categoryFilter();
    const status = this.statusFilter();
    const holder = this.holderFilter() as HolderKind | '';
    return this.items().filter(
      (item) =>
        (!category || item.categoryId === category) &&
        (status ? item.status === status : item.status !== 'Retired' && item.status !== 'Lost') &&
        (!holder || item.holderKind === holder) &&
        (!term || `${item.tag} ${item.name} ${item.serialNumber ?? ''} ${item.assignedName ?? ''} ${item.placeName ?? ''} ${item.clientName ?? ''}`.toLowerCase().includes(term)),
    );
  });

  protected readonly issueTargets = computed<readonly IssueTarget[]>(() => {
    const allowed = this.categories().find((category) => category.id === this.stockItem()?.categoryId)?.assignableTo ?? ['Employee', 'Room', 'Department'];
    return (['Employee', 'Room', 'Department'] as const).filter((target) => allowed.includes(target));
  });

  protected readonly stockTitle = computed(() => ({ add: 'Add stock item', receive: 'Receive stock', issue: 'Issue stock', count: 'Stock count' })[this.stockAction() ?? 'add']);
  protected readonly stockSave = computed(() => ({ add: 'Save', receive: 'Receive', issue: 'Issue', count: 'Save count' })[this.stockAction() ?? 'add']);

  constructor() {
    this.api.categories().then((categories) => this.categories.set(categories), () => undefined);
    this.api.places().then((places) => this.places.set(places), () => undefined);
    this.reload();
    const item = this.route.snapshot.queryParamMap.get('item');
    if (item) {
      queueMicrotask(() => this.openItem(item));
    }
  }

  protected reload(): void {
    this.api.dashboard(this.module).then((d) => this.dashboard.set(d), (error: unknown) => this.error.set(message(error, 'The counts could not be loaded.')));
    this.api.assets({ module: this.module }).then((items) => this.items.set(items), (error: unknown) => this.error.set(message(error, 'The items could not be loaded.')));
    this.api.requests().then((requests) => this.requests.set(requests), () => undefined);
    if (!this.isIt) {
      this.api.stock(this.module).then((stock) => this.stock.set(stock), () => undefined);
      this.api.movements(this.module).then((log) => this.log.set(log), () => undefined);
    }
  }

  protected selectTab(tab: Tab): void {
    this.tab.set(tab);
  }

  protected openItem(id: string): void {
    this.panel.set({ mode: 'detail', assetId: id });
  }

  protected fulfil(request: AssetRequestItem): void {
    this.panel.set({ mode: 'assign', assetId: null, categoryId: request.categoryId, requestId: request.id, employee: { id: request.employeeId, name: request.employeeName ?? 'Employee' } });
  }

  protected startReject(request: AssetRequestItem): void {
    this.stockNote.set('');
    this.formError.set(null);
    this.rejecting.set(request);
  }

  protected async reject(): Promise<void> {
    const request = this.rejecting();
    if (!request) {
      return;
    }

    await this.run(async () => {
      this.requests.set(await this.api.reject(request.id, this.stockNote()));
      this.rejecting.set(null);
    });
  }

  protected overdue(iso: string | undefined): boolean {
    return !!iso && new Date(`${iso}T23:59:59`) < new Date();
  }

  protected qty(value: number): string {
    return Number.isInteger(value) ? String(value) : value.toFixed(2);
  }

  protected level(item: StockItemView): number {
    return Math.min(100, (item.quantity / Math.max(1, item.reorderLevel * 2)) * 100);
  }

  protected patch(change: Partial<RegisterForm>): void {
    this.form.update((form) => ({ ...form, ...change }));
  }

  protected openRegister(): void {
    this.form.set({ ...blankRegister(), storeId: this.stores()[0]?.id ?? '' });
    this.formError.set(null);
    this.registerOpen.set(true);
  }

  protected async register(): Promise<void> {
    const form = this.form();
    if (!form.categoryId || !form.name.trim()) {
      this.formError.set('Choose the category and give the item a name.');
      return;
    }

    await this.run(async () => {
      await this.api.register(
        {
          categoryId: form.categoryId,
          name: form.name,
          make: form.make || null,
          model: form.model || null,
          serialNumber: form.serial || null,
          purchaseDate: form.purchaseDate || null,
          purchaseCost: form.cost === '' ? null : +form.cost,
          vendor: form.vendor || null,
          warrantyUntil: form.warranty || null,
          locationId: null,
          notes: null,
        },
        form.condition,
        form.storeId || null,
      );
      this.registerOpen.set(false);
      this.reload();
    });
  }

  protected openStock(action: Exclude<StockAction, null>, item: StockItemView | null): void {
    this.stockItem.set(item);
    this.formError.set(null);
    this.quantity.set(action === 'count' ? (item?.quantity ?? 0) : action === 'add' ? 0 : 1);
    this.unitCost.set(null);
    this.stockVendor.set('');
    this.invoice.set('');
    this.stockNote.set('');
    this.issueEmployee.set(null);
    this.issueRoom.set('');
    this.issueDepartment.set('');
    this.purpose.set('Daily use');
    this.stockCategory.set(this.quantityCategories()[0]?.id ?? '');
    this.stockName.set('');
    this.stockUnit.set('');
    this.stockStore.set(this.stores()[0]?.id ?? '');
    this.reorder.set(0);
    this.stockAction.set(action);
    if (action === 'issue') {
      this.issueTo.set(this.issueTargets()[0] ?? 'Employee');
      if (!this.departments().length) {
        this.api.departments().then((departments) => this.departments.set(departments), () => undefined);
      }
    }
  }

  protected async saveStock(): Promise<void> {
    const action = this.stockAction();
    const item = this.stockItem();
    await this.run(async () => {
      if (action === 'add') {
        await this.api.saveStockItem(null, { categoryId: this.stockCategory(), name: this.stockName(), unit: this.stockUnit(), storePlaceId: this.stockStore(), reorderLevel: this.reorder(), openingQuantity: this.quantity(), isActive: true });
      } else if (item && action === 'receive') {
        await this.api.receiveStock(item.id, { quantity: this.quantity(), unitCost: this.unitCost(), vendor: this.stockVendor() || null, invoiceNumber: this.invoice() || null, note: this.stockNote() || null });
      } else if (item && action === 'issue') {
        const to = this.issueTo();
        await this.api.issueStock(item.id, {
          quantity: this.quantity(),
          target: to,
          employeeId: to === 'Employee' ? (this.issueEmployee()?.id ?? null) : null,
          placeId: to === 'Room' ? this.issueRoom() || null : null,
          departmentId: to === 'Department' ? this.issueDepartment() || null : null,
          purpose: this.purpose(),
          note: this.stockNote() || null,
        });
      } else if (item && action === 'count') {
        await this.api.countStock(item.id, this.quantity(), this.stockNote() || null);
      }

      this.stockAction.set(null);
      this.reload();
    });
  }

  private async run(work: () => Promise<void>): Promise<void> {
    this.busy.set(true);
    this.formError.set(null);
    try {
      await work();
    } catch (error) {
      this.formError.set(message(error, 'That could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }
}
