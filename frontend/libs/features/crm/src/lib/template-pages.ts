import { ChangeDetectionStrategy, Component, ViewEncapsulation, effect, inject, input, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { FormDialog, Skeleton } from '@gggs/shared/ui';
import { errorText } from './crm-shared';
import { EmailEditor, EmailPreview, hasText } from './email-editor';
import { MarketingApi } from './marketing-api';
import type { MarketingSettings, TemplateItem } from './marketing-models';

/** A few words of an email for its card: the text without the markup. */
function gist(html: string): string {
  const text = new DOMParser().parseFromString(`<body>${html}</body>`, 'text/html').body.textContent ?? '';
  return text.replace(/\{\{\s*([A-Za-z]+)\s*\}\}/g, '[$1]').replace(/\s+/g, ' ').trim().slice(0, 160);
}

/** Marketing › Templates: emails to start a campaign from. */
@Component({
  selector: 'gggs-crm-templates-page',
  imports: [RouterLink, Skeleton],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-mkt2.css'],
  template: `
    <div class="crm">
      <div class="crm-head">
        <div><h1>Templates</h1><p>Emails to start from. Pick one when you write a campaign, then change what you like: the template itself stays as it was. Emails such as password resets are in Studio › Email templates.</p></div>
        @if (canManage) {
          <div class="crm-acts"><a class="btn btn--primary" routerLink="/crm/templates/new"><i class="pi pi-plus" aria-hidden="true"></i> New template</a></div>
        }
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (rows(); as list) {
        <div class="mk-tpls">
          @for (row of list; track row.id) {
            <a class="mk-tpl" [routerLink]="['/crm/templates', row.id]">
              <div class="mk-thumb"><b>{{ row.subject || 'No subject' }}</b>{{ gist(row.bodyHtml) }}</div>
              <div><b>{{ row.name }}</b><span class="crm-sub">{{ row.description || (row.usedBy ? 'Used by ' + row.usedBy + ' campaign' + (row.usedBy === 1 ? '' : 's') : 'Not used yet') }}</span></div>
            </a>
          } @empty {
            <div class="crm-card crm-empty">No templates yet. Make one for the emails you send often: a newsletter, an event invite, an offer.</div>
          }
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="5" />
      }
    </div>
  `,
})
export class CrmTemplatesPage {
  private readonly api = inject(MarketingApi);
  protected readonly canManage = inject(PermissionStore).has('crm.campaign.manage');
  protected readonly rows = signal<readonly TemplateItem[] | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly gist = gist;

  constructor() {
    this.api.templates().then((rows) => this.rows.set(rows), (error: unknown) => this.error.set(errorText(error, 'The templates could not be loaded.')));
  }
}

/** One template, written like a normal email, with an inbox preview beside it. */
@Component({
  selector: 'gggs-crm-template-page',
  imports: [FormsModule, RouterLink, Skeleton, FormDialog, EmailEditor, EmailPreview],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-mkt.css'],
  template: `
    <div class="crm">
      <div class="crm-head">
        <div><a class="crm-sub" routerLink="/crm/templates">← Templates</a><h1>{{ isNew() ? 'New template' : name || 'Template' }}</h1></div>
        @if (canManage) {
          <div class="crm-acts">
            @if (!isNew()) {
              <button type="button" class="btn btn--ghost" (click)="deleting.set(true)">Delete</button>
            }
            <button type="button" class="btn btn--primary" [disabled]="busy()" (click)="save()">Save</button>
          </div>
        }
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (saved()) {
        <p class="crm-note crm-note--ok">Saved.</p>
      }
      @if (ready()) {
        <div class="mk-compose">
          <section class="crm-card crm-form">
            <div class="form-grid">
              <label class="field"><span class="field__label field__label--required">Template name</span><input type="text" maxlength="200" [(ngModel)]="name" name="name" /></label>
              <label class="field"><span class="field__label">What it is for</span><input type="text" maxlength="500" [(ngModel)]="description" name="description" /></label>
            </div>
            <label class="field"><span class="field__label">Subject</span><input type="text" maxlength="300" [ngModel]="subject()" (ngModelChange)="subject.set($event)" name="subject" /></label>
            <label class="field"><span class="field__label">Preview line <small class="crm-sub" style="display: inline">shown after the subject in the inbox</small></span><input type="text" maxlength="300" [ngModel]="previewText()" (ngModelChange)="previewText.set($event)" name="preview" /></label>
            <div class="field"><span class="field__label">Email</span><gggs-crm-email-editor [value]="body()" (valueChange)="body.set($event)" /></div>
          </section>
          <div class="mk-side"><span>Preview as Ananya Iyer</span>
            <gggs-crm-email-preview [subject]="subject()" [previewText]="previewText()" [body]="body()" [person]="sample" footer="Your company address" />
          </div>
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="8" />
      }
    </div>
    <gggs-form-dialog [(visible)]="deleting" title="Delete this template?" saveLabel="Delete" [danger]="true" [busy]="busy()" (save)="remove()">
      <p>Campaigns that started from it keep their own copy of the email.</p>
    </gggs-form-dialog>
  `,
})
export class CrmTemplatePage {
  private readonly api = inject(MarketingApi);
  private readonly router = inject(Router);
  readonly id = input.required<string>();
  protected readonly canManage = inject(PermissionStore).has('crm.campaign.manage');
  protected readonly isNew = signal(false);
  protected readonly ready = signal(false);
  protected readonly busy = signal(false);
  protected readonly saved = signal(false);
  protected readonly deleting = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly subject = signal('');
  protected readonly previewText = signal('');
  protected readonly body = signal('');
  protected readonly sample = { firstName: 'Ananya', lastName: 'Iyer', company: 'Meridian Foods', city: 'Chennai' };
  protected name = '';
  protected description = '';

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => void this.load(id));
    });
  }

  protected async save(): Promise<void> {
    if (!this.name.trim()) {
      this.error.set('Give the template a name.');
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    try {
      const saved = await this.api.saveTemplate(this.isNew() ? null : this.id(), {
        name: this.name.trim(), description: this.description.trim() || null, subject: this.subject().trim() || null,
        previewText: this.previewText().trim() || null, bodyHtml: hasText(this.body()) || this.body().includes('<img') ? this.body() : null,
      });
      this.saved.set(true);
      setTimeout(() => this.saved.set(false), 2500);
      if (this.isNew()) {
        await this.router.navigate(['/crm/templates', saved.id], { replaceUrl: true });
      }
    } catch (error) {
      this.error.set(errorText(error, 'The template could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected async remove(): Promise<void> {
    this.busy.set(true);
    try {
      await this.api.deleteTemplate(this.id());
      await this.router.navigate(['/crm/templates']);
    } catch (error) {
      this.error.set(errorText(error, 'The template could not be deleted.'));
    } finally {
      this.busy.set(false);
      this.deleting.set(false);
    }
  }

  private async load(id: string): Promise<void> {
    this.isNew.set(id === 'new');
    if (id === 'new') {
      this.ready.set(true);
      return;
    }

    try {
      const template = (await this.api.templates()).find((row) => row.id === id);
      if (!template) {
        this.error.set('That template no longer exists.');
        return;
      }

      this.name = template.name;
      this.description = template.description ?? '';
      this.subject.set(template.subject);
      this.previewText.set(template.previewText ?? '');
      this.body.set(template.bodyHtml);
      this.ready.set(true);
    } catch (error) {
      this.error.set(errorText(error, 'The template could not be loaded.'));
    }
  }
}

/** Marketing › Settings: who emails come from, the address in the footer, and the daily limit. */
@Component({
  selector: 'gggs-crm-marketing-settings-page',
  imports: [FormsModule, RouterLink, Skeleton],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css'],
  template: `
    <div class="crm">
      <div class="crm-head">
        <div><h1>Settings</h1><p>Three things, set once. Sending speed, retries and tracking are looked after by the system.</p></div>
        @if (canManage && settings()) {
          <div class="crm-acts"><button type="button" class="btn btn--primary" [disabled]="busy()" (click)="save()">Save</button></div>
        }
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (saved()) {
        <p class="crm-note crm-note--ok">Saved.</p>
      }
      @if (settings(); as s) {
        <section class="crm-card crm-form" style="max-width: 46rem">
          <div class="field"><span class="field__label">Emails come from</span>
            <b>{{ from(s) }}</b>
            <span class="crm-sub">Change the name, address or mail account in <a routerLink="/studio/email-senders">Studio › Email senders</a>, under Marketing.</span>
          </div>
          @if (!s.sender.delivers) {
            <p class="crm-note crm-note--warn" style="margin: 0">No mail connection is set up, so campaign emails are only written to the server log.</p>
          } @else if (s.sender.isPaused) {
            <p class="crm-note crm-note--warn" style="margin: 0">Email from Marketing is paused. Campaigns wait until it is switched back on.</p>
          } @else {
            <p class="crm-note crm-note--ok" style="margin: 0">Mail connection working: campaign emails are really delivered.</p>
          }
          <label class="field"><span class="field__label">Company address in the footer</span><input type="text" maxlength="500" [(ngModel)]="footer" name="footer" [placeholder]="s.defaultFooter" [disabled]="!canManage" />
            <span class="crm-sub">Marketing email must carry it, next to the unsubscribe link. Leave empty to use “{{ s.defaultFooter }}”.</span></label>
          <label class="field" style="max-width: 14rem"><span class="field__label">Most emails per day</span><input type="number" min="1" max="100000" [(ngModel)]="limit" name="limit" [disabled]="!canManage" />
            <span class="crm-sub">Bigger lists go out over the next days on their own, so your domain does not get blocked.</span></label>
        </section>
      } @else if (!error()) {
        <gggs-skeleton [lines]="5" />
      }
    </div>
  `,
})
export class CrmMarketingSettingsPage {
  private readonly api = inject(MarketingApi);
  protected readonly canManage = inject(PermissionStore).has('crm.campaign.manage');
  protected readonly settings = signal<MarketingSettings | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly saved = signal(false);
  protected footer = '';
  protected limit = 1000;

  constructor() {
    this.api.settings().then((settings) => this.apply(settings), (error: unknown) => this.error.set(errorText(error, 'The settings could not be loaded.')));
  }

  protected from(settings: MarketingSettings): string {
    const sender = settings.sender;
    return [sender.fromName, sender.fromAddress ? `<${sender.fromAddress}>` : null].filter(Boolean).join(' ') || 'The organisation’s default sender';
  }

  protected async save(): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      this.apply(await this.api.saveSettings({ footerAddress: this.footer.trim() || null, dailyLimit: Math.round(+this.limit || 0) }));
      this.saved.set(true);
      setTimeout(() => this.saved.set(false), 2500);
    } catch (error) {
      this.error.set(errorText(error, 'The settings could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }

  private apply(settings: MarketingSettings): void {
    this.settings.set(settings);
    this.footer = settings.footerAddress ?? '';
    this.limit = settings.dailyLimit;
  }
}
