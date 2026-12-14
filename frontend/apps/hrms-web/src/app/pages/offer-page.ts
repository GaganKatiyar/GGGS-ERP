import { DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal } from '@angular/core';
import { DomSanitizer, type SafeResourceUrl } from '@angular/platform-browser';
import { ApiError } from '@gggs/core/http';
import type { OfferSalaryLine, PublicOffer } from '@gggs/shared/models';
import { firstValueFrom } from 'rxjs';

const PAY_GROUPS: readonly { readonly kind: OfferSalaryLine['kind']; readonly heading: string }[] = [
  { kind: 'Earning', heading: 'Earnings' },
  { kind: 'Reimbursement', heading: 'Reimbursements' },
  { kind: 'Perquisite', heading: 'Benefits' },
  { kind: 'EmployerContribution', heading: 'Employer contributions' },
];

/**
 * The offer as the candidate sees it, from the link in their offer email. Outside the shell and the
 * guard: a candidate has no account, so the token in the address is the only credential. They read
 * the letter here and accept or decline it, typing their name as their signature.
 */
@Component({
  selector: 'gggs-offer-page',
  imports: [DatePipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <main class="offer">
      @if (offer(); as o) {
        <header class="offer__head">
          <p class="offer__company">{{ o.companyName }}</p>
          <h1>Your offer of employment</h1>
          <p class="offer__muted">For {{ o.candidateName }} · {{ o.number }}</p>
        </header>

        @switch (o.status) {
          @case ('Accepted') {
            <p class="alert alert--success" role="status">
              You accepted this offer{{ o.respondedDate ? ' on ' + (o.respondedDate | date: 'd MMMM y') : '' }}. The team will be in touch about your joining.
              @if (o.hasSignedCopy) {
                <a class="offer__link" [href]="signedCopyUrl()" download>Download your signed copy</a>
              }
            </p>
          }
          @case ('Declined') {
            <p class="alert alert--info" role="status">You declined this offer{{ o.respondedDate ? ' on ' + (o.respondedDate | date: 'd MMMM y') : '' }}. Thank you for letting us know.</p>
          }
          @case ('Withdrawn') {
            <p class="alert alert--warning" role="status">This offer has been withdrawn. Please contact the person who sent it to you.</p>
          }
          @case ('Expired') {
            <p class="alert alert--warning" role="status">This offer expired{{ o.expiresOn ? ' on ' + (o.expiresOn | date: 'd MMMM y') : '' }} without an answer. Please contact the person who sent it to you.</p>
          }
          @default {
            @if (!o.canRespond) {
              <p class="alert alert--warning" role="status">This offer could be accepted until {{ o.expiresOn | date: 'd MMMM y' }}. Please contact the person who sent it to you.</p>
            }
          }
        }

        <section class="offer__card">
          <dl class="offer__terms">
            <div><dt>Position</dt><dd>{{ o.designation }}</dd></div>
            @if (o.department) {
              <div><dt>Department</dt><dd>{{ o.department }}</dd></div>
            }
            @if (o.location) {
              <div><dt>Location</dt><dd>{{ o.location }}</dd></div>
            }
            <div><dt>Joining date</dt><dd>{{ o.joiningDate | date: 'd MMMM y' }}</dd></div>
            <div><dt>Annual CTC</dt><dd>{{ money(o.annualCtc, o.currency) }}</dd></div>
            @if (o.expiresOn) {
              <div><dt>Please answer by</dt><dd>{{ o.expiresOn | date: 'd MMMM y' }}</dd></div>
            }
          </dl>
        </section>

        @if (o.breakup?.length) {
          <section class="offer__card">
            <h2>Salary breakup</h2>
            <table class="offer__pay">
              <thead>
                <tr><th scope="col">Component</th><th scope="col">Monthly</th><th scope="col">Annual</th></tr>
              </thead>
              <tbody>
                @for (group of payGroups(); track group.heading) {
                  <tr class="offer__pay-group"><th scope="rowgroup" colspan="3">{{ group.heading }}</th></tr>
                  @for (line of group.lines; track line.code) {
                    <tr><td>{{ line.name }}</td><td>{{ money(line.monthly, o.currency, true) }}</td><td>{{ money(line.annual, o.currency, true) }}</td></tr>
                  }
                  @if (group.kind === 'Earning' && o.monthlyGross) {
                    <tr class="offer__pay-total"><td>Gross salary</td><td>{{ money(o.monthlyGross, o.currency, true) }}</td><td>{{ money(o.monthlyGross * 12, o.currency, true) }}</td></tr>
                  }
                }
                <tr class="offer__pay-total"><td>Total cost to company</td><td>{{ money(o.annualCtc / 12, o.currency, true) }}</td><td>{{ money(o.annualCtc, o.currency, true) }}</td></tr>
              </tbody>
            </table>
            <p class="offer__muted offer__small">Employee provident fund, professional tax and income tax are deducted from the gross salary as applicable.</p>
          </section>
        }

        @if (o.letterFileName) {
          <section class="offer__card">
            <div class="offer__bar">
              <h2>Offer letter</h2>
              <a class="btn btn--sm" [href]="letterUrl() + '?download=true'" download><i class="pi pi-download" aria-hidden="true"></i> Download</a>
            </div>
            @if (o.letterIsPage) {
              <iframe class="offer__letter" title="Offer letter" sandbox="" [src]="frameUrl()"></iframe>
            } @else if (isPdf()) {
              <iframe class="offer__letter" title="Offer letter" [src]="frameUrl()"></iframe>
            } @else {
              <p class="offer__muted">Download the letter to read it.</p>
            }
          </section>
        }

        @if (o.canRespond) {
          <section class="offer__card">
            <h2>Your answer</h2>
            <div class="offer__choice" role="radiogroup" aria-label="Your answer">
              <label><input type="radio" name="answer" [checked]="accept()" (change)="accept.set(true)" /> I accept this offer</label>
              <label><input type="radio" name="answer" [checked]="!accept()" (change)="accept.set(false)" /> I decline this offer</label>
            </div>
            @if (!accept()) {
              <label class="field">
                <span class="field__label">Would you tell us why? (optional)</span>
                <textarea rows="3" maxlength="500" [value]="reason()" (input)="reason.set($any($event.target).value)"></textarea>
              </label>
            } @else {
              <label class="offer__check"><input type="checkbox" [checked]="readLetter()" (change)="readLetter.set($any($event.target).checked)" /> I have read the offer letter and accept its terms.</label>
            }
            <label class="field">
              <span class="field__label">Type your full name to sign</span>
              <input type="text" maxlength="200" autocomplete="name" [value]="name()" (input)="name.set($any($event.target).value)" />
            </label>
            @if (error()) {
              <p class="alert alert--danger" role="alert">{{ error() }}</p>
            }
            <button type="button" class="btn" [class.btn--primary]="accept()" [class.btn--danger]="!accept()" [disabled]="!canSubmit()" (click)="submit()">
              {{ busy() ? 'Sending…' : accept() ? 'Accept the offer' : 'Decline the offer' }}
            </button>
          </section>
        }
      } @else if (missing()) {
        <section class="offer__card offer__gone">
          <h1>This link no longer works</h1>
          <p class="offer__muted">It may have expired, or a newer email may have replaced it. Please contact the person who sent you the offer.</p>
        </section>
      } @else if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      } @else {
        <p class="offer__muted" role="status">Loading your offer…</p>
      }
    </main>
  `,
  styles: `
    :host { display: block; min-block-size: 100dvh; background: var(--gggs-color-surface-sunken); }
    .offer { display: grid; gap: var(--gggs-space-4); max-inline-size: 56rem; margin-inline: auto; padding: var(--gggs-space-6) var(--gggs-space-4); }
    .offer__head h1 { margin: 0; font-size: var(--gggs-font-size-2xl, 1.5rem); }
    .offer__company { margin: 0; font-weight: var(--gggs-font-weight-semibold); color: var(--gggs-color-primary); }
    .offer__muted { margin: 0; color: var(--gggs-color-text-muted); }
    .offer__card { display: grid; gap: var(--gggs-space-3); padding: var(--gggs-space-4); border: 1px solid var(--gggs-color-border); border-radius: var(--gggs-radius-lg, 0.75rem); background: var(--gggs-color-surface); }
    .offer__card h2 { margin: 0; font-size: var(--gggs-font-size-lg, 1.125rem); }
    .offer__terms { display: grid; grid-template-columns: repeat(auto-fit, minmax(12rem, 1fr)); gap: var(--gggs-space-3); margin: 0; }
    .offer__terms dt { color: var(--gggs-color-text-muted); font-size: var(--gggs-font-size-sm, 0.875rem); }
    .offer__terms dd { margin: 0; font-weight: var(--gggs-font-weight-semibold); }
    .offer__bar { display: flex; align-items: center; justify-content: space-between; gap: var(--gggs-space-2); }
    .offer__letter { inline-size: 100%; block-size: min(75vh, 60rem); border: 1px solid var(--gggs-color-border); border-radius: var(--gggs-radius-md); background: #fff; }
    .offer__choice { display: flex; flex-wrap: wrap; gap: var(--gggs-space-4); }
    .offer__choice label, .offer__check { display: flex; align-items: center; gap: var(--gggs-space-2); }
    .offer__gone { text-align: center; }
    .offer__link { margin-inline-start: var(--gggs-space-2); font-weight: var(--gggs-font-weight-semibold); }
    .offer__small { font-size: var(--gggs-font-size-sm, 0.875rem); }
    .offer__pay { inline-size: 100%; border-collapse: collapse; }
    .offer__pay th, .offer__pay td { padding: var(--gggs-space-1) var(--gggs-space-2); text-align: end; }
    .offer__pay th:first-child, .offer__pay td:first-child { text-align: start; }
    .offer__pay thead th { border-block-end: 2px solid var(--gggs-color-border); color: var(--gggs-color-text-muted); font-weight: var(--gggs-font-weight-semibold); }
    .offer__pay-group th { padding-block-start: var(--gggs-space-3); font-weight: var(--gggs-font-weight-semibold); }
    .offer__pay-total td { border-block-start: 1px solid var(--gggs-color-border); font-weight: var(--gggs-font-weight-semibold); }
    .offer__gone h1 { margin: 0; font-size: var(--gggs-font-size-xl, 1.25rem); }
  `,
})
export class OfferPage {
  private readonly http = inject(HttpClient);
  private readonly sanitizer = inject(DomSanitizer);

  readonly token = input.required<string>();

  protected readonly offer = signal<PublicOffer | null>(null);
  protected readonly missing = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly accept = signal(true);
  protected readonly readLetter = signal(false);
  protected readonly name = signal('');
  protected readonly reason = signal('');

  protected readonly letterUrl = computed(() => `/api/v1/public/offers/${encodeURIComponent(this.token())}/letter`);
  protected readonly signedCopyUrl = computed(() => `/api/v1/public/offers/${encodeURIComponent(this.token())}/signed-copy`);
  /** The annexure's lines grouped the way the letter's annexure shows them. */
  protected readonly payGroups = computed(() => {
    const lines = this.offer()?.breakup ?? [];
    return PAY_GROUPS.map((group) => ({ ...group, lines: lines.filter((line) => line.kind === group.kind) })).filter((group) => group.lines.length > 0);
  });
  /** Our own API's address, built from the token alone, so it is safe to frame. */
  protected readonly frameUrl = computed<SafeResourceUrl>(() => this.sanitizer.bypassSecurityTrustResourceUrl(this.letterUrl()));
  protected readonly isPdf = computed(() => /\.pdf$/i.test(this.offer()?.letterFileName ?? ''));
  protected readonly canSubmit = computed(
    () => !this.busy() && this.name().trim().length >= 2 && (!this.accept() || this.readLetter() || !this.offer()?.letterFileName),
  );

  constructor() {
    effect(() => {
      const token = this.token();
      firstValueFrom(this.http.get<PublicOffer>(`/api/v1/public/offers/${encodeURIComponent(token)}`)).then(
        (offer) => this.offer.set(offer),
        (error: unknown) => {
          if (error instanceof ApiError && error.status === 404) {
            this.missing.set(true);
          } else {
            this.error.set('Your offer could not be loaded just now. Please try again in a minute.');
          }
        },
      );
    });
  }

  /** Rupees grouped the Indian way; <code>whole</code> rounds to the rupee, as the annexure does. */
  protected money(amount: number, currency: string, whole = false): string {
    const value = whole ? Math.round(amount) : amount;
    try {
      return new Intl.NumberFormat('en-IN', { style: 'currency', currency: currency || 'INR', maximumFractionDigits: whole ? 0 : 2, minimumFractionDigits: 0 }).format(value);
    } catch {
      return `${currency} ${value.toLocaleString('en-IN')}`;
    }
  }

  protected async submit(): Promise<void> {
    if (!this.canSubmit()) {
      return;
    }

    const accepted = this.accept();
    if (!accepted && !confirm('Decline this offer? You cannot undo this here.')) {
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    try {
      this.offer.set(
        await firstValueFrom(
          this.http.post<PublicOffer>(`/api/v1/public/offers/${encodeURIComponent(this.token())}/respond`, {
            accepted,
            fullName: this.name().trim(),
            reason: accepted ? null : this.reason().trim() || null,
          }),
        ),
      );
    } catch (error) {
      this.error.set(error instanceof ApiError ? error.message : 'Your answer could not be sent just now. Please try again in a minute.');
    } finally {
      this.busy.set(false);
    }
  }
}
