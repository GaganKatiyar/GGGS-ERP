import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { ActivatedRoute } from '@angular/router';

const normalize = (text: string | undefined | null) => (text ?? '').trim().toLowerCase();

/**
 * Standard page heading: title, optional subtitle and a slot for page actions.
 *
 * The breadcrumb already names the page, so a title that only repeats it (the route's own title: "Projects",
 * "Billing queue") is kept for screen readers and not shown, and the actions sit on their own slim line. A title
 * that says more than the breadcrumb, such as a record's name on a detail page, still shows, compactly.
 */
@Component({
  selector: 'gggs-page-header',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <header class="page-header rise-in" [class.page-header--bare]="!showTitle()">
      <div class="page-header__text" [class.page-header__text--hidden]="!showTitle()">
        <h1 class="page-header__title">{{ title() }}</h1>
        @if (subtitle() && showTitle()) {
          <p class="page-header__subtitle">{{ subtitle() }}</p>
        }
      </div>

      <div class="page-header__actions">
        <ng-content />
      </div>
    </header>
  `,
  styles: `
    .page-header {
      display: flex;
      flex-wrap: wrap;
      align-items: flex-end;
      justify-content: space-between;
      gap: var(--gggs-space-2) var(--gggs-space-4);
      margin-block-end: var(--gggs-space-3);
    }

    .page-header--bare {
      justify-content: flex-end;
      margin-block-end: var(--gggs-space-2);
    }

    .page-header--bare:has(.page-header__actions:empty) {
      margin: 0;
    }

    .page-header__text {
      flex: 1 1 18rem;
      min-width: 0;
    }

    /* Read out by screen readers, not shown: the breadcrumb says the same. */
    .page-header__text--hidden {
      position: absolute;
      width: 1px;
      height: 1px;
      margin: -1px;
      padding: 0;
      overflow: hidden;
      clip: rect(0 0 0 0);
      white-space: nowrap;
      border: 0;
    }

    .page-header__title {
      margin: 0;
      color: var(--gggs-color-text);
      font-size: var(--gggs-font-size-lg);
      font-weight: var(--gggs-font-weight-semibold);
      letter-spacing: -0.01em;
      line-height: var(--gggs-line-height-tight);
    }

    .page-header__subtitle {
      margin: 0.15rem 0 0;
      color: var(--gggs-color-text-muted);
      font-size: 0.8125rem;
    }

    .page-header__actions {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: var(--gggs-space-2);
    }

    /* With no title shown, the actions take the line: a page can put its summary on the left. */
    .page-header--bare .page-header__actions {
      flex: 1 1 auto;
      justify-content: flex-end;
    }

    .page-header__actions:empty {
      display: none;
    }
  `,
})
export class PageHeader {
  private readonly route = inject(ActivatedRoute, { optional: true });

  readonly title = input.required<string>();
  readonly subtitle = input<string | undefined>(undefined);
  /** Show the title even when it repeats the page's name. */
  readonly alwaysShow = input(false);

  /** Shown only when it tells the reader more than the breadcrumb (the route's title) does. */
  protected readonly showTitle = computed(() => {
    if (this.alwaysShow()) {
      return true;
    }
    const routeTitle = this.route?.snapshot.title;
    return !routeTitle || normalize(routeTitle) !== normalize(this.title());
  });
}
