import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, afterNextRender, computed, effect, inject, input, model, signal, viewChild } from '@angular/core';
import { ChartModule } from 'primeng/chart';
import { SkeletonModule } from 'primeng/skeleton';
import { dateTime } from './dates';

export interface TimelineEntry {
  readonly date: string;
  readonly title: string;
  readonly description?: string;
  readonly tone?: 'neutral' | 'primary' | 'success' | 'warning' | 'danger';
}

/** A vertical list of dated events - employment history, approvals, audit trails. Newest first is the caller's choice. */
@Component({
  selector: 'gggs-timeline',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <ol class="timeline">
      @for (entry of entries(); track $index) {
        <li class="timeline__item" [attr.data-tone]="entry.tone ?? 'neutral'">
          <span class="timeline__dot" aria-hidden="true"></span>
          <div>
            <p class="timeline__title">{{ entry.title }}</p>
            <p class="timeline__date">{{ when(entry.date) }}</p>
            @if (entry.description) {
              <p class="timeline__description">{{ entry.description }}</p>
            }
          </div>
        </li>
      }
    </ol>
  `,
  styles: `
    .timeline {
      position: relative;
      margin: 0;
      padding: 0 0 0 var(--gggs-space-6);
      list-style: none;
      border-inline-start: 2px solid var(--gggs-color-border);
    }

    .timeline__item {
      position: relative;
      padding-block-end: var(--gggs-space-5);
    }

    .timeline__dot {
      position: absolute;
      inset-inline-start: calc(-1 * var(--gggs-space-6) - 7px);
      top: 0.25rem;
      width: 12px;
      height: 12px;
      border: 2px solid var(--gggs-color-surface-raised);
      border-radius: 50%;
      background: var(--gggs-color-text-muted);
    }

    [data-tone='primary'] .timeline__dot {
      background: var(--gggs-color-primary);
    }

    [data-tone='success'] .timeline__dot {
      background: var(--gggs-color-success);
    }

    [data-tone='warning'] .timeline__dot {
      background: var(--gggs-color-warning-strong);
    }

    [data-tone='danger'] .timeline__dot {
      background: var(--gggs-color-danger);
    }

    .timeline__title {
      margin: 0;
      font-weight: var(--gggs-font-weight-semibold);
    }

    .timeline__date,
    .timeline__description {
      margin: var(--gggs-space-1) 0 0;
      color: var(--gggs-color-text-muted);
      font-size: var(--gggs-font-size-sm);
    }
  `,
})
export class Timeline {
  /** Timestamps read as a local date and time, plain dates as a date; anything else as given. */
  protected when(value: string): string {
    return dateTime(value);
  }

  readonly entries = input.required<readonly TimelineEntry[]>();
}

/** Placeholder lines while something loads, so the page keeps its shape instead of jumping. */
@Component({
  selector: 'gggs-skeleton',
  imports: [SkeletonModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="skeleton" role="status" aria-label="Loading">
      @for (line of lineArray(); track $index) {
        <p-skeleton [width]="$last ? '60%' : '100%'" [height]="height()" />
      }
    </div>
  `,
  styles: `
    .skeleton {
      display: flex;
      flex-direction: column;
      gap: var(--gggs-space-2);
    }
  `,
})
export class Skeleton {
  readonly lines = input(3);
  readonly height = input('1rem');
  protected readonly lineArray = computed(() => Array.from({ length: this.lines() }));
}

export type ChartKind = 'bar' | 'line' | 'doughnut' | 'pie';

export interface ChartSeries {
  readonly label: string;
  readonly values: readonly number[];
}

interface ChartContext {
  readonly chart: { readonly ctx: CanvasRenderingContext2D; readonly chartArea?: { readonly top: number; readonly bottom: number } };
}

/** A fill that fades a series' colour from the top of the plot to nothing at its floor. */
function fadeToFloor(colour: string): (context: ChartContext) => CanvasGradient | string {
  return ({ chart }) => {
    // The plot area is unknown until the first layout; a flat tint stands in for that one frame.
    if (!chart.chartArea) {
      return withAlpha(colour, 0.12);
    }

    const gradient = chart.ctx.createLinearGradient(0, chart.chartArea.top, 0, chart.chartArea.bottom);
    gradient.addColorStop(0, withAlpha(colour, 0.26));
    gradient.addColorStop(1, withAlpha(colour, 0));
    return gradient;
  };
}

/** A #rrggbb token with transparency; other colour syntaxes are returned as they are. */
function withAlpha(colour: string, alpha: number): string {
  const hex = /^#([0-9a-f]{6})$/i.exec(colour)?.[1];
  if (!hex) {
    return colour;
  }

  const value = parseInt(hex, 16);
  return `rgba(${value >> 16}, ${(value >> 8) & 255}, ${value & 255}, ${alpha})`;
}

/**
 * A chart from labels and series - the caller never builds Chart.js configuration. Colours come
 * from the design tokens so charts follow the theme, including dark mode.
 */
@Component({
  selector: 'gggs-chart',
  imports: [ChartModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <figure class="chart" [attr.aria-label]="title()">
      @if (title()) {
        <figcaption class="chart__title">{{ title() }}</figcaption>
      }
      <p-chart [type]="kind()" [data]="data()" [options]="options()" [height]="height()" [ariaLabel]="title() || 'Chart'" />
    </figure>
  `,
  styles: `
    .chart {
      margin: 0;
    }

    .chart__title {
      margin-block-end: var(--gggs-space-2);
      font-weight: var(--gggs-font-weight-semibold);
    }
  `,
})
export class Chart {
  readonly kind = input<ChartKind>('bar');
  readonly title = input('');
  readonly labels = input.required<readonly string[]>();
  readonly series = input.required<readonly ChartSeries[]>();
  readonly height = input('16rem');

  /** Used when the tokens cannot be read (tests, server rendering). */
  private static readonly fallback = ['#d81324', '#16202b', '#f59e0b', '#15803d', '#ff5a63', '#55677a', '#dc2626', '#65a30d'];

  /** Charts draw in rather than appear, unless the user asked for less motion. */
  private readonly animate = typeof window === 'undefined' || typeof window.matchMedia !== 'function' || !window.matchMedia('(prefers-reduced-motion: reduce)').matches;

  /** Bumped when the theme class on <html> changes, so colours are read again. */
  private readonly theme = signal(0);

  constructor() {
    if (typeof MutationObserver !== 'undefined' && typeof document !== 'undefined') {
      const observer = new MutationObserver(() => this.theme.update((tick) => tick + 1));
      observer.observe(document.documentElement, { attributes: true, attributeFilter: ['class'] });
      inject(DestroyRef).onDestroy(() => observer.disconnect());
    }
  }

  /** The categorical palette and axis colours, from the design tokens (a canvas cannot read CSS variables). */
  private readonly colours = computed(() => {
    this.theme();
    const style = typeof document === 'undefined' ? null : getComputedStyle(document.documentElement);
    const token = (name: string, fallback: string) => style?.getPropertyValue(name).trim() || fallback;
    return {
      palette: Chart.fallback.map((colour, index) => token(`--gggs-cat-${index + 1}`, colour)),
      text: token('--gggs-color-text-muted', '#55677a'),
      strong: token('--gggs-color-text', '#1b2733'),
      grid: token('--gggs-color-border', '#dde3e9'),
      surface: token('--gggs-color-surface-raised', '#ffffff'),
      font: token('--gggs-font-family', 'system-ui, sans-serif'),
    };
  });

  protected readonly data = computed(() => {
    const kind = this.kind();
    const circular = kind === 'doughnut' || kind === 'pie';
    const { palette, surface } = this.colours();
    // One line gets a soft fill fading to the floor; several stay unfilled so none hides another.
    const filled = kind === 'line' && this.series().length === 1;
    return {
      labels: [...this.labels()],
      datasets: this.series().map((series, index) => {
        const colour = palette[index % palette.length];
        return {
          label: series.label,
          data: [...series.values],
          backgroundColor: circular ? palette : filled ? fadeToFloor(colour) : colour,
          borderColor: circular ? surface : colour,
          borderWidth: circular ? 2 : kind === 'line' ? 2 : 0,
          borderRadius: kind === 'bar' ? 6 : undefined,
          hoverOffset: circular ? 6 : undefined,
          fill: filled ? 'origin' : false,
          pointRadius: kind === 'line' ? (series.values.length > 12 ? 0 : 2.5) : undefined,
          pointHoverRadius: kind === 'line' ? 5 : undefined,
          pointBackgroundColor: kind === 'line' ? surface : undefined,
          pointBorderWidth: kind === 'line' ? 2 : undefined,
          maxBarThickness: 56,
          tension: 0.35,
        };
      }),
    };
  });

  protected readonly options = computed(() => {
    const { text, strong, grid, surface, font } = this.colours();
    const kind = this.kind();
    const circular = kind === 'doughnut' || kind === 'pie';
    const nonNegative = this.series().every((series) => series.values.every((value) => value >= 0));
    const axis = { ticks: { color: text, font: { family: font, size: 11 } }, grid: { color: grid }, border: { display: false, dash: [3, 4] } };
    return {
      maintainAspectRatio: false,
      font: { family: font },
      animation: this.animate ? { duration: 450, easing: 'easeOutQuart' } : false,
      // Hovering anywhere over a column shows every series' value there, not only the nearest point.
      interaction: circular ? undefined : { mode: 'index', intersect: false },
      cutout: kind === 'doughnut' ? '66%' : undefined,
      plugins: {
        legend: { display: this.series().length > 1 || circular, labels: { color: text, font: { family: font }, usePointStyle: true, pointStyle: 'circle', boxWidth: 8, boxHeight: 8, padding: 14 } },
        tooltip: {
          backgroundColor: surface,
          borderColor: grid,
          borderWidth: 1,
          titleColor: strong,
          bodyColor: text,
          padding: 10,
          cornerRadius: 8,
          boxPadding: 4,
          usePointStyle: true,
          titleFont: { family: font, weight: '600' },
          bodyFont: { family: font },
        },
      },
      // Counts and money never go negative: start the axis at zero so an all-zero series is a flat
      // line on the floor rather than floating in the middle of a -1..1 scale.
      scales: circular ? undefined : { x: { ...axis, ticks: { ...axis.ticks, autoSkip: true, maxRotation: 0 }, grid: { display: false } }, y: nonNegative ? { ...axis, min: 0, suggestedMax: 1, grace: '10%' } : { ...axis, grace: '10%' } },
    };
  });
}

export interface TabItem {
  readonly key: string;
  readonly label: string;
  /** Shown but not selectable - e.g. a module that has not shipped yet. */
  readonly disabled?: boolean;
  /** Short note next to the label, such as a milestone or a count. */
  readonly note?: string;
}

/**
 * A row of tabs. The content is the page's: it switches on the selected key. Keyboard support
 * follows the ARIA tabs pattern (arrow keys move between enabled tabs). Anything marked `tabsEnd`
 * (the page's own buttons) sits at the right-hand end of the tab row.
 */
@Component({
  selector: 'gggs-tabs',
  changeDetection: ChangeDetectionStrategy.OnPush,
  // A block that never outgrows its container: extra tabs scroll inside the bar.
  host: { style: 'display: block; min-width: 0; max-width: 100%' },
  template: `
    <div class="tabs-row">
    <div class="tabs-wrap">
      @if (canLeft()) {
        <button type="button" class="tabs__more tabs__more--left" tabindex="-1" aria-label="Show earlier tabs" (click)="page(-1)">
          <i class="pi pi-chevron-left" aria-hidden="true"></i>
        </button>
      }
      <div #bar class="tabs" role="tablist" (scroll)="measure()" (wheel)="onWheel($event)">
        @for (tab of tabs(); track tab.key) {
          <button
            type="button"
            role="tab"
            class="tabs__tab"
            [class.tabs__tab--active]="tab.key === selected()"
            [attr.aria-selected]="tab.key === selected()"
            [attr.tabindex]="tab.key === selected() ? 0 : -1"
            [attr.data-key]="tab.key"
            [disabled]="tab.disabled"
            (click)="selected.set(tab.key)"
            (keydown)="onKey($event)"
          >
            {{ tab.label }}
            @if (tab.note) {
              <span class="tabs__note">{{ tab.note }}</span>
            }
          </button>
        }
      </div>
      @if (canRight()) {
        <button type="button" class="tabs__more tabs__more--right" tabindex="-1" aria-label="Show more tabs" (click)="page(1)">
          <i class="pi pi-chevron-right" aria-hidden="true"></i>
        </button>
      }
    </div>
    <div class="tabs__end"><ng-content select="[tabsEnd]" /></div>
    </div>
  `,
  styles: `
    .tabs-row {
      display: flex;
      flex-wrap: wrap;
      align-items: flex-start;
    }

    .tabs-wrap {
      position: relative;
      flex: 1 1 16rem;
      min-width: 0;
    }

    /* The page's buttons, on the tab row's own bottom line so the line runs under them too. */
    .tabs__end {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      align-self: stretch;
      justify-content: flex-end;
      gap: var(--gggs-space-2);
      margin-block-end: var(--gggs-space-4);
      padding-inline-start: var(--gggs-space-3);
      padding-block-end: var(--gggs-space-1);
      border-block-end: 1px solid var(--gggs-color-border);
    }

    .tabs__end:empty {
      display: none;
    }

    /* Shown only while tabs are hidden on that side: a mouse has no other way to reach them. */
    .tabs__more {
      position: absolute;
      inset-block: 0 1px;
      z-index: 1;
      display: inline-flex;
      align-items: center;
      justify-content: center;
      width: 2.25rem;
      border: 0;
      color: var(--gggs-color-text);
      cursor: pointer;
    }

    .tabs__more--left {
      inset-inline-start: 0;
      background: linear-gradient(to right, var(--gggs-color-surface) 60%, transparent);
    }

    .tabs__more--right {
      inset-inline-end: 0;
      background: linear-gradient(to left, var(--gggs-color-surface) 60%, transparent);
    }

    .tabs__more:hover {
      color: var(--gggs-color-primary);
    }

    .tabs {
      display: flex;
      gap: var(--gggs-space-1);
      max-width: 100%;
      overflow-x: auto;
      scrollbar-width: none;
      border-block-end: 1px solid var(--gggs-color-border);
      margin-block-end: var(--gggs-space-4);
    }

    .tabs__tab {
      display: inline-flex;
      align-items: center;
      gap: var(--gggs-space-1);
      margin-block-end: -1px;
      padding: var(--gggs-space-3) var(--gggs-space-3) calc(var(--gggs-space-3) - 1px);
      border: 0;
      border-block-end: 2px solid transparent;
      background: transparent;
      color: var(--gggs-color-text-muted);
      font: inherit;
      font-weight: var(--gggs-font-weight-medium);
      white-space: nowrap;
      cursor: pointer;
      transition: color var(--gggs-transition-fast), border-color var(--gggs-transition-fast);
    }

    .tabs__tab:hover:not(:disabled) {
      color: var(--gggs-color-text);
      border-block-end-color: var(--gggs-color-border-strong);
    }

    .tabs__tab:focus-visible {
      outline: none;
      box-shadow: inset var(--gggs-focus-ring);
      border-radius: var(--gggs-radius-sm) var(--gggs-radius-sm) 0 0;
    }

    .tabs__tab--active,
    .tabs__tab--active:hover:not(:disabled) {
      border-block-end-color: var(--gggs-color-primary);
      color: var(--gggs-color-primary);
    }

    .tabs__tab:disabled {
      cursor: not-allowed;
      opacity: 0.55;
    }

    .tabs__note {
      padding: 0 0.4rem;
      border-radius: var(--gggs-radius-pill);
      background: var(--gggs-color-surface-sunken);
      color: var(--gggs-color-text-muted);
      font-size: var(--gggs-font-size-xs);
    }
  `,
})
export class Tabs {
  readonly tabs = input.required<readonly TabItem[]>();
  readonly selected = model<string>('');

  private readonly bar = viewChild<ElementRef<HTMLElement>>('bar');
  private readonly destroyRef = inject(DestroyRef);
  protected readonly canLeft = signal(false);
  protected readonly canRight = signal(false);

  constructor() {
    // The arrows follow the bar's size: a wider window may show every tab.
    afterNextRender(() => {
      const bar = this.bar()?.nativeElement;
      if (!bar || typeof ResizeObserver === 'undefined') {
        return;
      }
      const observer = new ResizeObserver(() => this.measure());
      observer.observe(bar);
      this.destroyRef.onDestroy(() => observer.disconnect());
      this.measure();
    });

    // The selected tab is always in view, also when a link opens one far along the bar.
    effect(() => {
      const key = this.selected();
      this.tabs();
      queueMicrotask(() => {
        const bar = this.bar()?.nativeElement;
        const active = bar ? Array.from(bar.querySelectorAll<HTMLElement>('[data-key]')).find((tab) => tab.dataset['key'] === key) : undefined;
        if (bar && active && (active.offsetLeft < bar.scrollLeft || active.offsetLeft + active.offsetWidth > bar.scrollLeft + bar.clientWidth)) {
          bar.scrollTo({ left: Math.max(0, active.offsetLeft - bar.clientWidth / 3) });
        }
        this.measure();
      });
    });
  }

  protected measure(): void {
    const bar = this.bar()?.nativeElement;
    if (!bar) {
      return;
    }
    this.canLeft.set(bar.scrollLeft > 1);
    this.canRight.set(bar.scrollLeft + bar.clientWidth < bar.scrollWidth - 1);
  }

  /** Scrolls most of a bar's width, so the next hidden tabs come into view. */
  protected page(direction: 1 | -1): void {
    const bar = this.bar()?.nativeElement;
    bar?.scrollBy({ left: direction * bar.clientWidth * 0.7, behavior: 'smooth' });
  }

  /** An ordinary mouse wheel only scrolls up and down: over the tabs, it moves them sideways. */
  protected onWheel(event: WheelEvent): void {
    const bar = this.bar()?.nativeElement;
    if (!bar || bar.scrollWidth <= bar.clientWidth || Math.abs(event.deltaY) <= Math.abs(event.deltaX)) {
      return;
    }
    const before = bar.scrollLeft;
    bar.scrollLeft += event.deltaY;
    if (bar.scrollLeft !== before) {
      event.preventDefault();
    }
  }

  protected onKey(event: KeyboardEvent): void {
    if (event.key !== 'ArrowRight' && event.key !== 'ArrowLeft') {
      return;
    }

    const enabled = this.tabs().filter((tab) => !tab.disabled);
    const index = enabled.findIndex((tab) => tab.key === this.selected());
    const step = event.key === 'ArrowRight' ? 1 : -1;
    const next = enabled[(index + step + enabled.length) % enabled.length];

    if (next) {
      this.selected.set(next.key);
      event.preventDefault();
    }
  }
}
