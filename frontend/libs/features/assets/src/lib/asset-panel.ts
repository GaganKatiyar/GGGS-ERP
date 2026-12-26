import { ChangeDetectionStrategy, Component, computed, effect, inject, input, model, output, signal, untracked } from '@angular/core';
import { PermissionStore } from '@gggs/core/permissions';
import { AssetsApi } from '@gggs/shared/experience';
import type { AssetCategoryItem, AssetCondition, AssetItem, AssetView, AssignTarget, InventoryPlaceItem } from '@gggs/shared/models';
import { ASSET_CONDITIONS } from '@gggs/shared/models';
import { PersonPicker, SidePanel } from '@gggs/shared/ui';
import type { PickedPerson } from '@gggs/shared/ui';
import { MODULE_SHORT, STATUS_LABEL, STATUS_TONE, TARGETS, childrenOf, holderLabel, holderText, message, money, shortDate, spotsUnder, todayIso, whereText } from './inv-shared';

export type PanelMode = 'detail' | 'assign' | 'return' | 'repair' | 'repaired' | 'retire' | 'lost';

/** What to open the panel on: an item and a mode, or "assign something here" with a place or a request. */
export interface PanelRequest {
  readonly mode: PanelMode;
  readonly assetId: string | null;
  readonly placeId?: string | null;
  readonly employee?: PickedPerson | null;
  readonly requestId?: string | null;
  readonly categoryId?: string | null;
}

const ACCESSORIES = ['Charger', 'Bag', 'Mouse', 'Keyboard', 'Cables'];

const TITLES: Record<PanelMode, string> = {
  detail: '',
  assign: 'Assign',
  return: 'Return or move',
  repair: 'Send for repair',
  repaired: 'Back from repair',
  retire: 'Retire item',
  lost: 'Report lost',
};

/** One tracked item in a panel from the right: details and history, or the step being taken. */
@Component({
  selector: 'gggs-inv-asset-panel',
  imports: [SidePanel, PersonPicker],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./inv-base.css'],
  styles: `
    :host { display: contents; }
    .ap-choice { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 6.5rem), 1fr)); gap: 0.5rem; }
    .ap-choice label { position: relative; display: grid; gap: 0.1rem; padding: 0.6rem 0.75rem; border: 1px solid var(--gggs-color-border-strong); border-radius: var(--gggs-radius-md, 0.5rem); cursor: pointer; font-size: 0.875rem; }
    .ap-choice label small { color: var(--gggs-color-text-muted); font-size: 0.75rem; }
    .ap-choice input { position: absolute; opacity: 0; pointer-events: none; }
    .ap-choice label:has(input:checked) { border-color: var(--gggs-color-text); box-shadow: inset 0 0 0 1px var(--gggs-color-text); }
    .ap-choice label:has(input:focus-visible) { outline: 2px solid var(--gggs-color-focus, var(--gggs-color-primary)); outline-offset: 2px; }
    .ap-grid3 { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 8.5rem), 1fr)); gap: var(--gggs-space-3); }
    .ap-fieldset { border: 1px solid var(--gggs-color-border); border-radius: var(--gggs-radius-md, 0.5rem); padding: 0.85rem; margin: 0; display: flex; flex-wrap: wrap; gap: 0.5rem 1rem; }
    .ap-fieldset legend { padding: 0 0.35rem; font-size: 0.75rem; font-weight: 500; color: var(--gggs-color-text-muted); }
    .ap-kv { display: grid; grid-template-columns: 8rem minmax(0, 1fr); gap: 0.45rem 0.75rem; margin: 0; font-size: 0.875rem; }
    .ap-kv dt { color: var(--gggs-color-text-muted); }
    .ap-kv dd { margin: 0; min-width: 0; overflow-wrap: anywhere; }
    .ap-now { display: flex; flex-wrap: wrap; gap: 0.5rem; align-items: center; }
    .ap-acts { display: flex; flex-wrap: wrap; gap: 0.5rem; padding-block: 0.25rem 0.5rem; border-block-end: 1px solid var(--gggs-color-border); }
    .ap-history { display: grid; }
    .ap-history > div { display: grid; grid-template-columns: 0.875rem minmax(0, 1fr); gap: 0.6rem; padding-block-end: 0.85rem; position: relative; }
    .ap-history > div::before { content: ''; width: 0.5rem; height: 0.5rem; border-radius: 50%; background: var(--gggs-color-text-muted); margin-block-start: 0.4rem; }
    .ap-history > div::after { content: ''; position: absolute; inset-inline-start: 0.22rem; top: 1rem; bottom: 0; width: 1px; background: var(--gggs-color-border-strong); }
    .ap-history > div:last-child::after { display: none; }
    .ap-history b { font-weight: 500; }
    .ap-hint { font-size: 0.75rem; color: var(--gggs-color-text-muted); margin: 0; }
    h3 { margin: 0; font-size: 0.875rem; }
  `,
  template: `
    <gggs-side-panel [visible]="!!request()" (visibleChange)="!$event && request.set(null)" [title]="title()" [subtitle]="subtitle()" [saveLabel]="saveLabel()" [busy]="busy()" [error]="error()" [danger]="mode() === 'lost'" (save)="save()">
      @if (mode() === 'detail') {
        @if (view(); as v) {
          <div class="ap-now">
            <span [class]="'iv-status iv-status--' + tone[v.asset.status]">{{ statusLabel[v.asset.status] }}</span>
            @if (holder(v.asset); as h) {
              <span class="iv-meta" style="display:inline">with</span><span class="iv-kind">{{ kindLabel(v.asset) }}</span><span>{{ h.name }}</span>
            }
          </div>
          @if (canManage) {
            <div class="ap-acts">
              @if (v.asset.status === 'InStock') {
                <button type="button" class="btn btn--primary btn--sm" (click)="switchTo('assign')">Assign</button>
                <button type="button" class="btn btn--sm" (click)="switchTo('repair')">Send for repair</button>
                <button type="button" class="btn btn--sm" (click)="switchTo('retire')">Retire</button>
              }
              @if (v.asset.status === 'Assigned') {
                <button type="button" class="btn btn--primary btn--sm" (click)="switchTo('return')">Return or move</button>
                <button type="button" class="btn btn--sm" (click)="switchTo('repair')">Send for repair</button>
                <button type="button" class="btn btn--sm" (click)="switchTo('lost')">Report lost</button>
              }
              @if (v.asset.status === 'InRepair') {
                <button type="button" class="btn btn--primary btn--sm" (click)="switchTo('repaired')">Back from repair</button>
              }
            </div>
          }
          <dl class="ap-kv">
            <dt>Category</dt><dd>{{ v.asset.categoryName }} · {{ moduleLabel[v.asset.module ?? 'It'] }}</dd>
            @if (v.asset.serialNumber) { <dt>Serial</dt><dd class="iv-num">{{ v.asset.serialNumber }}</dd> }
            @if (v.asset.make || v.asset.model) { <dt>Make and model</dt><dd>{{ v.asset.make ?? '' }} {{ v.asset.model ?? '' }}</dd> }
            <dt>Where</dt><dd>{{ where(v.asset) }}</dd>
            @if (holder(v.asset); as h) { @if (h.sub) { <dt>Holder</dt><dd>{{ h.sub }}</dd> } }
            @if (v.asset.accessories) { <dt>Handed over with</dt><dd>{{ v.asset.accessories }}</dd> }
            @if (v.asset.expectedReturnOn) { <dt>Due back</dt><dd>{{ date(v.asset.expectedReturnOn) }}</dd> }
            <dt>Condition</dt><dd>{{ v.asset.condition }}</dd>
            <dt>Bought</dt><dd>{{ v.asset.purchaseDate ? date(v.asset.purchaseDate) : '—' }}{{ v.asset.purchaseCost ? ' · ' + money(v.asset.purchaseCost) : '' }}{{ v.asset.vendor ? ' · ' + v.asset.vendor : '' }}</dd>
            <dt>Book value</dt><dd class="iv-num">{{ money(v.asset.bookValue) }}</dd>
            @if (v.asset.warrantyUntil) { <dt>Warranty</dt><dd [class.iv-warn]="v.asset.warrantyExpiringSoon">{{ date(v.asset.warrantyUntil) }}</dd> }
            @if (v.asset.repairVendor || v.asset.repairDueOn) { <dt>Repair</dt><dd>{{ v.asset.repairVendor ?? '' }}{{ v.asset.repairDueOn ? ' · back ' + date(v.asset.repairDueOn) : '' }}</dd> }
          </dl>
          <h3>History</h3>
          <div class="ap-history">
            @for (event of v.history; track event.id) {
              <div><span></span><p><b>{{ event.kind }}{{ event.employeeName ? ' · ' + event.employeeName : '' }}</b><span class="iv-sub">{{ date(event.on) }}{{ event.byName ? ' by ' + event.byName : '' }}{{ event.cost ? ' · ' + money(event.cost) : '' }}{{ event.note ? ' · ' + event.note : '' }}</span></p></div>
            }
          </div>
        } @else {
          <p class="iv-meta">Loading…</p>
        }
      } @else if (mode() === 'assign') {
        @if (!request()?.assetId) {
          <label class="field">
            <span class="field__label">Item <b class="iv-req">*</b></span>
            <select [value]="pickedId()" (change)="pickedId.set($any($event.target).value)">
              <option value="">Select</option>
              @for (item of candidates(); track item.id) { <option [value]="item.id" [selected]="item.id === pickedId()">{{ item.name }} · {{ item.tag }}</option> }
            </select>
            @if (!candidates().length) { <span class="field__hint">Nothing in stock fits here.</span> }
          </label>
        }
        <div class="field">
          <span class="field__label">Assign to <b class="iv-req">*</b></span>
          <div class="ap-choice" role="radiogroup" aria-label="Assign to">
            @for (target of targets(); track target.value) {
              <label><input type="radio" name="ap-to" [checked]="to() === target.value" (change)="setTo(target.value)" />{{ target.label }}<small>{{ target.hint }}</small></label>
            }
          </div>
        </div>
        @switch (to()) {
          @case ('Employee') {
            <div class="field">
              <span class="field__label">Employee <b class="iv-req">*</b></span>
              @if (employee(); as person) {
                <span class="iv-chips"><span class="iv-chip">{{ person.name }}<button type="button" aria-label="Change employee" (click)="employee.set(null)">×</button></span></span>
              } @else {
                <gggs-person-picker [search]="people" label="Employee" placeholder="Search by name or employee code" (picked)="employee.set($event)" />
              }
            </div>
            <label class="field"><span class="field__label">Expected return</span><input type="date" [value]="returnBy()" (change)="returnBy.set($any($event.target).value)" /><span class="field__hint">Leave empty for permanent use.</span></label>
          }
          @case ('Client') {
            <div class="iv-grid2">
              <label class="field">
                <span class="field__label">Customer <b class="iv-req">*</b></span>
                <select [value]="clientId()" (change)="clientId.set($any($event.target).value)">
                  <option value="">Select</option>
                  @for (client of clients(); track client.id) { <option [value]="client.id" [selected]="client.id === clientId()">{{ client.name }}</option> }
                </select>
              </label>
              <label class="field"><span class="field__label">Return by <b class="iv-req">*</b></span><input type="date" [value]="returnBy()" (change)="returnBy.set($any($event.target).value)" /></label>
            </div>
            <label class="field"><span class="field__label">Site</span><input type="text" maxlength="200" placeholder="Office or address at the customer" [value]="site()" (input)="site.set($any($event.target).value)" /></label>
          }
          @default {
            <div class="ap-grid3">
              <label class="field">
                <span class="field__label">Office</span>
                <select [value]="officeId()" (change)="officeId.set($any($event.target).value); floorId.set(''); spotId.set('')">
                  <option value="">Select</option>
                  @for (office of offices(); track office.id) { <option [value]="office.id" [selected]="office.id === officeId()">{{ office.name }}</option> }
                </select>
              </label>
              <label class="field">
                <span class="field__label">Floor</span>
                <select [value]="floorId()" (change)="floorId.set($any($event.target).value); spotId.set('')" [disabled]="!floors().length">
                  <option value="">{{ floors().length ? 'Any floor' : 'No floors' }}</option>
                  @for (floor of floors(); track floor.id) { <option [value]="floor.id" [selected]="floor.id === floorId()">{{ floor.name }}</option> }
                </select>
              </label>
              <label class="field">
                <span class="field__label">{{ to() }} <b class="iv-req">*</b></span>
                <select [value]="spotId()" (change)="spotId.set($any($event.target).value)">
                  <option value="">Select</option>
                  @for (spot of spots(); track spot.id) { <option [value]="spot.id" [selected]="spot.id === spotId()">{{ spot.name }}</option> }
                </select>
              </label>
            </div>
            @if (spot(); as s) {
              <p class="ap-hint">{{ s.occupantName ? s.occupantName + ' sits here. ' : '' }}{{ s.assets }} item{{ s.assets === 1 ? '' : 's' }} already here.</p>
            } @else if (!places().length) {
              <p class="ap-hint">Add offices, floors, desks and rooms under Locations first.</p>
            }
          }
        }
        <div class="iv-grid2">
          <label class="field">
            <span class="field__label">Condition at handover</span>
            <select [value]="condition()" (change)="condition.set($any($event.target).value)">
              @for (option of conditions; track option) { <option [value]="option" [selected]="option === condition()">{{ option }}</option> }
            </select>
          </label>
          <label class="field"><span class="field__label">Handover date</span><input type="date" [value]="on()" (change)="on.set($any($event.target).value)" /></label>
        </div>
        @if (isIt()) {
          <fieldset class="ap-fieldset">
            <legend>Handed over with</legend>
            @for (thing of accessories; track thing) {
              <label class="iv-flag"><input type="checkbox" [checked]="withThings().includes(thing)" (change)="toggleThing(thing)" /> {{ thing }}</label>
            }
          </fieldset>
        }
        <label class="field"><span class="field__label">Note</span><textarea rows="3" maxlength="500" placeholder="Anything the receiver should know" [value]="note()" (input)="note.set($any($event.target).value)"></textarea></label>
        @if (to() === 'Employee') {
          <p class="ap-hint">The employee is told and confirms receipt from My assets.</p>
        }
      } @else if (mode() === 'return') {
        <div class="field">
          <span class="field__label">What happens next</span>
          <div class="ap-choice" role="radiogroup" aria-label="What happens next">
            <label><input type="radio" name="ap-next" [checked]="next() === 'store'" (change)="next.set('store')" />Back to store<small>Ready to reassign</small></label>
            <label><input type="radio" name="ap-next" [checked]="next() === 'move'" (change)="next.set('move')" />Move<small>To someone or somewhere else</small></label>
          </div>
        </div>
        <div class="iv-grid2">
          <label class="field">
            <span class="field__label">Condition on return</span>
            <select [value]="condition()" (change)="condition.set($any($event.target).value)">
              @for (option of conditions; track option) { <option [value]="option" [selected]="option === condition()">{{ option }}</option> }
            </select>
            @if (condition() === 'Damaged') { <span class="field__hint">Damaged items go straight to repair.</span> }
          </label>
          <label class="field">
            <span class="field__label">Store</span>
            <select [value]="storeId()" (change)="storeId.set($any($event.target).value)">
              <option value="">Keep the last store</option>
              @for (store of stores(); track store.id) { <option [value]="store.id" [selected]="store.id === storeId()">{{ store.path ? store.path + ' › ' : '' }}{{ store.name }}</option> }
            </select>
          </label>
        </div>
        <label class="field"><span class="field__label">Note</span><textarea rows="3" maxlength="500" placeholder="Scratches, missing charger…" [value]="note()" (input)="note.set($any($event.target).value)"></textarea></label>
        @if (isIt()) { <p class="ap-hint">Wipe the device before it is given to someone else.</p> }
      } @else if (mode() === 'repair') {
        <div class="iv-grid2">
          <label class="field"><span class="field__label">Vendor and ticket</span><input type="text" maxlength="200" placeholder="For example: Dell warranty, case 88213" [value]="vendor()" (input)="vendor.set($any($event.target).value)" /></label>
          <label class="field"><span class="field__label">Expected back</span><input type="date" [value]="dueOn()" (change)="dueOn.set($any($event.target).value)" /></label>
        </div>
        <label class="field"><span class="field__label">Problem</span><textarea rows="3" maxlength="500" [value]="note()" (input)="note.set($any($event.target).value)"></textarea></label>
      } @else if (mode() === 'repaired') {
        <div class="iv-grid2">
          <label class="field">
            <span class="field__label">Condition</span>
            <select [value]="condition()" (change)="condition.set($any($event.target).value)">
              @for (option of conditions; track option) { <option [value]="option" [selected]="option === condition()">{{ option }}</option> }
            </select>
          </label>
          <label class="field"><span class="field__label">Repair cost (₹)</span><input type="number" min="0" [value]="cost() ?? ''" (input)="cost.set($any($event.target).value === '' ? null : +$any($event.target).value)" /></label>
        </div>
        <label class="field">
          <span class="field__label">Goes to store</span>
          <select [value]="storeId()" (change)="storeId.set($any($event.target).value)">
            <option value="">Keep the last store</option>
            @for (store of stores(); track store.id) { <option [value]="store.id" [selected]="store.id === storeId()">{{ store.name }}</option> }
          </select>
        </label>
        <label class="field"><span class="field__label">Note</span><textarea rows="3" maxlength="500" [value]="note()" (input)="note.set($any($event.target).value)"></textarea></label>
      } @else {
        <label class="field">
          <span class="field__label">{{ mode() === 'lost' ? 'What happened' : 'Why it is retired' }}</span>
          <textarea rows="4" maxlength="500" [value]="note()" (input)="note.set($any($event.target).value)"></textarea>
          <span class="field__hint">{{ mode() === 'lost' ? 'The cost can be recovered at exit if the holder is leaving.' : 'It comes off the register and its book value goes to zero.' }}</span>
        </label>
      }
    </gggs-side-panel>
  `,
})
export class AssetPanel {
  private readonly api = inject(AssetsApi);

  readonly request = model<PanelRequest | null>(null);
  readonly places = input<readonly InventoryPlaceItem[]>([]);
  readonly categories = input<readonly AssetCategoryItem[]>([]);
  readonly changed = output<AssetView | null>();

  protected readonly canManage = inject(PermissionStore).has('asset.asset.manage');
  protected readonly people = (term: string) => this.api.people(term);
  protected readonly conditions = ASSET_CONDITIONS;
  protected readonly accessories = ACCESSORIES;
  protected readonly statusLabel = STATUS_LABEL;
  protected readonly tone = STATUS_TONE;
  protected readonly moduleLabel = MODULE_SHORT;
  protected readonly holder = holderText;
  protected readonly kindLabel = holderLabel;
  protected readonly where = whereText;
  protected readonly date = shortDate;
  protected readonly money = money;

  protected readonly mode = signal<PanelMode>('detail');
  protected readonly view = signal<AssetView | null>(null);
  protected readonly candidates = signal<readonly AssetItem[]>([]);
  protected readonly clients = signal<readonly { id: string; name: string }[]>([]);
  protected readonly pickedId = signal('');
  protected readonly to = signal<AssignTarget>('Employee');
  protected readonly employee = signal<PickedPerson | null>(null);
  protected readonly officeId = signal('');
  protected readonly floorId = signal('');
  protected readonly spotId = signal('');
  protected readonly clientId = signal('');
  protected readonly site = signal('');
  protected readonly returnBy = signal('');
  protected readonly on = signal(todayIso());
  protected readonly condition = signal<AssetCondition>('Good');
  protected readonly withThings = signal<readonly string[]>([]);
  protected readonly note = signal('');
  protected readonly next = signal<'store' | 'move'>('store');
  protected readonly storeId = signal('');
  protected readonly vendor = signal('');
  protected readonly dueOn = signal('');
  protected readonly cost = signal<number | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  /** The item being worked on: the opened one, or the one picked from stock. */
  private readonly item = computed<AssetItem | null>(() => this.view()?.asset ?? this.candidates().find((row) => row.id === this.pickedId()) ?? null);
  private readonly category = computed(() => this.categories().find((row) => row.id === this.item()?.categoryId) ?? null);
  protected readonly isIt = computed(() => (this.item()?.module ?? this.category()?.module) === 'It');

  protected readonly targets = computed(() => {
    const allowed = this.category()?.assignableTo;
    return TARGETS.filter((target) => target.value !== 'Department' && (!allowed || allowed.includes(target.value)));
  });

  protected readonly offices = computed(() => childrenOf(this.places(), null).filter((place) => place.kind === 'Office'));
  protected readonly floors = computed(() => (this.officeId() ? childrenOf(this.places(), this.officeId()).filter((place) => place.kind === 'Floor') : []));
  protected readonly spots = computed(() => {
    const root = this.floorId() || this.officeId();
    const kind = this.to() === 'Desk' ? 'Desk' : 'Room';
    return root ? spotsUnder(this.places(), root, kind) : this.places().filter((place) => place.kind === kind && place.isActive);
  });
  protected readonly spot = computed(() => this.places().find((place) => place.id === this.spotId()) ?? null);
  protected readonly stores = computed(() => this.places().filter((place) => place.kind === 'Store' && place.isActive));

  protected readonly title = computed(() => {
    const item = this.view()?.asset;
    return this.mode() === 'detail' ? (item?.name ?? 'Item') : `${TITLES[this.mode()]}${item ? ' ' + item.name : ''}`;
  });
  protected readonly subtitle = computed(() => {
    const item = this.view()?.asset;
    return item ? `${item.tag} · ${item.categoryName}` : this.request()?.placeId ? (this.spot()?.path ? `${this.spot()!.path} › ${this.spot()!.name}` : '') : '';
  });
  protected readonly saveLabel = computed(() => (this.mode() === 'detail' ? '' : { assign: 'Assign', return: this.next() === 'move' ? 'Return and move' : 'Return', repair: 'Send', repaired: 'Back in store', retire: 'Retire', lost: 'Report lost', detail: '' }[this.mode()]));

  constructor() {
    effect(() => {
      const request = this.request();
      untracked(() => {
        if (request) {
          this.open(request);
        }
      });
    });
  }

  protected switchTo(mode: PanelMode): void {
    this.reset();
    this.mode.set(mode);
    if (mode === 'assign') {
      this.prepareAssign();
    }
  }

  protected setTo(target: AssignTarget): void {
    this.to.set(target);
    this.spotId.set('');
    if (target === 'Client' && !this.clients().length) {
      this.api.clients().then((clients) => this.clients.set(clients), () => undefined);
    }
  }

  protected toggleThing(thing: string): void {
    this.withThings.update((list) => (list.includes(thing) ? list.filter((one) => one !== thing) : [...list, thing]));
  }

  protected async save(): Promise<void> {
    const id = this.request()?.assetId ?? this.pickedId();
    if (!id) {
      this.error.set('Choose the item.');
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    try {
      let view: AssetView;
      switch (this.mode()) {
        case 'assign':
          view = await this.api.assignTo(id, this.assignBody());
          break;
        case 'return':
          view = await this.api.return(id, this.condition(), this.note() || null, this.storeId() || null);
          if (this.next() === 'move' && view.asset.status === 'InStock') {
            this.view.set(view);
            this.changed.emit(view);
            this.switchTo('assign');
            return;
          }

          break;
        case 'repair':
          view = await this.api.act(id, 'repair', { note: this.note() || null, vendor: this.vendor() || null, dueOn: this.dueOn() || null });
          break;
        case 'repaired':
          view = await this.api.act(id, 'repaired', { note: this.note() || null, cost: this.cost(), condition: this.condition(), storePlaceId: this.storeId() || null });
          break;
        default:
          view = await this.api.act(id, this.mode() === 'lost' ? 'lost' : 'retire', { note: this.note() || null });
      }

      this.changed.emit(view);
      this.request.set(null);
    } catch (error) {
      this.error.set(message(error, 'That did not work.'));
    } finally {
      this.busy.set(false);
    }
  }

  private open(request: PanelRequest): void {
    this.reset();
    this.view.set(null);
    this.candidates.set([]);
    this.pickedId.set('');
    this.mode.set(request.mode);
    if (request.assetId) {
      this.api.asset(request.assetId).then(
        (view) => {
          this.view.set(view);
          if (request.mode === 'assign') {
            this.prepareAssign();
          }
        },
        (error: unknown) => this.error.set(message(error, 'The item could not be loaded.')),
      );
    } else {
      this.api.assets({ status: 'InStock', categoryId: request.categoryId ?? null }).then((items) => {
        const place = this.places().find((row) => row.id === request.placeId);
        const fits = (item: AssetItem) => {
          const allowed = this.categories().find((row) => row.id === item.categoryId)?.assignableTo;
          return !place || !allowed || allowed.includes(place.kind === 'Desk' ? 'Desk' : 'Room');
        };
        this.candidates.set(items.filter(fits));
      }, () => undefined);
      this.prepareAssign();
    }
  }

  private prepareAssign(): void {
    const request = this.request();
    const place = this.places().find((row) => row.id === request?.placeId);
    if (place) {
      this.to.set(place.kind === 'Desk' ? 'Desk' : 'Room');
      this.spotId.set(place.id);
    } else if (request?.employee) {
      this.to.set('Employee');
      this.employee.set(request.employee);
    } else {
      this.to.set(this.targets()[0]?.value ?? 'Employee');
    }
  }

  private assignBody() {
    const to = this.to();
    const requestId = this.request()?.requestId ?? null;
    const base = { condition: this.condition(), note: this.note() || null, on: this.on() || null, accessories: this.withThings().join(', ') || null, requestId };
    if (to === 'Employee') {
      return { ...base, kind: 'Employee' as const, employeeId: this.employee()?.id ?? null, expectedReturnOn: this.returnBy() || null };
    }

    if (to === 'Client') {
      return { ...base, kind: 'Client' as const, clientId: this.clientId() || null, clientSite: this.site() || null, expectedReturnOn: this.returnBy() || null };
    }

    return { ...base, kind: 'Place' as const, placeId: this.spotId() || null };
  }

  private reset(): void {
    this.error.set(null);
    this.employee.set(null);
    this.officeId.set('');
    this.floorId.set('');
    this.spotId.set('');
    this.clientId.set('');
    this.site.set('');
    this.returnBy.set('');
    this.on.set(todayIso());
    this.condition.set('Good');
    this.withThings.set([]);
    this.note.set('');
    this.next.set('store');
    this.storeId.set('');
    this.vendor.set('');
    this.dueOn.set('');
    this.cost.set(null);
  }
}
