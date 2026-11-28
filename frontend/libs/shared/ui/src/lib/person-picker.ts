import { ChangeDetectionStrategy, Component, DestroyRef, inject, input, output, signal } from '@angular/core';

let nextId = 0;

/** One match a person search returns. */
export interface PersonMatch {
  readonly id: string;
  readonly name: string;
  readonly code?: string;
  readonly designation?: string;
}

export type PersonSearch = (term: string) => Promise<readonly PersonMatch[]>;

export interface PickedPerson {
  readonly id: string;
  readonly name: string;
}

/**
 * Type-ahead search for colleagues, using whatever search the page passes in (a module's own people
 * search that its users may call). It emits the person chosen and clears itself, so it suits adding
 * to a list as well as choosing one.
 */
@Component({
  selector: 'gggs-person-picker',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pp">
      <input
        type="search"
        autocomplete="off"
        role="combobox"
        [attr.aria-controls]="listId"
        [attr.aria-expanded]="open()"
        [attr.aria-label]="label()"
        [placeholder]="placeholder()"
        [value]="text()"
        (input)="find($any($event.target).value)"
        (keydown)="keydown($event)"
        (blur)="close()"
      />
      @if (open() && results().length) {
        <ul class="pp__list" role="listbox" [id]="listId">
          @for (person of results(); track person.id; let index = $index) {
            <li role="option" [attr.aria-selected]="index === active()" [class.pp__active]="index === active()" (mousedown)="pick(person); $event.preventDefault()">
              <b>{{ person.name }}</b>
              <span>{{ person.code ?? '' }}{{ person.designation ? ' · ' + person.designation : '' }}</span>
            </li>
          }
        </ul>
      } @else if (open() && text().trim().length >= 2 && !searching()) {
        <p class="pp__none">Nobody matches.</p>
      }
    </div>
  `,
  styles: `
    :host { display: block; }
    .pp { position: relative; }
    .pp input { width: 100%; }
    .pp__list, .pp__none {
      position: absolute;
      z-index: 20;
      inset-inline: 0;
      top: calc(100% + 4px);
      margin: 0;
      padding: 0.25rem;
      list-style: none;
      border: 1px solid var(--gggs-color-border);
      border-radius: var(--gggs-radius-md, 0.5rem);
      background: var(--gggs-color-surface-raised);
      box-shadow: var(--gggs-shadow-3);
      max-height: 16rem;
      overflow-y: auto;
    }
    .pp__none { padding: 0.6rem; font-size: 0.8125rem; color: var(--gggs-color-text-muted); }
    li { display: grid; padding: 0.45rem 0.6rem; border-radius: 0.4rem; cursor: pointer; }
    li span { font-size: 0.75rem; color: var(--gggs-color-text-muted); }
    li:hover, .pp__active { background: var(--gggs-color-surface-hover); }
  `,
})
export class PersonPicker {
  readonly search = input.required<PersonSearch>();
  readonly placeholder = input('Search by name or code');
  readonly label = input('Search people');
  readonly picked = output<PickedPerson>();

  protected readonly listId = 'people-' + nextId++;
  protected readonly text = signal('');
  protected readonly results = signal<readonly PersonMatch[]>([]);
  protected readonly open = signal(false);
  protected readonly searching = signal(false);
  protected readonly active = signal(-1);
  private timer: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    inject(DestroyRef).onDestroy(() => clearTimeout(this.timer));
  }

  protected find(value: string): void {
    this.text.set(value);
    clearTimeout(this.timer);
    if (value.trim().length < 2) {
      this.results.set([]);
      this.open.set(false);
      return;
    }

    this.searching.set(true);
    this.timer = setTimeout(async () => {
      try {
        this.results.set(await this.search()(value.trim()));
      } catch {
        this.results.set([]);
      }

      this.searching.set(false);
      this.active.set(-1);
      this.open.set(true);
    }, 250);
  }

  protected keydown(event: KeyboardEvent): void {
    const count = this.results().length;
    if (!this.open() || !count) {
      return;
    }

    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      this.active.set((this.active() + (event.key === 'ArrowDown' ? 1 : -1) + count) % count);
      event.preventDefault();
    } else if (event.key === 'Enter' && this.active() >= 0) {
      this.pick(this.results()[this.active()]!);
      event.preventDefault();
    } else if (event.key === 'Escape') {
      this.open.set(false);
    }
  }

  protected pick(person: { id: string; name: string }): void {
    this.picked.emit({ id: person.id, name: person.name });
    this.text.set('');
    this.results.set([]);
    this.open.set(false);
  }

  protected close(): void {
    setTimeout(() => this.open.set(false), 150);
  }
}
