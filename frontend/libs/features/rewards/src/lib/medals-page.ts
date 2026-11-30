import { ChangeDetectionStrategy, Component, ViewEncapsulation, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { EmployeeSelect } from '@gggs/shared/employee-reference';
import { RewardsApi } from '@gggs/shared/experience';
import type { RecognitionItem, RecognitionKind, RecognitionLook, RecognitionTypeInput, RecognitionTypeItem } from '@gggs/shared/models';
import { MEDAL_EMBLEMS, MEDAL_TIERS, TROPHY_METALS, TROPHY_STYLES } from '@gggs/shared/models';
import { FormDialog, StatusBadge } from '@gggs/shared/ui';
import { DEFAULT_LOOK, RewardArt, medalSvg, trophySvg } from './art/reward-art';
import { burst } from './art/confetti';
import { EMBLEM_LABEL, METAL_LABEL, PERIOD_LABEL, TIER_LABEL, TROPHY_LABEL, errorText, tierClass } from './rewards-shared';

const NEW_MEDAL: RecognitionTypeInput = { code: '', name: '', description: null, kind: 'Peer', points: 100, requiresApproval: false, cashAmount: null, isActive: true, look: DEFAULT_LOOK };
const NEW_AWARD: RecognitionTypeInput = { ...NEW_MEDAL, kind: 'Award', points: 3000, look: { ...DEFAULT_LOOK, tier: 'Gold', period: 'Annual' } };

const typeArt = (kind: RecognitionKind, look: RecognitionLook, small = false) =>
  kind === 'Award' ? trophySvg({ style: look.trophy, metal: look.metal, plate: String(new Date().getFullYear()) }) : medalSvg({ tier: look.tier, emblem: look.emblem, ribbon: !small, shine: false });

/**
 * The medals people give (each a tier and an emblem) and the awards the programme team presents
 * (each a trophy), plus presenting awards: Annual Day winners and the Star of the Quarter.
 */
@Component({
  selector: 'gggs-rewards-medals-page',
  imports: [FormsModule, EmployeeSelect, FormDialog, StatusBadge, RewardArt],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/sr-base.css', './styles/sr-parts.css', './styles/sr-admin.css'],
  template: `
    <div class="sr">
      <div class="sr-head">
        <div>
          <span class="sr-eyebrow"><i></i>Programme team</span>
          <h2>Medals & awards</h2>
          <p>Each recognition type is a medal with a tier and an emblem. Awards are trophies the programme team presents once a quarter or at Annual Day.</p>
        </div>
        <div class="sr-acts">
          <button type="button" class="sr-btn sr-btn--ghost" (click)="edit(null, 'Award')">New award</button>
          <button type="button" class="sr-btn sr-btn--red" (click)="edit(null, 'Peer')">New medal</button>
        </div>
      </div>
      @if (notice()) {
        <p class="alert alert--success" role="status">{{ notice() }}</p>
      }
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }

      <section class="sr-annual">
        <span [gggsRewardArt]="annualArt"></span>
        <div>
          <h3>Present awards · {{ year }}</h3>
          <p>{{ presentedThisYear().length }} of {{ awards().length }} awards presented this year. Winners go on the Wall of Fame at once and each unboxes their trophy.</p>
        </div>
        <button type="button" class="sr-btn sr-btn--gold" [disabled]="!activeAwards().length" (click)="openPresent()">Choose winners</button>
      </section>

      <section class="sr-card">
        <div class="sr-panel sr-panel-head" style="margin: 0; padding-bottom: 0"><div><h3>Star medals</h3><p>Shown on the Wall of Fame and in every cabinet.</p></div></div>
        <div class="sr-table">
          <table>
            <thead><tr><th scope="col">Medal</th><th scope="col">Tier and emblem</th><th scope="col">Given by</th><th scope="col" class="sr-num">Points</th><th scope="col" class="sr-num">Cash</th><th scope="col">Approval</th><th scope="col">Status</th><th scope="col"><span class="sr-only">Edit</span></th></tr></thead>
            <tbody>
              @for (row of medals(); track row.type.id) {
                <tr>
                  <td><span class="sr-cellp"><span [gggsRewardArt]="row.art"></span><span><b>{{ row.type.name }}</b><span>{{ row.type.description ?? '' }}</span></span></span></td>
                  <td>{{ row.look }}</td>
                  <td>{{ row.type.kind === 'Peer' ? 'Any colleague' : 'Their manager' }}</td>
                  <td class="sr-num">{{ row.type.points }}</td>
                  <td class="sr-num">{{ row.type.cashAmount ?? '-' }}</td>
                  <td>{{ row.type.requiresApproval ? 'Approver decides' : 'Instant' }}</td>
                  <td><gggs-status-badge [status]="row.type.isActive ? 'Active' : 'Inactive'" /></td>
                  <td><button type="button" class="sr-link" (click)="edit(row.type, row.type.kind)">Edit</button></td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      </section>

      <div class="sr-panel-head" style="margin-top: 28px"><div><h3>Awards</h3><p>Trophies, presented by the programme team from the company budget.</p></div></div>
      <div class="sr-awards">
        @for (row of awards(); track row.type.id) {
          <button type="button" class="sr-award" (click)="edit(row.type, 'Award')">
            <span [gggsRewardArt]="row.art"></span>
            <span><b>{{ row.type.name }}</b><span>{{ row.period }} · {{ row.type.points }} points{{ row.type.cashAmount ? ' + ' + row.type.cashAmount + ' cash' : '' }}</span><span>{{ row.winner ? 'This year: ' + row.winner : row.type.isActive ? 'Not presented this year' : 'Inactive' }}</span></span>
          </button>
        }
      </div>
    </div>

    <gggs-form-dialog [(visible)]="editOpen" [title]="(editing() ? 'Edit ' : 'New ') + (form().kind === 'Award' ? 'award' : 'medal')" description="What people see on the wall, in their cabinet and when they unbox it." size="lg" [busy]="busy()" [error]="formError()" [saveDisabled]="!form().code.trim() || !form().name.trim()" (save)="save()">
      <div class="sr sr-editor">
        <div class="stack">
          <div class="form-grid">
            <label class="field"><span class="field__label">Name</span><input type="text" maxlength="100" [value]="form().name" (input)="patch({ name: $any($event.target).value })" /></label>
            <label class="field"><span class="field__label">Code</span><input type="text" maxlength="30" [value]="form().code" (input)="patch({ code: $any($event.target).value.toUpperCase() })" /></label>
            <label class="field">
              <span class="field__label">Given by</span>
              <select [value]="form().kind" (change)="patch({ kind: $any($event.target).value })">
                <option value="Peer">Any colleague (monthly allowance)</option>
                <option value="Manager">Their manager (department budget)</option>
                <option value="Award">The programme team (award)</option>
              </select>
            </label>
            <label class="field"><span class="field__label">Points</span><input type="number" min="0" [value]="form().points" (input)="patch({ points: +$any($event.target).value })" /></label>
          </div>
          @if (form().kind === 'Award') {
            <div class="field"><span class="field__label">Trophy</span><div class="sr-swatches">@for (style of trophyStyles; track style.key) {<button type="button" class="sr-swatch" [class.sr-swatch--on]="form().look.trophy === style.key" [attr.aria-pressed]="form().look.trophy === style.key" (click)="look({ trophy: style.key })"><span [gggsRewardArt]="style.art"></span>{{ style.label }}</button>}</div></div>
            <div class="field"><span class="field__label">Metal</span><div class="sr-swatches">@for (metal of metals; track metal) {<button type="button" class="sr-swatch" [class.sr-swatch--on]="form().look.metal === metal" [attr.aria-pressed]="form().look.metal === metal" (click)="look({ metal: metal })">{{ metalLabel[metal] }}</button>}</div></div>
            <label class="field">
              <span class="field__label">Presented</span>
              <select [value]="form().look.period" (change)="look({ period: $any($event.target).value })">
                <option value="Annual">At Annual Day</option>
                <option value="Quarterly">Every quarter</option>
                <option value="Anytime">Any time</option>
              </select>
            </label>
          } @else {
            <div class="field"><span class="field__label">Tier</span><div class="sr-swatches">@for (tier of tierSwatches(); track tier.key) {<button type="button" class="sr-swatch" [class.sr-swatch--on]="form().look.tier === tier.key" [attr.aria-pressed]="form().look.tier === tier.key" (click)="look({ tier: tier.key })"><span [gggsRewardArt]="tier.art"></span>{{ tier.label }}</button>}</div></div>
            <div class="field"><span class="field__label">Emblem</span><div class="sr-swatches">@for (emblem of emblemSwatches(); track emblem.key) {<button type="button" class="sr-swatch" [class.sr-swatch--on]="form().look.emblem === emblem.key" [attr.aria-pressed]="form().look.emblem === emblem.key" (click)="look({ emblem: emblem.key })"><span [gggsRewardArt]="emblem.art"></span>{{ emblem.label }}</button>}</div></div>
          }
          <div class="form-grid">
            <label class="field"><span class="field__label">Cash through payroll</span><input type="number" min="0" [disabled]="form().kind === 'Peer'" [value]="form().cashAmount ?? ''" (input)="patch({ cashAmount: $any($event.target).value === '' ? null : +$any($event.target).value })" /><span class="field__hint">{{ form().kind === 'Peer' ? 'Peer medals carry points only' : 'Paid once approved' }}</span></label>
            <label class="field"><span class="field__label">How to earn it</span><input type="text" maxlength="500" [value]="form().description ?? ''" (input)="patch({ description: $any($event.target).value || null })" /></label>
          </div>
          <div style="display: flex; gap: 20px; flex-wrap: wrap">
            <label class="sr-check"><input type="checkbox" [checked]="form().requiresApproval" (change)="patch({ requiresApproval: $any($event.target).checked })" /> An approver decides before it is given</label>
            <label class="sr-check"><input type="checkbox" [checked]="form().isActive" (change)="patch({ isActive: $any($event.target).checked })" /> Active</label>
          </div>
        </div>
        <div class="sr-editor__pv {{ previewClass() }}">
          <span [gggsRewardArt]="previewArt()"></span>
          <b>{{ form().name || (form().kind === 'Award' ? 'New award' : 'New medal') }}</b>
          <span class="sr-role" style="color: #5a5055">{{ previewLabel() }}</span>
        </div>
      </div>
    </gggs-form-dialog>

    <gggs-form-dialog [(visible)]="presentOpen" [title]="'Present awards · ' + year" description="Choose a winner and say why for each award you present now. Leave the others empty." size="lg" saveLabel="Announce winners" [busy]="busy()" [error]="formError()" [saveDisabled]="!winnerCount()" (save)="present()">
      <div class="stack sr">
        @for (row of presentRows(); track row.type.id) {
          <div class="sr-card" style="display: grid; grid-template-columns: 52px minmax(0, 1fr); gap: 14px; padding: 12px; box-shadow: none">
            <span [gggsRewardArt]="row.art" style="width: 48px"></span>
            <div class="form-grid">
              <label class="field"><span class="field__label">{{ row.type.name }}</span><gggs-employee-select [ngModel]="winners()[row.type.id]?.employeeId ?? null" (ngModelChange)="setWinner(row.type.id, { employeeId: $event })" /></label>
              <label class="field"><span class="field__label">Why they win</span><input type="text" maxlength="1000" [value]="winners()[row.type.id]?.message ?? ''" (input)="setWinner(row.type.id, { message: $any($event.target).value })" /></label>
            </div>
          </div>
        }
      </div>
    </gggs-form-dialog>
  `,
})
export class RewardsMedalsPage {
  private readonly api = inject(RewardsApi);

  protected readonly year = new Date().getFullYear();
  protected readonly annualArt = trophySvg({ style: 'Cup', metal: 'Gold', plate: String(new Date().getFullYear()) });
  protected readonly metals = TROPHY_METALS;
  protected readonly metalLabel = METAL_LABEL;
  protected readonly trophyStyles = TROPHY_STYLES.map((key) => ({ key, label: TROPHY_LABEL[key], art: trophySvg({ style: key, metal: 'Gold', plate: '' }) }));

  private readonly types = signal<readonly RecognitionTypeItem[]>([]);
  private readonly presented = signal<readonly RecognitionItem[]>([]);
  protected readonly notice = signal<string | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly formError = signal<string | null>(null);
  protected readonly editOpen = signal(false);
  protected readonly editing = signal<RecognitionTypeItem | null>(null);
  protected readonly form = signal<RecognitionTypeInput>(NEW_MEDAL);
  protected readonly presentOpen = signal(false);
  protected readonly winners = signal<Readonly<Record<string, { readonly employeeId: string | null; readonly message: string }>>>({});

  protected readonly medals = computed(() =>
    this.types()
      .filter((type) => type.kind !== 'Award')
      .map((type) => ({ type, art: typeArt(type.kind, type.look, true), look: `${TIER_LABEL[type.look.tier]} · ${EMBLEM_LABEL[type.look.emblem]}` })),
  );
  protected readonly presentedThisYear = computed(() => this.presented().filter((item) => item.givenOn.startsWith(String(this.year))));
  protected readonly awards = computed(() =>
    this.types()
      .filter((type) => type.kind === 'Award')
      .map((type) => ({ type, art: typeArt('Award', type.look), period: PERIOD_LABEL[type.look.period], winner: this.presentedThisYear().filter((item) => item.typeId === type.id).map((item) => item.recipientName).join(', ') })),
  );
  protected readonly activeAwards = computed(() => this.awards().filter((row) => row.type.isActive));
  protected readonly presentRows = computed(() => this.activeAwards().map((row) => ({ type: row.type, art: row.art })));
  protected readonly winnerCount = computed(() => Object.values(this.winners()).filter((winner) => winner.employeeId && winner.message.trim()).length);

  protected readonly tierSwatches = computed(() => MEDAL_TIERS.map((key) => ({ key, label: TIER_LABEL[key], art: medalSvg({ tier: key, emblem: this.form().look.emblem, ribbon: false, mini: true, shine: false }) })));
  protected readonly emblemSwatches = computed(() => MEDAL_EMBLEMS.map((key) => ({ key, label: EMBLEM_LABEL[key], art: medalSvg({ tier: this.form().look.tier, emblem: key, ribbon: false, mini: true, shine: false }) })));
  protected readonly previewArt = computed(() => typeArt(this.form().kind, this.form().look));
  protected readonly previewClass = computed(() => (this.form().kind === 'Award' ? 'sr-metal-' + this.form().look.metal.toLowerCase() : tierClass(this.form())));
  protected readonly previewLabel = computed(() => {
    const { kind, look } = this.form();
    return kind === 'Award' ? `${METAL_LABEL[look.metal]} ${TROPHY_LABEL[look.trophy].toLowerCase()} · ${PERIOD_LABEL[look.period]}` : `${TIER_LABEL[look.tier]} · ${EMBLEM_LABEL[look.emblem]}`;
  });

  constructor() {
    this.refresh();
  }

  protected edit(type: RecognitionTypeItem | null, kind: RecognitionKind): void {
    this.editing.set(type);
    this.form.set(
      type
        ? { code: type.code, name: type.name, description: type.description ?? null, kind: type.kind, points: type.points, requiresApproval: type.requiresApproval, cashAmount: type.cashAmount ?? null, isActive: type.isActive, look: type.look }
        : kind === 'Award' ? NEW_AWARD : NEW_MEDAL,
    );
    this.formError.set(null);
    this.editOpen.set(true);
  }

  protected patch(change: Partial<RecognitionTypeInput>): void {
    this.form.update((form) => {
      const next = { ...form, ...change };
      if (change.name !== undefined && !this.editing()) {
        next.code = change.name.toUpperCase().replace(/[^A-Z0-9]+/g, '_').replace(/^_|_$/g, '').slice(0, 30);
      }
      return change.kind === 'Peer' ? { ...next, cashAmount: null } : next;
    });
  }

  protected look(change: Partial<RecognitionLook>): void {
    this.form.update((form) => ({ ...form, look: { ...form.look, ...change } }));
  }

  protected async save(): Promise<void> {
    this.busy.set(true);
    this.formError.set(null);
    try {
      this.types.set(await this.api.saveType(this.editing()?.id ?? null, this.form()));
      this.editOpen.set(false);
      this.notice.set(`${this.form().name} saved. It shows in Give a star, on the wall and in every cabinet.`);
    } catch (error) {
      this.formError.set(errorText(error, 'It could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected openPresent(): void {
    this.winners.set({});
    this.formError.set(null);
    this.presentOpen.set(true);
  }

  protected setWinner(typeId: string, change: Partial<{ employeeId: string | null; message: string }>): void {
    this.winners.update((all) => {
      const current = all[typeId] ?? { employeeId: null, message: '' };
      return { ...all, [typeId]: { ...current, ...change } };
    });
  }

  protected async present(): Promise<void> {
    const list = Object.entries(this.winners())
      .filter(([, winner]) => winner.employeeId && winner.message.trim())
      .map(([typeId, winner]) => ({ typeId, employeeId: winner.employeeId as string, message: winner.message.trim() }));
    this.busy.set(true);
    this.formError.set(null);
    try {
      const presented = await this.api.announce(list);
      this.presentOpen.set(false);
      this.notice.set(`${presented.length} ${presented.length === 1 ? 'winner is' : 'winners are'} on the Wall of Fame.`);
      burst(innerWidth / 2, innerHeight / 3, 200, 1.3);
      this.refresh();
    } catch (error) {
      this.formError.set(errorText(error, 'The winners could not be announced.'));
    } finally {
      this.busy.set(false);
    }
  }

  private refresh(): void {
    this.api.types().then((types) => this.types.set(types), (error: unknown) => this.error.set(errorText(error, 'The medals could not be loaded.')));
    this.api.wall(this.year).then((wall) => this.presented.set(wall.year === this.year ? wall.awards : []), () => undefined);
  }
}
