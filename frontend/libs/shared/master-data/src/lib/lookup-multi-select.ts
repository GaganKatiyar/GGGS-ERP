import { ChangeDetectionStrategy, Component, ElementRef, computed, effect, forwardRef, inject, input, signal } from '@angular/core';
import { NG_VALUE_ACCESSOR, type ControlValueAccessor } from '@angular/forms';
import type { LookupValue } from '@gggs/shared/models';
import { MasterDataApi } from './master-data';

let nextId = 0;

/**
 * Several values from one lookup list: a button showing what is picked, opening a searchable
 * checklist with "Select all". The value is the list of codes. Give `parents` to offer only the
 * children of those parent codes (sub technology stacks of the chosen stacks).
 */
@Component({
  selector: 'gggs-lookup-multi-select',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => LookupMultiSelect), multi: true }],
  host: { '(document:click)': 'outside($event)', '(keydown.escape)': 'open.set(false)' },
  template: `
    <button
      type="button"
      class="lms__btn"
      [disabled]="disabled()"
      [attr.aria-label]="ariaLabel()"
      aria-haspopup="listbox"
      [attr.aria-expanded]="open()"
      [attr.aria-controls]="popId"
      (click)="toggle()"
    >
      <span class="lms__val">
        @for (option of picked().slice(0, 3); track option.code) {
          <span class="lms__tag">{{ option.label }}</span>
        } @empty {
          <span class="lms__ph">{{ placeholder() }}</span>
        }
        @if (picked().length > 3) {
          <span class="lms__tag">+{{ picked().length - 3 }} more</span>
        }
      </span>
      <i class="pi pi-chevron-down" aria-hidden="true"></i>
    </button>
    @if (open()) {
      <div class="lms__pop" [id]="popId">
        <input type="search" class="lms__search" placeholder="Search" [attr.aria-label]="'Search ' + (ariaLabel() ?? '')" [value]="term()" (input)="term.set($any($event.target).value)" />
        @if (shown().length) {
          <label class="lms__opt lms__opt--all"><input type="checkbox" [checked]="allShownPicked()" (change)="pickAll($any($event.target).checked)" /> Select all</label>
          <div class="lms__opts" role="listbox" aria-multiselectable="true">
            @for (option of shown(); track option.code) {
              <label class="lms__opt"><input type="checkbox" [checked]="value().includes(option.code)" (change)="pick(option.code, $any($event.target).checked)" /> {{ option.label }}</label>
            }
          </div>
        } @else {
          <p class="lms__none">{{ emptyText() }}</p>
        }
      </div>
    }
  `,
  styles: `
    :host { position: relative; display: block; }
    .lms__btn { width: 100%; display: flex; align-items: center; justify-content: space-between; gap: 0.4rem; min-height: 2.3rem; padding: 0.3rem 0.75rem; font: inherit; color: inherit; text-align: start; border: 1px solid var(--gggs-color-border-strong); border-radius: var(--gggs-radius-md, 0.5rem); background: var(--gggs-color-surface); cursor: pointer; }
    .lms__btn:disabled { cursor: not-allowed; opacity: 0.6; }
    .lms__val { display: flex; flex-wrap: wrap; gap: 0.25rem; min-width: 0; }
    .lms__ph { color: var(--gggs-color-text-muted); }
    .lms__tag { max-width: 14rem; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-size: 0.75rem; padding: 0.05rem 0.4rem; border-radius: 0.35rem; border: 1px solid var(--gggs-color-border-strong); background: var(--gggs-color-surface-sunken, var(--gggs-color-surface-hover)); }
    .lms__btn .pi { font-size: 0.7rem; color: var(--gggs-color-text-muted); }
    .lms__pop { position: absolute; z-index: 20; inset-inline: 0; top: calc(100% + 0.25rem); padding: 0.4rem; border: 1px solid var(--gggs-color-border-strong); border-radius: var(--gggs-radius-md, 0.5rem); background: var(--gggs-color-surface-raised); box-shadow: 0 12px 28px rgb(16 24 40 / 18%); }
    .lms__search { width: 100%; margin-block-end: 0.3rem; }
    .lms__opts { max-height: 14rem; overflow-y: auto; }
    .lms__opt { display: flex; align-items: center; gap: 0.5rem; padding: 0.3rem 0.5rem; border-radius: 0.35rem; font-size: 0.8125rem; cursor: pointer; }
    .lms__opt:hover { background: var(--gggs-color-surface-hover); }
    .lms__opt--all { font-weight: 600; border-block-end: 1px solid var(--gggs-color-border); border-radius: 0; }
    .lms__none { margin: 0; padding: 0.5rem; font-size: 0.8125rem; color: var(--gggs-color-text-muted); }
  `,
})
export class LookupMultiSelect implements ControlValueAccessor {
  private readonly api = inject(MasterDataApi);
  private readonly host = inject(ElementRef<HTMLElement>);

  readonly list = input.required<string>();
  /** When given, only values whose parent is one of these codes are offered. */
  readonly parents = input<readonly string[] | null>(null);
  readonly placeholder = input('Select');
  readonly ariaLabel = input<string | undefined>(undefined);
  readonly emptyText = input('Nothing to choose from yet.');

  protected readonly popId = `lms-${nextId++}`;
  protected readonly options = signal<readonly LookupValue[]>([]);
  protected readonly value = signal<readonly string[]>([]);
  protected readonly disabled = signal(false);
  protected readonly open = signal(false);
  protected readonly term = signal('');

  protected readonly offered = computed(() => {
    const parents = this.parents();
    return parents ? this.options().filter((option) => !!option.parentCode && parents.includes(option.parentCode)) : this.options();
  });
  protected readonly shown = computed(() => {
    const term = this.term().trim().toLowerCase();
    return term ? this.offered().filter((option) => option.label.toLowerCase().includes(term)) : this.offered();
  });
  protected readonly picked = computed(() => {
    const byCode = new Map(this.options().map((option) => [option.code, option]));
    return this.value().map((code) => byCode.get(code) ?? ({ code, label: code } as LookupValue));
  });
  protected readonly allShownPicked = computed(() => this.shown().length > 0 && this.shown().every((option) => this.value().includes(option.code)));

  private onChange: (value: readonly string[]) => void = () => undefined;
  private onTouched: () => void = () => undefined;

  constructor() {
    effect(async () => this.options.set(await this.api.values(this.list())));

    // Codes whose parent was un-picked drop out, so a sub stack never outlives its stack.
    effect(() => {
      const parents = this.parents();
      const options = this.options();
      if (!parents || options.length === 0) {
        return;
      }

      const allowed = new Set(this.offered().map((option) => option.code));
      const kept = this.value().filter((code) => allowed.has(code));
      if (kept.length !== this.value().length) {
        this.set(kept);
      }
    });
  }

  writeValue(value: readonly string[] | null): void {
    this.value.set(value ?? []);
  }

  registerOnChange(fn: (value: readonly string[]) => void): void {
    this.onChange = fn;
  }

  registerOnTouched(fn: () => void): void {
    this.onTouched = fn;
  }

  setDisabledState(isDisabled: boolean): void {
    this.disabled.set(isDisabled);
  }

  protected toggle(): void {
    this.open.update((open) => !open);
    if (this.open()) {
      this.term.set('');
      setTimeout(() => (this.host.nativeElement as HTMLElement).querySelector<HTMLInputElement>('.lms__search')?.focus());
    } else {
      this.onTouched();
    }
  }

  protected outside(event: Event): void {
    if (this.open() && !(this.host.nativeElement as HTMLElement).contains(event.target as Node)) {
      this.open.set(false);
      this.onTouched();
    }
  }

  protected pick(code: string, on: boolean): void {
    this.set(on ? [...this.value().filter((one) => one !== code), code] : this.value().filter((one) => one !== code));
  }

  protected pickAll(on: boolean): void {
    const shown = this.shown().map((option) => option.code);
    this.set(on ? [...new Set([...this.value(), ...shown])] : this.value().filter((code) => !shown.includes(code)));
  }

  private set(value: readonly string[]): void {
    this.value.set(value);
    this.onChange(value);
  }
}
