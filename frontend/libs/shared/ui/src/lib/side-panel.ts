import { ChangeDetectionStrategy, Component, ElementRef, effect, inject, input, model, output } from '@angular/core';

let nextPanelId = 0;

/**
 * A form that slides in from the right: title, projected fields, and a fixed footer with Cancel and
 * the main action, so long forms scroll without losing Save. The list behind stays in view.
 */
@Component({
  selector: 'gggs-side-panel',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(document:keydown.escape)': 'close()' },
  template: `
    @if (visible()) {
      <div class="sp-scrim" (click)="close()" aria-hidden="true"></div>
      <aside class="sp" [class.sp--wide]="wide()" role="dialog" aria-modal="true" [attr.aria-labelledby]="titleId">
        <header class="sp__head">
          <div>
            <h2 [id]="titleId">{{ title() }}</h2>
            @if (subtitle()) {
              <p>{{ subtitle() }}</p>
            }
          </div>
          <button type="button" class="sp__close" aria-label="Close" [disabled]="busy()" (click)="close()"><i class="pi pi-times" aria-hidden="true"></i></button>
        </header>
        <form class="sp__body" [id]="formId" novalidate (submit)="$event.preventDefault(); save.emit()">
          <ng-content />
          @if (error()) {
            <p class="alert alert--danger" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i><span>{{ error() }}</span></p>
          }
        </form>
        @if (saveLabel()) {
          <footer class="sp__foot">
            <button type="button" class="btn" [disabled]="busy()" (click)="close()">Cancel</button>
            <button type="submit" class="btn" [class.btn--primary]="!danger()" [class.btn--danger-solid]="danger()" [attr.form]="formId" [disabled]="busy() || saveDisabled()">{{ busy() ? 'Saving…' : saveLabel() }}</button>
          </footer>
        }
      </aside>
    }
  `,
  styles: `
    .sp-scrim { position: fixed; inset: 0; z-index: 1100; background: var(--gggs-color-overlay, rgb(17 24 39 / 32%)); }
    .sp {
      position: fixed;
      inset-block: 0;
      inset-inline-end: 0;
      z-index: 1101;
      width: min(34rem, 100vw);
      display: flex;
      flex-direction: column;
      background: var(--gggs-color-surface-raised);
      border-inline-start: 1px solid var(--gggs-color-border);
      box-shadow: -12px 0 32px rgb(16 24 40 / 12%);
      animation: sp-in 160ms ease-out;
    }
    .sp--wide { width: min(62rem, 100vw); }
    @keyframes sp-in { from { transform: translateX(1.5rem); opacity: 0.6; } to { transform: none; opacity: 1; } }
    @media (prefers-reduced-motion: reduce) { .sp { animation: none; } }
    .sp__head { display: flex; justify-content: space-between; align-items: flex-start; gap: var(--gggs-space-3); padding: var(--gggs-space-4, 1.25rem) var(--gggs-space-4, 1.25rem) var(--gggs-space-3); border-block-end: 1px solid var(--gggs-color-border); }
    .sp__head h2 { margin: 0; font-size: var(--gggs-font-size-md); font-weight: 600; }
    .sp__head p { margin: 0.15rem 0 0; font-size: 0.8125rem; color: var(--gggs-color-text-muted); }
    .sp__close { border: 0; background: none; padding: 0.35rem; border-radius: 0.4rem; cursor: pointer; color: var(--gggs-color-text-muted); }
    .sp__close:hover { background: var(--gggs-color-surface-hover); }
    .sp__body { flex: 1; overflow-y: auto; padding: var(--gggs-space-4, 1.25rem); display: grid; gap: var(--gggs-space-3); align-content: start; }
    .sp__foot { display: flex; justify-content: flex-end; gap: var(--gggs-space-2); padding: var(--gggs-space-3) var(--gggs-space-4, 1.25rem); border-block-start: 1px solid var(--gggs-color-border); }
    .alert { margin: 0; }
  `,
})
export class SidePanel {
  private readonly host = inject(ElementRef<HTMLElement>);

  readonly visible = model(false);
  readonly title = input('');
  readonly subtitle = input('');
  /** The main action; no footer when empty. */
  readonly saveLabel = input('Save');
  /** For long forms with sections side by side. */
  readonly wide = input(false);
  readonly busy = input(false);
  readonly saveDisabled = input(false);
  readonly danger = input(false);
  readonly error = input<string | null>(null);
  readonly save = output<void>();

  protected readonly formId = `hd-panel-${nextPanelId}`;
  protected readonly titleId = `hd-panel-title-${nextPanelId++}`;

  constructor() {
    // Focus the first field when the panel opens.
    effect(() => {
      if (this.visible()) {
        setTimeout(() => (this.host.nativeElement as HTMLElement).querySelector<HTMLElement>('.sp__body input, .sp__body select, .sp__body textarea')?.focus(), 50);
      }
    });
  }

  protected close(): void {
    if (this.visible() && !this.busy()) {
      this.visible.set(false);
    }
  }
}
