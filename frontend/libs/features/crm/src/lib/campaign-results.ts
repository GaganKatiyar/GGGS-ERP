import { ChangeDetectionStrategy, Component, DestroyRef, ViewEncapsulation, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { FormDialog } from '@gggs/shared/ui';
import type { CampaignDetail } from './crm-models';
import { CrmChip, errorText, money } from './crm-shared';
import { EmailPreview } from './email-editor';
import { MarketingApi } from './marketing-api';
import type { MessageView, RecipientPage, RecipientRow } from './marketing-models';

const SHOWS = [
  { key: '', label: 'All' },
  { key: 'opened', label: 'Opened' },
  { key: 'clicked', label: 'Clicked' },
  { key: 'notopened', label: 'Not opened' },
  { key: 'waiting', label: 'Waiting' },
  { key: 'unsubscribed', label: 'Unsubscribed' },
  { key: 'failed', label: 'Failed' },
  { key: 'skipped', label: 'Skipped' },
] as const;

/** A campaign that has gone (or is going): how far it got, who opened and clicked, and what happened to each email. */
@Component({
  selector: 'gggs-crm-campaign-results',
  imports: [FormsModule, FormDialog, CrmChip, EmailPreview],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  template: `
    @if (error()) {
      <p class="alert alert--danger" role="alert">{{ error() }}</p>
    }
    @if (view().counts.notSent > 0) {
      <p class="crm-note crm-note--warn">{{ view().counts.notSent }} emails were only written to the server log because no mail connection was set up. Set one up in Studio › Email senders, then use “Try again”.</p>
    }
    <section class="crm-card">
      <div class="mk-row"><b>{{ view().counts.sent }} of {{ goingTo() }} sent</b><span class="crm-sub">{{ progressText() }}</span></div>
      <div class="mk-bar mk-bar--big"><i [style.width.%]="share()"></i></div>
    </section>
    <div class="crm-kpis">
      <div class="crm-card crm-kpi"><span>Opened</span><b>{{ rate(view().counts.opened) }}</b><span>{{ view().counts.opened }} people</span></div>
      <div class="crm-card crm-kpi"><span>Clicked</span><b>{{ rate(view().counts.clicked) }}</b><span>{{ view().counts.clicked }} people</span></div>
      <div class="crm-card crm-kpi"><span>Unsubscribed</span><b>{{ view().counts.unsubscribed }}</b></div>
      <div class="crm-card crm-kpi"><span>Failed</span><b>{{ view().counts.failed + view().counts.notSent }}</b>
        @if (canManage && view().counts.failed + view().counts.notSent > 0 && view().state !== 'Stopped') {
          <button type="button" class="btn btn--link" [disabled]="busy()" (click)="act('retry')">Try again</button>
        }
      </div>
      @if (detail(); as d) {
        <div class="crm-card crm-kpi"><span>Leads</span><b>{{ d.row.leads }}</b><span>{{ cash(d.row.pipeline, d.currency) }} pipeline</span></div>
      }
    </div>
    <div class="crm-filters">
      @for (item of shows; track item.key) {
        <button type="button" class="crm-pill" [attr.aria-pressed]="show() === item.key" (click)="filter(item.key)">{{ item.label }}</button>
      }
      <input class="grow" type="search" placeholder="Search name, email or company" [ngModel]="search()" (ngModelChange)="find($event)" aria-label="Search people" />
    </div>
    <div class="table-wrap">
      <table class="table crm-table">
        <thead><tr><th>Person</th><th>Status</th><th>Sent</th><th>What happened</th></tr></thead>
        <tbody>
          @for (row of page()?.items ?? []; track row.id) {
            <tr>
              <td>{{ row.name ?? '—' }}<span class="crm-sub">{{ row.email }}{{ row.company ? ' · ' + row.company : '' }}</span></td>
              <td><gggs-crm-chip [label]="label(row)" [tone]="tone(row)" /></td>
              <td>{{ time(row.sentAt) }}</td>
              <td class="crm-sub">{{ happened(row) }}</td>
            </tr>
          } @empty {
            <tr><td colspan="4" class="crm-empty">Nobody here.</td></tr>
          }
        </tbody>
      </table>
    </div>
    @if (pages() > 1) {
      <div class="mk-row">
        <span class="crm-sub">Page {{ pageNumber() }} of {{ pages() }} · {{ page()?.total }} people</span>
        <div class="crm-acts">
          <button type="button" class="btn btn--sm" [disabled]="pageNumber() <= 1" (click)="pageNumber.set(pageNumber() - 1)">Previous</button>
          <button type="button" class="btn btn--sm" [disabled]="pageNumber() >= pages()" (click)="pageNumber.set(pageNumber() + 1)">Next</button>
        </div>
      </div>
    }
    <gggs-form-dialog [(visible)]="showing" title="The email" saveLabel="Close" size="lg" (save)="showing.set(false)">
      <gggs-crm-email-preview [subject]="view().subject" [previewText]="view().previewText" [body]="view().bodyHtml" [fromName]="view().sender.fromName" [fromAddress]="view().sender.fromAddress" footer="Your company address" />
    </gggs-form-dialog>
    <gggs-form-dialog [(visible)]="stopping" title="Stop this campaign for good?" saveLabel="Stop it" [danger]="true" [busy]="busy()" (save)="act('stop')">
      <p>Everyone who has not had it yet never will. The list still shows who got it.</p>
    </gggs-form-dialog>
  `,
})
export class CampaignResults {
  private readonly api = inject(MarketingApi);
  private readonly router = inject(Router);
  readonly view = input.required<MessageView>();
  readonly detail = input<CampaignDetail | null>(null);
  readonly changed = output<MessageView>();
  protected readonly canManage = inject(PermissionStore).has('crm.campaign.manage');
  protected readonly shows = SHOWS;
  protected readonly show = signal('');
  protected readonly search = signal('');
  protected readonly pageNumber = signal(1);
  protected readonly page = signal<RecipientPage | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly showing = signal(false);
  protected readonly stopping = signal(false);
  protected readonly pages = computed(() => {
    const page = this.page();
    return page ? Math.max(1, Math.ceil(page.total / page.pageSize)) : 1;
  });

  protected readonly goingTo = computed(() => Math.max(0, this.view().counts.total - this.view().willSkip));
  protected readonly share = computed(() => (this.goingTo() ? Math.min(100, (this.view().counts.sent / this.goingTo()) * 100) : 0));
  protected readonly progressText = computed(() => {
    const view = this.view();
    if (view.state === 'Paused') {
      return 'Paused: nothing more goes until you resume.';
    }

    if (view.state === 'Stopped') {
      return 'Stopped.';
    }

    if (view.state === 'Sent') {
      return view.finishedAt ? `Finished ${this.time(view.finishedAt)}` : 'Finished';
    }

    return view.nextBatchAt ? `Next ${view.perDay} go ${this.time(view.nextBatchAt)}` : 'Sending now';
  });

  private searchTimer: ReturnType<typeof setTimeout> | null = null;

  constructor() {
    effect(() => {
      const id = this.view().campaignId;
      // A fresh view (the 15-second look) reloads the list too, so new opens show.
      void this.view().counts;
      const show = this.show();
      const search = this.search();
      const page = this.pageNumber();
      untracked(() => this.load(id, show, search, page));
    });
    // While it is going, the numbers move: look again every 15 seconds.
    const timer = setInterval(() => {
      const view = this.view();
      if (view.state === 'Sending') {
        this.api.message(view.campaignId).then((fresh) => this.changed.emit(fresh), () => undefined);
      }
    }, 15000);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  /** The page's buttons: pause, resume, stop, try again. */
  async act(action: 'pause' | 'resume' | 'stop' | 'retry'): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      this.changed.emit(await this.api.act(this.view().campaignId, action));
      this.stopping.set(false);
    } catch (error) {
      this.error.set(errorText(error, 'That did not work.'));
    } finally {
      this.busy.set(false);
    }
  }

  openEmail(): void {
    this.showing.set(true);
  }

  askStop(): void {
    this.stopping.set(true);
  }

  async duplicate(): Promise<void> {
    this.busy.set(true);
    try {
      const created = await this.api.duplicate(this.view().campaignId);
      await this.router.navigate(['/crm/campaigns', created.id]);
    } catch (error) {
      this.error.set(errorText(error, 'The campaign could not be duplicated.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected filter(key: string): void {
    this.show.set(key);
    this.pageNumber.set(1);
  }

  protected find(text: string): void {
    if (this.searchTimer) {
      clearTimeout(this.searchTimer);
    }

    this.searchTimer = setTimeout(() => {
      this.search.set(text);
      this.pageNumber.set(1);
    }, 300);
  }

  protected rate(value: number): string {
    const sent = this.view().counts.sent;
    return sent ? `${Math.round((value / sent) * 1000) / 10}%` : '—';
  }

  protected cash(value: number, currency: string): string {
    return money(value, currency);
  }

  protected label(row: RecipientRow): string {
    if (row.unsubscribedAt) {
      return 'Unsubscribed';
    }

    if (row.clickedAt) {
      return 'Clicked';
    }

    if (row.openedAt) {
      return 'Opened';
    }

    return ({ Waiting: 'Waiting', Queued: 'Waiting', Sending: 'Sending', Sent: 'Not opened', NotSent: 'Not sent', Failed: 'Failed', Skipped: 'Skipped' } as const)[row.status];
  }

  protected tone(row: RecipientRow): string {
    if (row.unsubscribedAt) {
      return 'warn';
    }

    if (row.clickedAt) {
      return 'ok';
    }

    if (row.openedAt) {
      return 'info';
    }

    return ({ Waiting: '', Queued: '', Sending: 'info', Sent: '', NotSent: 'warn', Failed: 'bad', Skipped: 'warn' } as const)[row.status];
  }

  protected happened(row: RecipientRow): string {
    const parts: string[] = [];
    if (row.opens) {
      parts.push(`${row.opens} open${row.opens === 1 ? '' : 's'}`);
    }

    if (row.clicks) {
      parts.push(`${row.clicks} click${row.clicks === 1 ? '' : 's'}`);
    }

    if (row.unsubscribedAt) {
      parts.push(`unsubscribed ${this.time(row.unsubscribedAt)}`);
    }

    if (row.note) {
      parts.push(row.note);
    }

    return parts.join(' · ') || '—';
  }

  protected time(local: string | null | undefined): string {
    return local ? new Date(local).toLocaleString('en-IN', { day: 'numeric', month: 'short', hour: 'numeric', minute: '2-digit' }) : '—';
  }

  private load(id: string, show: string, search: string, page: number): void {
    this.api.recipients(id, show, search, page).then(
      (result) => this.page.set(result),
      (error: unknown) => this.error.set(errorText(error, 'The list of people could not be loaded.')),
    );
  }
}
