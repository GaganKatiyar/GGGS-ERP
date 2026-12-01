import { ChangeDetectionStrategy, Component, type OnChanges, ViewEncapsulation, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { FormDialog } from '@gggs/shared/ui';
import { errorText } from './crm-shared';
import { EmailEditor, EmailPreview, type SamplePerson, hasText } from './email-editor';
import { MarketingApi } from './marketing-api';
import type { AudienceSummary, MessageInput, MessageTiming, MessageView, TemplateItem } from './marketing-models';

const STEPS = [
  { title: 'Who', hint: 'Pick a list' },
  { title: 'Message', hint: 'Write the email' },
  { title: 'When', hint: 'Now or later' },
  { title: 'Review', hint: 'Check and send' },
] as const;

/** An instant as a date-and-time picker shows it: "2026-12-01T10:00" in the browser's own time. */
export function localInput(iso: string): string {
  const date = new Date(iso);
  const pad = (value: number): string => String(value).padStart(2, '0');
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

const TIMINGS: readonly { readonly key: MessageTiming; readonly title: string; readonly hint: string }[] = [
  { key: 'Now', title: 'Now', hint: 'Starts within a minute.' },
  { key: 'At', title: 'At a date and time', hint: 'Goes out once, when you choose.' },
  { key: 'Spread', title: 'A few each day', hint: 'Best for big lists: a set number every morning until everyone has it.' },
];

/** An email campaign before it goes: four steps you go through once. Saved as a draft at every step. */
@Component({
  selector: 'gggs-crm-campaign-wizard',
  imports: [FormsModule, RouterLink, FormDialog, EmailEditor, EmailPreview],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  template: `
    @if (scheduled()) {
      <p class="crm-note crm-note--warn">Scheduled for {{ when(view().sendAt) }}. Nothing has gone yet. To change it, take it back to a draft.
        @if (canManage) {
          <button type="button" class="btn btn--sm" [disabled]="busy()" (click)="unschedule()">Take back to draft</button>
        }
      </p>
    } @else {
      <nav class="mk-steps" aria-label="Steps">
        @for (item of steps; track item.title; let index = $index) {
          <button type="button" [class.mk-on]="step() === index" [class.mk-done]="step() > index" [attr.aria-current]="step() === index ? 'step' : null" (click)="go(index)">
            <b>{{ step() > index ? '✓' : index + 1 }}</b><span>{{ item.title }}<small>{{ item.hint }}</small></span>
          </button>
        }
      </nav>
    }
    @if (error()) {
      <p class="alert alert--danger" role="alert">{{ error() }}</p>
    }

    @switch (scheduled() ? 3 : step()) {
      @case (0) {
        <section class="crm-card">
          <h3>Who should get this email?</h3>
          <div class="mk-pick">
            @for (item of audiences(); track item.id) {
              <button type="button" class="mk-opt" [attr.aria-pressed]="audienceId() === item.id" (click)="audienceId.set(item.id)">
                <b>{{ item.name }}</b><small>{{ item.description || describe(item) }}</small><em>{{ item.canEmail }} <small>people</small></em>
              </button>
            }
            <a class="mk-opt" routerLink="/crm/audiences"><b>+ Make a new list</b><small>From CRM filters, a file, or by hand</small></a>
          </div>
          @if (audience(); as a) {
            <p class="crm-note" style="margin: 0.75rem 0 0">{{ a.canEmail }} people will get it.@if (a.people > a.canEmail) { {{ a.people - a.canEmail }} more are on the list but unsubscribed or bounced, so they are skipped. }</p>
          }
        </section>
      }
      @case (1) {
        <section class="crm-card">
          <h3>Start from</h3>
          <div class="mk-pick">
            <button type="button" class="mk-opt" [attr.aria-pressed]="templateId() === null" (click)="useTemplate(null)"><b>Start blank</b><small>An empty email</small></button>
            @for (item of templates(); track item.id) {
              <button type="button" class="mk-opt" [attr.aria-pressed]="templateId() === item.id" (click)="useTemplate(item)"><b>{{ item.name }}</b><small>{{ item.description || item.subject }}</small></button>
            }
          </div>
        </section>
        <div class="mk-compose">
          <section class="crm-card crm-form">
            <label class="field"><span class="field__label field__label--required">Subject</span><input type="text" maxlength="300" [ngModel]="subject()" (ngModelChange)="subject.set($event)" name="subject" placeholder="{{ '{{FirstName}}' }}, something new for {{ '{{Company}}' }}" /></label>
            <label class="field"><span class="field__label">Preview line <small class="crm-sub" style="display: inline">shown after the subject in the inbox</small></span><input type="text" maxlength="300" [ngModel]="previewText()" (ngModelChange)="previewText.set($event)" name="preview" /></label>
            <div class="field"><span class="field__label field__label--required">Email</span><gggs-crm-email-editor [value]="body()" (valueChange)="body.set($event)" /></div>
            <p class="crm-hint" style="margin: 0">The unsubscribe link and your company address are added at the bottom of every email on their own.</p>
          </section>
          <div class="mk-side"><span>Preview{{ sample().firstName ? ' as ' + sample().firstName : '' }}</span>
            <gggs-crm-email-preview [subject]="subject()" [previewText]="previewText()" [body]="body()" [person]="sample()" [fromName]="view().sender.fromName" [fromAddress]="view().sender.fromAddress" footer="Your company address" />
          </div>
        </div>
      }
      @case (2) {
        <section class="crm-card">
          <h3>When should it go?</h3>
          <div class="mk-pick">
            @for (item of timings; track item.key) {
              <button type="button" class="mk-opt" [attr.aria-pressed]="timing() === item.key" (click)="timing.set(item.key)"><b>{{ item.title }}</b><small>{{ item.hint }}</small></button>
            }
          </div>
          @if (timing() === 'At') {
            <div class="form-grid" style="max-width: 32rem; margin-top: 0.75rem">
              <label class="field"><span class="field__label field__label--required">Date and time</span><input type="datetime-local" [ngModel]="sendAt()" (ngModelChange)="sendAt.set($event)" name="sendAt" /></label>
            </div>
          }
          @if (timing() === 'Spread') {
            <div class="form-grid" style="max-width: 32rem; margin-top: 0.75rem">
              <label class="field"><span class="field__label">People per day</span><input type="number" min="1" max="100000" [ngModel]="perDay()" (ngModelChange)="perDay.set(+$event)" name="perDay" /></label>
              <label class="field"><span class="field__label">Each day at</span><input type="time" [ngModel]="dailyAt()" (ngModelChange)="dailyAt.set($event)" name="dailyAt" /></label>
            </div>
            <p class="crm-hint">{{ people() }} people at {{ perDay() }} a day: done in about {{ days() }} day{{ days() === 1 ? '' : 's' }}.</p>
          }
          @if (people() > view().dailyLimit) {
            <p class="crm-note crm-note--warn" style="margin: 0.75rem 0 0">The list is bigger than your limit of {{ view().dailyLimit }} emails a day, so the rest go out on the next days on their own.</p>
          }
        </section>
      }
      @default {
        <div class="mk-compose">
          <section class="crm-card crm-form">
            <h3>Check before you send</h3>
            <dl class="mk-sum">
              <dt>To</dt><dd>{{ audience()?.name ?? 'No list chosen' }}{{ audience() ? ' · ' + view().willGet + ' people' : '' }}</dd><dd>@if (!scheduled()) {<button type="button" class="btn btn--link" (click)="go(0)">Change</button>}</dd>
              <dt>From</dt><dd>{{ from() }}</dd><dd><a class="btn btn--link" routerLink="/crm/marketing-settings">Change</a></dd>
              <dt>Subject</dt><dd>{{ subject() || 'No subject yet' }}</dd><dd>@if (!scheduled()) {<button type="button" class="btn btn--link" (click)="go(1)">Change</button>}</dd>
              <dt>When</dt><dd>{{ whenText() }}</dd><dd>@if (!scheduled()) {<button type="button" class="btn btn--link" (click)="go(2)">Change</button>}</dd>
            </dl>
            @if (view().missing.length) {
              <p class="crm-note crm-note--warn" style="margin: 0">Still needed: {{ view().missing.join(', ') }}.</p>
            }
            @for (gap of view().gaps; track gap.field) {
              <p class="crm-note crm-note--warn" style="margin: 0">{{ gap.people }} {{ gap.people === 1 ? 'person has' : 'people have' }} no {{ fieldName(gap.field) }}, so they will read “{{ fallback(gap.field) }}” instead.</p>
            }
            @if (!view().sender.delivers) {
              <p class="crm-note crm-note--warn" style="margin: 0">No mail connection is set up, so emails will only be written to the server log. Set one up in Studio › Email senders, under Marketing.</p>
            }
            @if (view().sender.isPaused) {
              <p class="crm-note crm-note--warn" style="margin: 0">Email from Marketing is paused in Studio › Email senders. Nothing goes until it is switched back on.</p>
            }
            @if (canManage) {
              <div class="crm-acts"><button type="button" class="btn" (click)="openTest()"><i class="pi pi-send" aria-hidden="true"></i> Send me a test</button></div>
            }
          </section>
          <div class="mk-side"><span>What {{ sample().firstName || 'a person' }} will see</span>
            <gggs-crm-email-preview [subject]="subject()" [previewText]="previewText()" [body]="body()" [person]="sample()" [fromName]="view().sender.fromName" [fromAddress]="view().sender.fromAddress" footer="Your company address" />
          </div>
        </div>
      }
    }

    @if (!scheduled() && canManage) {
      <div class="mk-foot">
        @if (step() > 0) {
          <button type="button" class="btn" [disabled]="busy()" (click)="go(step() - 1)">← Back</button>
        } @else {
          <button type="button" class="btn btn--ghost" [disabled]="busy()" (click)="saveDraft()">Save draft</button>
        }
        @if (step() < 3) {
          <button type="button" class="btn btn--primary" [disabled]="busy()" (click)="go(step() + 1)">Next: {{ steps[step() + 1].title }} →</button>
        } @else {
          <button type="button" class="btn btn--primary" [disabled]="busy() || view().missing.length > 0 || view().willGet === 0" (click)="confirming.set(true)">
            {{ timing() === 'At' ? 'Schedule for ' + view().willGet + ' people' : 'Send to ' + view().willGet + ' people' }}
          </button>
        }
      </div>
    }

    <gggs-form-dialog [(visible)]="testing" title="Send me a test" saveLabel="Send test" [busy]="busy()" [error]="testError()" (save)="sendTest()">
      <label class="field"><span class="field__label field__label--required">To</span><input type="email" [(ngModel)]="testTo" name="testTo" /></label>
      <p class="crm-hint">Filled in with the first person on the list, so you see what a real person gets.</p>
      @if (testResult()) {
        <p class="crm-note crm-note--ok">{{ testResult() }}</p>
      }
    </gggs-form-dialog>
    <gggs-form-dialog [(visible)]="confirming" [title]="timing() === 'At' ? 'Schedule for ' + view().willGet + ' people?' : 'Send to ' + view().willGet + ' people?'" [saveLabel]="timing() === 'At' ? 'Yes, schedule it' : 'Yes, send it'" [busy]="busy()" [error]="error()" (save)="send()">
      <p>Once it starts, the email and the list cannot be changed. You can still pause or stop it.</p>
    </gggs-form-dialog>
  `,
})
export class CampaignWizard implements OnChanges {
  private readonly api = inject(MarketingApi);
  readonly view = input.required<MessageView>();
  readonly saved = output<MessageView>();
  protected readonly canManage = inject(PermissionStore).has('crm.campaign.manage');
  protected readonly steps = STEPS;
  protected readonly timings = TIMINGS;
  protected readonly step = signal(0);
  protected readonly audiences = signal<readonly AudienceSummary[]>([]);
  protected readonly templates = signal<readonly TemplateItem[]>([]);
  protected readonly sample = signal<SamplePerson>({});
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly testing = signal(false);
  protected readonly confirming = signal(false);
  protected readonly testError = signal<string | null>(null);
  protected readonly testResult = signal<string | null>(null);
  protected testTo = '';

  protected readonly audienceId = signal<string | null>(null);
  protected readonly templateId = signal<string | null>(null);
  protected readonly subject = signal('');
  protected readonly previewText = signal('');
  protected readonly body = signal('');
  protected readonly timing = signal<MessageTiming>('Now');
  protected readonly sendAt = signal('');
  protected readonly perDay = signal(300);
  protected readonly dailyAt = signal('10:00');

  protected readonly scheduled = computed(() => this.view().state === 'Scheduled');
  protected readonly audience = computed(() => this.audiences().find((item) => item.id === this.audienceId()) ?? null);
  protected readonly people = computed(() => this.audience()?.canEmail ?? this.view().willGet);
  protected readonly days = computed(() => Math.max(1, Math.ceil(this.people() / Math.max(1, this.perDay()))));
  protected readonly from = computed(() => {
    const sender = this.view().sender;
    return [sender.fromName, sender.fromAddress ? `<${sender.fromAddress}>` : null].filter(Boolean).join(' ') || 'The Marketing sender in Studio';
  });

  protected readonly whenText = computed(() => {
    switch (this.timing()) {
      case 'At':
        return this.sendAt() ? this.when(this.sendAt()) : 'No date chosen yet';
      case 'Spread':
        return `${this.perDay()} a day at ${this.dailyAt()}, about ${this.days()} day${this.days() === 1 ? '' : 's'}`;
      default:
        return 'Now';
    }
  });

  private loadedFor: string | null = null;

  constructor() {
    Promise.all([this.api.audiences(), this.api.templates()]).then(
      ([audiences, templates]) => {
        this.audiences.set(audiences);
        this.templates.set(templates);
      },
      (error: unknown) => this.error.set(errorText(error, 'The lists and templates could not be loaded.')),
    );
  }

  /** Called by the page with each fresh view: the form follows the saved draft. */
  ngOnChanges(): void {
    const view = this.view();
    this.audienceId.set(view.audienceId ?? null);
    this.templateId.set(view.templateId ?? null);
    this.subject.set(view.subject ?? '');
    this.previewText.set(view.previewText ?? '');
    this.body.set(view.bodyHtml ?? '');
    this.timing.set(view.timing);
    this.sendAt.set(view.sendAt ? localInput(view.sendAt) : '');
    this.perDay.set(view.perDay);
    this.dailyAt.set(view.dailyAt);
    if (view.state === 'Scheduled') {
      this.step.set(3);
    }

    this.loadSample();
  }

  protected describe(item: AudienceSummary): string {
    if (item.filter.peopleOnly) {
      return `${item.added} people added by hand or from a file`;
    }

    const parts = [item.filter.industries.join(', '), item.filter.lifecycles.join(', '), item.filter.titleContains ? `title has “${item.filter.titleContains}”` : '', item.filter.city ?? ''].filter(Boolean);
    return (parts.length ? parts.join(' · ') : 'Every CRM contact with an email') + (item.added ? ` · plus ${item.added} added` : '');
  }

  protected useTemplate(template: TemplateItem | null): void {
    this.templateId.set(template?.id ?? null);
    this.subject.set(template?.subject ?? '');
    this.previewText.set(template?.previewText ?? '');
    this.body.set(template?.bodyHtml ?? '');
  }

  protected async go(index: number): Promise<void> {
    if (await this.save()) {
      this.step.set(Math.max(0, Math.min(3, index)));
    }
  }

  protected async saveDraft(): Promise<void> {
    await this.save();
  }

  protected openTest(): void {
    this.testError.set(null);
    this.testResult.set(null);
    this.testing.set(true);
  }

  protected async sendTest(): Promise<void> {
    if (!(await this.save())) {
      return;
    }

    this.busy.set(true);
    this.testError.set(null);
    try {
      const result = await this.api.test(this.view().campaignId, this.testTo);
      if (result.sent) {
        this.testResult.set(result.message);
      } else {
        this.testError.set(result.message);
      }
    } catch (error) {
      this.testError.set(errorText(error, 'The test could not be sent.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected async send(): Promise<void> {
    if (!(await this.save())) {
      return;
    }

    await this.act(() => this.api.send(this.view().campaignId), 'The campaign could not be sent.');
    this.confirming.set(false);
  }

  protected async unschedule(): Promise<void> {
    await this.act(() => this.api.act(this.view().campaignId, 'unschedule'), 'The campaign could not be taken back.');
    this.step.set(3);
  }

  protected when(local: string | null | undefined): string {
    return local ? new Date(local).toLocaleString('en-IN', { day: 'numeric', month: 'short', year: 'numeric', hour: 'numeric', minute: '2-digit' }) : '';
  }

  protected fieldName(field: string): string {
    return ({ FirstName: 'first name', LastName: 'last name', Company: 'company name', City: 'city' } as Record<string, string>)[field] ?? field;
  }

  protected fallback(field: string): string {
    return ({ FirstName: 'Hi there', LastName: 'nothing', Company: 'your company', City: 'your city' } as Record<string, string>)[field] ?? field;
  }

  private input(): MessageInput {
    return {
      audienceId: this.audienceId(),
      templateId: this.templateId(),
      subject: this.subject().trim() || null,
      previewText: this.previewText().trim() || null,
      bodyHtml: hasText(this.body()) || this.body().includes('<img') ? this.body() : null,
      timing: this.timing(),
      // The picker's local time as the instant it stands for.
      sendAt: this.timing() === 'At' && this.sendAt() ? new Date(this.sendAt()).toISOString() : null,
      perDay: Math.max(1, Math.round(this.perDay() || 1)),
      dailyAt: this.dailyAt() || '10:00',
    };
  }

  /** Saves the draft; false (with the reason shown) when it could not be. A scheduled campaign is not saved. */
  private async save(): Promise<boolean> {
    if (this.view().state !== 'Draft' || !this.canManage) {
      return true;
    }

    this.busy.set(true);
    this.error.set(null);
    try {
      this.saved.emit(await this.api.saveMessage(this.view().campaignId, this.input()));
      return true;
    } catch (error) {
      this.error.set(errorText(error, 'The draft could not be saved.'));
      return false;
    } finally {
      this.busy.set(false);
    }
  }

  private async act(call: () => Promise<MessageView>, failure: string): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      this.saved.emit(await call());
    } catch (error) {
      this.error.set(errorText(error, failure));
    } finally {
      this.busy.set(false);
    }
  }

  /** The first person on the chosen list who can be emailed, for the preview. */
  private loadSample(): void {
    const id = this.view().audienceId ?? null;
    if (!id || id === this.loadedFor) {
      return;
    }

    this.loadedFor = id;
    this.api.people(id).then(
      (result) => {
        const first = result.people.find((person) => !person.blocked);
        const [firstName, ...rest] = (first?.name ?? '').split(' ');
        this.sample.set(first ? { firstName: firstName || null, lastName: rest.join(' ') || null, company: first.company, city: first.city, email: first.email } : {});
      },
      () => this.sample.set({}),
    );
  }
}
