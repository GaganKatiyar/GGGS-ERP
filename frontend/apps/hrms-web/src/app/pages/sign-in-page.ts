import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import {
  SessionStore,
  safeReturnUrl,
  type PasswordSignInResult,
  type SsoOption,
} from '@gggs/core/auth';
import { Button, FormField, momentTime } from '@gggs/shared/ui';
import { SignedOutLayout } from './signed-out-layout';

/**
 * Signing in.
 *
 * The one page that collects a credential, and the only one outside the shell. It posts to the
 * API and never sees a token: the API sets an httpOnly cookie, so nothing this page runs
 * could read or store one even if it tried.
 *
 * Each organisation has its own site, so there is no organisation to choose: an email address and a
 * password are all it asks for.
 *
 * The organisation's single sign-on providers are the other way in: they leave for the provider and
 * come back signed in (or with the reason they did not).
 */
@Component({
  selector: 'gggs-sign-in-page',
  imports: [ReactiveFormsModule, RouterLink, FormField, Button, SignedOutLayout],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <gggs-signed-out-layout>
        <form
          class="auth__form rise-in"
          [formGroup]="form"
          (ngSubmit)="submit()"
          novalidate
        >
          <h1 class="auth__title">Sign in</h1>

          <gggs-form-field label="Work email" required>
            <input
              type="email"
              formControlName="email"
              autocomplete="username"
              autocapitalize="none"
              spellcheck="false"
              required
            />
          </gggs-form-field>

          <div class="auth__password">
            <gggs-form-field label="Password" required>
              <input
                [type]="showPassword() ? 'text' : 'password'"
                formControlName="password"
                autocomplete="current-password"
                required
              />
            </gggs-form-field>
            <button type="button" class="auth__eye" [attr.aria-pressed]="showPassword()" [attr.aria-label]="showPassword() ? 'Hide password' : 'Show password'" [attr.title]="showPassword() ? 'Hide password' : 'Show password'" (click)="showPassword.set(!showPassword())">
              <i class="pi" [class.pi-eye]="!showPassword()" [class.pi-eye-slash]="showPassword()" aria-hidden="true"></i>
            </button>
          </div>
          <a class="auth__forgot" routerLink="/forgot-password">Forgot password?</a>

          @if (message()) {
            <!-- assertive: a failed sign-in must reach a screen reader immediately, because the
                 person cannot proceed until they have heard it. -->
            <p class="auth__error" role="alert" aria-live="assertive">
              {{ message() }}
            </p>
          }

          <gggs-button type="submit" [loading]="isBusy()" [fullWidth]="true">
            {{ isBusy() ? 'Signing in…' : 'Sign in' }}
          </gggs-button>

          @if (ssoOptions().length) {
            <p class="sign-in__or">or</p>
            @for (option of ssoOptions(); track option.key) {
              <button type="button" class="btn sign-in__sso" (click)="singleSignOn(option)">
                <i class="pi pi-key" aria-hidden="true"></i> Sign in with {{ option.displayName }}
              </button>
            }
          }

          <p class="auth__help">Trouble signing in? Ask your HR team.</p>
        </form>
    </gggs-signed-out-layout>
  `,
  styles: `
    .sign-in__or {
      margin: 0;
      text-align: center;
      color: var(--gggs-color-text-muted, #5f6b7a);
      font-size: var(--gggs-font-size-sm, 0.75rem);
    }

    .sign-in__sso {
      justify-content: center;
    }
  `,
})
export class SignInPage {
  private readonly session = inject(SessionStore);
  private readonly router = inject(Router);
  private readonly formBuilder = inject(FormBuilder);

  protected readonly isBusy = signal(false);
  protected readonly message = signal<string | null>(null);
  protected readonly ssoOptions = signal<readonly SsoOption[]>([]);
  protected readonly showPassword = signal(false);

  protected readonly form = this.formBuilder.nonNullable.group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', Validators.required],
  });

  constructor() {
    // Single sign-on comes back here with the reason when it did not finish.
    const ssoError = new URLSearchParams(window.location.search).get('ssoError');
    if (ssoError) {
      this.message.set(describeSso(ssoError));
    }

    void this.loadSingleSignOn();
  }

  private async loadSingleSignOn(): Promise<void> {
    try {
      this.ssoOptions.set(await this.session.singleSignOnOptions());
    } catch {
      this.ssoOptions.set([]);
    }
  }

  protected singleSignOn(option: SsoOption): void {
    this.session.startSingleSignOn(
      option.key,
      safeReturnUrl(new URLSearchParams(window.location.search).get('returnUrl')),
    );
  }

  protected async submit(): Promise<void> {
    if (this.form.invalid || this.isBusy()) {
      this.form.markAllAsTouched();
      return;
    }

    this.isBusy.set(true);
    this.message.set(null);

    const { email, password } = this.form.getRawValue();

    try {
      const result = await this.session.signInWithPassword({ email, password });

      if (!result.succeeded) {
        this.message.set(describe(result));
        return;
      }

      // The URL the user was originally heading for, read here rather than kept in a store, so a
      // deep link survives the round trip.
      const returnUrl = new URLSearchParams(window.location.search).get('returnUrl');
      await this.router.navigateByUrl(safeReturnUrl(returnUrl));
    } catch {
      this.message.set('Sign-in is unavailable right now. Please try again.');
    } finally {
      this.isBusy.set(false);
    }
  }
}

/** Why single sign-on did not finish, in words. */
function describeSso(code: string): string {
  switch (code) {
    case 'SSO_NO_ACCOUNT':
      return 'Your organisation account is not linked to a Nuts and Bolts account yet. Ask your administrator to invite you.';
    case 'SSO_ACCOUNT_MISMATCH':
      return 'This Nuts and Bolts account is linked to a different organisation account.';
    case 'SSO_CANCELLED':
      return 'Single sign-on was cancelled.';
    case 'ACCOUNT_LOCKED':
      return 'Too many attempts. Try again shortly.';
    default:
      return 'Single sign-on did not complete. Try again, or sign in with your password.';
  }
}

/** Turns the server's error code into something a person can act on. */
function describe(result: PasswordSignInResult): string {
  switch (result.errorCode) {
    case 'ACCOUNT_LOCKED':
      return result.lockoutEndDate
        ? `Too many attempts. Try again after ${momentTime(result.lockoutEndDate)}.`
        : 'Too many attempts. Try again shortly.';

    case 'SIGN_IN_UNAVAILABLE':
      return 'Sign-in is unavailable right now. Please try again.';

    default:
      // One message for a wrong address and a wrong password. Being more helpful here would tell an
      // attacker which of the two they got right.
      return 'That email address and password do not match an account.';
  }
}
