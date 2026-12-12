import { ChangeDetectionStrategy, Component, ElementRef, effect, input, model, output, viewChild } from '@angular/core';
import { DrawerModule } from 'primeng/drawer';

/**
 * A side panel for detail and quick edits that should not take the user away from the list.
 * Content is projected; the header text comes from `title`.
 */
@Component({
  selector: 'gggs-drawer',
  imports: [DrawerModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <p-drawer
      ariaCloseLabel="Close"
      [(visible)]="visible"
      [header]="title()"
      [position]="position()"
      [modal]="true"
      [style]="{ width: width() }"
      [blockScroll]="true"
    >
      <ng-content />
    </p-drawer>
  `,
})
export class Drawer {
  readonly visible = model(false);
  readonly title = input('');
  readonly position = input<'right' | 'left'>('right');
  readonly width = input('min(36rem, 100vw)');
}

const DIALOG_WIDTHS = { sm: 'min(28rem, 100vw)', md: 'min(36rem, 100vw)', lg: 'min(56rem, 100vw)' } as const;

let nextFormId = 0;

/**
 * A form that slides in from the right: title, projected fields, and Save / Cancel. The caller owns
 * the form and the save; this owns the frame, the busy state and the error line, so every form
 * behaves the same way. The list behind stays in view, and the actions sit in a fixed footer, so a
 * long form scrolls without taking Save out of reach. Short yes/no confirmations stay centred
 * (ConfirmDialogHost); this is for forms.
 */
@Component({
  selector: 'gggs-form-dialog',
  imports: [DrawerModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <p-drawer
      ariaCloseLabel="Close"
      position="right"
      appendTo="body"
      [(visible)]="visible"
      [modal]="true"
      [blockScroll]="true"
      [dismissible]="!busy()"
      [closable]="!busy()"
      [style]="{ width: width() ?? widths[size()] }"
      styleClass="gggs-form-drawer"
      (onShow)="focusFirstField()"
    >
      <ng-template #header>
        <div class="form-dialog__heading">
          <h2 class="form-dialog__title">{{ title() }}</h2>
          @if (description()) {
            <p class="form-dialog__description">{{ description() }}</p>
          }
        </div>
      </ng-template>

      <form #form [id]="formId" class="stack" (submit)="$event.preventDefault(); save.emit()" novalidate>
        <ng-content />

        @if (error()) {
          <p #errorAlert class="alert alert--danger" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i>{{ error() }}</p>
        }
      </form>

      <ng-template #footer>
        <div class="form-dialog__actions">
          <button type="button" class="btn" [disabled]="busy()" (click)="visible.set(false)">Cancel</button>
          <button type="submit" [attr.form]="formId" class="btn" [class.btn--primary]="!danger()" [class.btn--danger-solid]="danger()" [disabled]="busy() || saveDisabled()">
            {{ busy() ? 'Saving…' : saveLabel() }}
          </button>
        </div>
      </ng-template>
    </p-drawer>
  `,
  styles: `
    .form-dialog__heading {
      min-width: 0;
    }

    .form-dialog__title {
      margin: 0;
      font-family: var(--gggs-font-family-display);
      font-size: var(--gggs-font-size-lg);
      font-weight: var(--gggs-font-weight-semibold);
    }

    .form-dialog__description {
      margin: var(--gggs-space-1) 0 0;
      font-size: var(--gggs-font-size-sm);
      color: var(--gggs-color-text-muted);
    }

    .form-dialog__actions {
      display: flex;
      justify-content: flex-end;
      gap: var(--gggs-space-2);
      width: 100%;
    }

    .alert {
      margin: 0;
    }
  `,
})
export class FormDialog {
  protected readonly widths = DIALOG_WIDTHS;
  protected readonly formId = `gggs-form-dialog-${++nextFormId}`;
  readonly visible = model(false);
  readonly title = input('');
  /** A line under the title saying what the form is for. */
  readonly description = input<string | undefined>(undefined);
  readonly saveLabel = input('Save');
  readonly busy = input(false);
  readonly saveDisabled = input(false);
  /** The save destroys or removes something: the button is red. */
  readonly danger = input(false);
  readonly error = input<string | null>(null);
  readonly size = input<keyof typeof DIALOG_WIDTHS>('md');
  /** An exact width, overriding `size`. */
  readonly width = input<string | undefined>(undefined);
  readonly save = output<void>();

  private readonly form = viewChild<ElementRef<HTMLFormElement>>('form');
  private readonly errorAlert = viewChild<ElementRef<HTMLElement>>('errorAlert');

  constructor() {
    // The message sits after the fields, which on a long form is below the fold: Save would seem to do nothing.
    effect(() => this.errorAlert()?.nativeElement.scrollIntoView?.({ block: 'nearest' }));

    // PrimeNG binds Escape when the panel opens and listens for clicks on its backdrop, so a busy
    // panel blocks both before they arrive. Closing mid-save would lose the form and any error the save returns.
    effect((onCleanup) => {
      if (!this.busy()) {
        return;
      }

      const blockEscape = (event: KeyboardEvent): void => {
        if (event.key === 'Escape') {
          event.stopImmediatePropagation();
        }
      };
      const blockOutsideClick = (event: MouseEvent): void => {
        if ((event.target as Element).classList?.contains('p-drawer-mask')) {
          event.stopImmediatePropagation();
        }
      };
      document.addEventListener('keydown', blockEscape, true);
      document.addEventListener('mousedown', blockOutsideClick, true);
      document.addEventListener('click', blockOutsideClick, true);
      onCleanup(() => {
        document.removeEventListener('keydown', blockEscape, true);
        document.removeEventListener('mousedown', blockOutsideClick, true);
        document.removeEventListener('click', blockOutsideClick, true);
      });
    });
  }

  /** Puts the cursor in the first field, as the side panel does, rather than on the close button. */
  protected focusFirstField(): void {
    setTimeout(() => this.form()?.nativeElement.querySelector<HTMLElement>('input:not([type=hidden]), select, textarea')?.focus(), 50);
  }
}
