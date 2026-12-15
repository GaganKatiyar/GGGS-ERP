import { ChangeDetectionStrategy, Component, ViewEncapsulation, computed, effect, inject, input, signal, untracked, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { FormDialog, SHORT_DATE_TIME, Skeleton, dateTime } from '@gggs/shared/ui';
import { CampaignResults } from './campaign-results';
import { CampaignWizard } from './campaign-wizard';
import { CrmApi } from './crm-api';
import type { CampaignDetail, CampaignList, CampaignRow } from './crm-models';
import { CAMPAIGN_TONE, CAMPAIGN_TYPE_LABEL, CrmChip, LEAD_LABEL, LEAD_TONE, errorText, fullMoney, money, shortDate } from './crm-shared';
import { MarketingApi } from './marketing-api';
import { CrmCampaignDialog } from './marketing-pages';
import { type CampaignSendRow, type MarketingSummary, type MessageView, SEND_STATE_LABEL, SEND_STATE_TONE, type SendState } from './marketing-models';

type Filter = 'All' | SendState | 'Events';
const FILTERS: readonly Filter[] = ['All', 'Draft', 'Scheduled', 'Sending', 'Sent', 'Events'];

/** Marketing › Campaigns: emails sent to a list (with who opened them), and events with the leads they brought. */
@Component({
  selector: 'gggs-crm-campaigns-page',
  imports: [FormsModule, Skeleton, FormDialog, CrmChip],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-mkt2.css'],
  template: `
    <div class="crm">
      <div class="crm-head">
        <div><h1>Campaigns</h1><p>Send an email to a list of people and see who opened it, or record an event and the leads it brought in.</p></div>
        @if (canManage) {
          <div class="crm-acts"><button type="button" class="btn btn--primary" (click)="openNew()"><i class="pi pi-plus" aria-hidden="true"></i> New campaign</button></div>
        }
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (list(); as l) {
        <div class="crm-kpis">
          <div class="crm-card crm-kpi"><span>Emails sent · 30 days</span><b>{{ summary()?.sent30 ?? 0 }}</b></div>
          <div class="crm-card crm-kpi"><span>Opened</span><b>{{ rate(summary()?.opened30) }}</b></div>
          <div class="crm-card crm-kpi"><span>Clicked</span><b>{{ rate(summary()?.clicked30) }}</b></div>
          <div class="crm-card crm-kpi"><span>Leads from campaigns</span><b>{{ leads() }}</b><span>{{ cash(pipeline(), l.currency) }} pipeline</span></div>
        </div>
        <div class="crm-filters">
          @for (item of filters; track item) {
            <button type="button" class="crm-pill" [attr.aria-pressed]="filter() === item" (click)="filter.set(item)">{{ item }}</button>
          }
          <input class="grow" type="search" placeholder="Search campaigns" [ngModel]="search()" (ngModelChange)="search.set($event)" aria-label="Search campaigns" />
        </div>
        <div class="table-wrap">
          <table class="table crm-table">
            <thead><tr><th>Campaign</th><th>Status</th><th>Sent to</th><th>Progress</th><th class="crm-r">Opened</th><th class="crm-r">Clicked</th></tr></thead>
            <tbody>
              @for (row of shown(); track row.id) {
                <tr class="crm-link" tabindex="0" (click)="open(row)" (keydown.enter)="open(row)">
                  <td><b>{{ row.name }}</b><span class="crm-sub">{{ subline(row) }}</span></td>
                  @if (send(row); as s) {
                    <td><gggs-crm-chip [label]="stateLabel[s.state]" [tone]="stateTone[s.state]" /></td>
                    <td>{{ s.audienceName ?? '—' }}@if (s.total) {<span class="crm-sub">{{ s.total }} people</span>}</td>
                    <td>@if (s.total) {<div class="mk-bar"><i [style.width.%]="(s.sent / s.total) * 100"></i></div><span class="crm-sub">{{ s.sent }} of {{ s.total }}</span>} @else {<span class="crm-sub">—</span>}</td>
                    <td class="crm-r">{{ s.sent ? pct(s.opened, s.sent) : '—' }}</td>
                    <td class="crm-r">{{ s.sent ? pct(s.clicked, s.sent) : '—' }}</td>
                  } @else {
                    <td><gggs-crm-chip [label]="row.type === 'Email' ? 'Draft' : row.status" [tone]="row.type === 'Email' ? '' : tones[row.status]" /></td>
                    <td>{{ row.type === 'Email' ? '—' : typeLabel[row.type] }}</td>
                    <td><span class="crm-sub">{{ row.type === 'Email' ? '—' : row.leads + ' leads' }}</span></td>
                    <td class="crm-r">—</td>
                    <td class="crm-r">—</td>
                  }
                </tr>
              } @empty {
                <tr><td colspan="6" class="crm-empty">No campaigns here yet.</td></tr>
              }
            </tbody>
          </table>
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="6" />
      }
    </div>
    <gggs-form-dialog [(visible)]="creating" title="New campaign" saveLabel="Continue" [busy]="busy()" [error]="formError()" (save)="create()">
      <label class="field"><span class="field__label field__label--required">Name</span><input type="text" maxlength="200" [(ngModel)]="name" name="name" placeholder="December newsletter" /></label>
      <div class="mk-pick" style="margin-top: 0.75rem">
        <button type="button" class="mk-opt" [attr.aria-pressed]="kind() === 'Email'" (click)="kind.set('Email')"><b>Send an email</b><small>To a list of people, and see who opened it</small></button>
        <button type="button" class="mk-opt" [attr.aria-pressed]="kind() === 'Event'" (click)="kind.set('Event')"><b>Event or webinar</b><small>Record it and count the leads it brings in</small></button>
      </div>
    </gggs-form-dialog>
  `,
})
export class CrmCampaignsPage {
  private readonly crm = inject(CrmApi);
  private readonly api = inject(MarketingApi);
  private readonly router = inject(Router);
  protected readonly canManage = inject(PermissionStore).has('crm.campaign.manage');
  protected readonly filters = FILTERS;
  protected readonly tones = CAMPAIGN_TONE;
  protected readonly typeLabel = CAMPAIGN_TYPE_LABEL;
  protected readonly stateLabel = SEND_STATE_LABEL;
  protected readonly stateTone = SEND_STATE_TONE;
  protected readonly list = signal<CampaignList | null>(null);
  protected readonly summary = signal<MarketingSummary | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly filter = signal<Filter>('All');
  protected readonly search = signal('');
  protected readonly creating = signal(false);
  protected readonly kind = signal<'Email' | 'Event'>('Email');
  protected readonly busy = signal(false);
  protected readonly formError = signal<string | null>(null);
  protected name = '';

  private readonly sends = computed(() => new Map((this.summary()?.campaigns ?? []).map((row) => [row.campaignId, row])));
  protected readonly leads = computed(() => (this.list()?.items ?? []).reduce((sum, row) => sum + row.leads, 0));
  protected readonly pipeline = computed(() => (this.list()?.items ?? []).reduce((sum, row) => sum + row.pipeline, 0));
  protected readonly shown = computed(() => {
    const term = this.search().trim().toLowerCase();
    const filter = this.filter();
    return (this.list()?.items ?? []).filter((row) => {
      if (term && !row.name.toLowerCase().includes(term)) {
        return false;
      }

      if (filter === 'All') {
        return true;
      }

      if (filter === 'Events') {
        return row.type !== 'Email';
      }

      return row.type === 'Email' && (this.sends().get(row.id)?.state ?? 'Draft') === filter;
    });
  });

  constructor() {
    Promise.all([this.crm.campaigns(), this.api.summary()]).then(
      ([list, summary]) => {
        this.list.set(list);
        this.summary.set(summary);
      },
      (error: unknown) => this.error.set(errorText(error, 'The campaigns could not be loaded.')),
    );
  }

  protected send(row: CampaignRow): CampaignSendRow | null {
    return row.type === 'Email' ? (this.sends().get(row.id) ?? null) : null;
  }

  protected subline(row: CampaignRow): string {
    const send = this.send(row);
    if (row.type !== 'Email') {
      return [this.typeLabel[row.type], row.startOn ? shortDate(row.startOn) : null].filter(Boolean).join(' · ');
    }

    if (!send || send.state === 'Draft') {
      return 'Draft';
    }

    if (send.state === 'Scheduled' && send.sendAt) {
      return `Goes out ${this.time(send.sendAt)}`;
    }

    const started = send.startedAt ? `Started ${this.time(send.startedAt)}` : '';
    return send.timing === 'Spread' ? `${started} · ${send.perDay} a day` : started;
  }

  protected open(row: CampaignRow): void {
    void this.router.navigate(['/crm/campaigns', row.id]);
  }

  protected openNew(): void {
    this.name = '';
    this.kind.set('Email');
    this.formError.set(null);
    this.creating.set(true);
  }

  protected async create(): Promise<void> {
    if (!this.name.trim()) {
      this.formError.set('Give the campaign a name.');
      return;
    }

    this.busy.set(true);
    try {
      const saved = await this.crm.saveCampaign(null, {
        name: this.name.trim(), type: this.kind(), status: 'Planned', ownerEmployeeId: null, startOn: null, endOn: null, budget: 0, reached: 0, opened: 0, clicked: 0, description: null,
      });
      this.crm.forgetOptions();
      this.creating.set(false);
      await this.router.navigate(['/crm/campaigns', saved.row.id]);
    } catch (error) {
      this.formError.set(errorText(error, 'The campaign could not be created.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected rate(value: number | undefined): string {
    const sent = this.summary()?.sent30 ?? 0;
    return sent ? this.pct(value ?? 0, sent) : '—';
  }

  protected pct(value: number, of: number): string {
    return `${Math.round((value / of) * 1000) / 10}%`;
  }

  protected cash(value: number, currency: string): string {
    return money(value, currency);
  }

  private time(local: string): string {
    // A local time without a zone: as a Date it stays the viewer's own wall-clock time.
    return dateTime(new Date(local), SHORT_DATE_TIME);
  }
}

/** One campaign: an email campaign's four steps or its results, or an event and what it brought in. */
@Component({
  selector: 'gggs-crm-campaign-page',
  imports: [RouterLink, Skeleton, CrmChip, CrmCampaignDialog, CampaignWizard, CampaignResults],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-doc.css', './styles/crm-mkt.css', './styles/crm-mkt2.css'],
  template: `
    <div class="crm">
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (detail(); as d) {
        <div class="crm-head">
          <div>
            <a class="crm-sub" routerLink="/crm/campaigns">← Campaigns</a>
            <h1>{{ d.row.name }}
              @if (message(); as m) {
                <gggs-crm-chip [label]="stateLabel[m.state]" [tone]="stateTone[m.state]" />
              } @else {
                <gggs-crm-chip [label]="d.row.status" [tone]="tones[d.row.status]" />
              }
            </h1>
            <p>{{ headline() }}</p>
          </div>
          <div class="crm-acts">
            @if (started() && canManage) {
              @if (message()?.state === 'Sending') {
                <button type="button" class="btn" (click)="results()?.act('pause')">Pause</button>
              }
              @if (message()?.state === 'Paused') {
                <button type="button" class="btn btn--primary" (click)="results()?.act('resume')">Resume</button>
              }
              @if (message()?.state === 'Sending' || message()?.state === 'Paused') {
                <button type="button" class="btn btn--ghost" (click)="results()?.askStop()">Stop</button>
              }
            }
            @if (started()) {
              <button type="button" class="btn" (click)="results()?.openEmail()">View email</button>
              @if (canManage) {
                <button type="button" class="btn" (click)="results()?.duplicate()">Duplicate</button>
              }
            }
            @if (!isEmail() && canManage) {
              <button type="button" class="btn" (click)="dialog.open(d.row, reload)"><i class="pi pi-pencil" aria-hidden="true"></i> Edit</button>
            }
          </div>
        </div>
        @if (isEmail()) {
          @if (message(); as m) {
            @if (started()) {
              <gggs-crm-campaign-results [view]="m" [detail]="d" (changed)="message.set($event)" />
            } @else {
              <gggs-crm-campaign-wizard [view]="m" (saved)="message.set($event)" />
            }
          } @else {
            <gggs-skeleton [lines]="6" />
          }
        } @else {
          <div class="crm-kpis">
            <div class="crm-card crm-kpi"><span>Leads</span><b>{{ d.row.leads }}</b></div>
            <div class="crm-card crm-kpi"><span>Deals</span><b>{{ d.row.deals }}</b></div>
            <div class="crm-card crm-kpi"><span>Pipeline</span><b>{{ cash(d.row.pipeline, d.currency) }}</b></div>
            <div class="crm-card crm-kpi"><span>Spent</span><b>{{ cash(d.row.budget, d.currency) }}</b></div>
            <div class="crm-card crm-kpi"><span>Cost per lead</span><b>{{ d.row.leads ? full(d.row.budget / d.row.leads, d.currency) : '—' }}</b></div>
          </div>
          <p class="crm-note">A lead counts here when “Campaign” on the lead is this {{ typeLabel[d.row.type].toLowerCase() }}. To invite people, create an email campaign and pick a list.</p>
          <div class="crm-g2">
            <section class="crm-card">
              <h3>Leads</h3>
              @for (lead of d.leads; track lead.id) {
                <a class="crm-mini" [routerLink]="['/crm/leads', lead.id]"><b>{{ lead.name }} <gggs-crm-chip [label]="leadLabel[lead.status]" [tone]="leadTone[lead.status]" /></b><span class="crm-sub">{{ lead.title ?? '' }} · {{ lead.companyName ?? '' }}</span></a>
              } @empty {
                <p class="crm-hint">No leads name this campaign yet.</p>
              }
            </section>
            <section class="crm-card">
              <h3>Deals</h3>
              @for (deal of d.deals; track deal.id) {
                <a class="crm-mini" [routerLink]="['/crm/pipeline', deal.id]"><b>{{ deal.name }} <span>{{ cash(deal.amount, deal.currency) }}</span></b><span class="crm-sub">{{ deal.companyName }} · {{ deal.stageName }}</span></a>
              } @empty {
                <p class="crm-hint">No deals yet.</p>
              }
            </section>
          </div>
        }
      } @else if (!error()) {
        <gggs-skeleton [lines]="8" />
      }
    </div>
    <gggs-crm-campaign-dialog #dialog />
  `,
})
export class CrmCampaignPage {
  private readonly crm = inject(CrmApi);
  private readonly api = inject(MarketingApi);
  readonly id = input.required<string>();
  protected readonly canManage = inject(PermissionStore).has('crm.campaign.manage');
  protected readonly tones = CAMPAIGN_TONE;
  protected readonly typeLabel = CAMPAIGN_TYPE_LABEL;
  protected readonly stateLabel = SEND_STATE_LABEL;
  protected readonly stateTone = SEND_STATE_TONE;
  protected readonly leadLabel = LEAD_LABEL;
  protected readonly leadTone = LEAD_TONE;
  protected readonly detail = signal<CampaignDetail | null>(null);
  protected readonly message = signal<MessageView | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly results = viewChild(CampaignResults);
  protected readonly reload = (detail: CampaignDetail): void => this.detail.set(detail);
  protected readonly isEmail = computed(() => this.detail()?.row.type === 'Email');
  protected readonly started = computed(() => {
    const state = this.message()?.state;
    return !!state && state !== 'Draft' && state !== 'Scheduled';
  });

  protected readonly headline = computed(() => {
    const d = this.detail();
    const m = this.message();
    if (!d) {
      return '';
    }

    if (!this.isEmail()) {
      return [this.typeLabel[d.row.type], d.row.startOn ? shortDate(d.row.startOn) : null, d.row.description].filter(Boolean).join(' · ');
    }

    if (!m || m.state === 'Draft') {
      return 'Email campaign · saved as a draft';
    }

    return [m.audienceName, m.startedAt ? `started ${new Date(m.startedAt).toLocaleDateString('en-IN', { day: 'numeric', month: 'short' })}` : null, m.timing === 'Spread' ? `${m.perDay} a day` : null].filter(Boolean).join(' · ');
  });

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => this.load(id));
    });
  }

  protected cash(value: number, currency: string): string {
    return money(value, currency);
  }

  protected full(value: number, currency: string): string {
    return fullMoney(value, currency);
  }

  private async load(id: string): Promise<void> {
    this.detail.set(null);
    this.message.set(null);
    this.error.set(null);
    try {
      const detail = await this.crm.campaign(id);
      this.detail.set(detail);
      if (detail.row.type === 'Email') {
        this.message.set(await this.api.message(id));
      }
    } catch (error) {
      this.error.set(errorText(error, 'The campaign could not be loaded.'));
    }
  }
}
