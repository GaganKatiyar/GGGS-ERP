import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { SessionStore } from '@gggs/core/auth';
import { HelpdeskApi } from '@gggs/shared/experience';
import type { TicketItem } from '@gggs/shared/models';
import { PageHeader, SidePanel, Skeleton } from '@gggs/shared/ui';
import { STATUS_TONE, isOpen, message, statusLabel } from './helpdesk-shared';
import { RaisePanel } from './raise-panel';

/** One's own tickets: what waits for one's approval, then a plain list with the next step for each. */
@Component({
  selector: 'gggs-my-tickets-page',
  imports: [DatePipe, RouterLink, PageHeader, Skeleton, RaisePanel, SidePanel],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./hd-base.css'],
  styles: `
    :host { display: grid; gap: var(--gggs-space-4, 1.25rem); }
    .hd-approvals { padding: 0 1rem; }
    .hd-approval { display: flex; flex-wrap: wrap; gap: 0.75rem; align-items: center; padding: 0.75rem 0; border-block-end: 1px solid var(--gggs-color-border); }
    .hd-approval:last-child { border-block-end: 0; }
    .hd-approval > div { flex: 1 1 18rem; min-width: 0; }
    .hd-approval a { font-weight: 500; color: inherit; text-decoration: none; }
    .hd-bar { justify-content: space-between; }
    .hd-bar .hd-search { flex: 0 1 20rem; }
    .hd-next--you { color: var(--gggs-color-text); font-weight: 500; }
    .field__error { font-size: 0.75rem; color: var(--gggs-color-danger); }
  `,
  template: `
    <gggs-page-header title="My tickets" subtitle="Requests you raised or that were raised for you.">
      <button type="button" class="btn btn--primary" (click)="raiseOpen.set(true)"><i class="pi pi-plus" aria-hidden="true"></i> Raise ticket</button>
    </gggs-page-header>

    @if (approvals().length) {
      <section class="hd-panel">
        <div class="hd-panel__head"><h2>Waiting for your approval</h2><span class="hd-meta">{{ approvals().length }} {{ approvals().length === 1 ? 'request' : 'requests' }}</span></div>
        <div class="hd-approvals">
          @for (ticket of approvals(); track ticket.id) {
            <div class="hd-approval">
              <div>
                <a [routerLink]="['/me/tickets', ticket.id]">{{ ticket.subject }}</a>
                <span class="hd-meta">{{ ticket.requesterName }} · {{ ticket.categoryName }}{{ ticket.requestTypeName ? ' / ' + ticket.requestTypeName : '' }} · {{ ticket.number }} · {{ ticket.createdDate | date: 'd MMM' }}</span>
              </div>
              <button type="button" class="btn btn--sm" (click)="startDecline(ticket)">Decline</button>
              <button type="button" class="btn btn--sm btn--primary" [disabled]="busy()" (click)="approve(ticket)">Approve</button>
            </div>
          }
        </div>
      </section>
    }

    <section class="hd-panel">
      <div class="hd-filters hd-bar">
        <div class="hd-seg" role="group" aria-label="Show">
          <button type="button" [attr.aria-pressed]="view() === 'open'" (click)="view.set('open')">Open · {{ openCount() }}</button>
          <button type="button" [attr.aria-pressed]="view() === 'closed'" (click)="view.set('closed')">Closed · {{ closedCount() }}</button>
        </div>
        <input class="hd-search" type="search" placeholder="Search my tickets" aria-label="Search my tickets" [value]="search()" (input)="search.set($any($event.target).value)" />
      </div>
      @if (loaded()) {
        <div class="hd-table-wrap">
          <table class="hd-table">
            <thead><tr><th>Ticket</th><th>Type / sub type</th><th>Status</th><th>Assigned to</th><th>Next step</th><th>Raised</th></tr></thead>
            <tbody>
              @for (ticket of rows(); track ticket.id) {
                <tr class="hd-row" tabindex="0" (click)="open(ticket.id)" (keydown.enter)="open(ticket.id)">
                  <td><a class="hd-subject" [routerLink]="['/me/tickets', ticket.id]" (click)="$event.stopPropagation()">{{ ticket.subject }}</a><span class="hd-sub hd-num">{{ ticket.number }}{{ ticket.requesterEmployeeId !== me ? ' · for ' + ticket.requesterName : '' }}</span></td>
                  <td>{{ ticket.categoryName }}<span class="hd-sub">{{ ticket.requestTypeName ?? '—' }}</span></td>
                  <td><span [class]="'hd-status hd-status--' + tone[ticket.status]">{{ statusLabel(ticket.status) }}</span></td>
                  <td>{{ ticket.assigneeName ?? '' }}@if (!ticket.assigneeName) {<span class="hd-sub">Not assigned yet</span>}</td>
                  <td [class.hd-next--you]="ticket.status === 'WaitingOnRequester' || ticket.status === 'Resolved'" [class.hd-meta]="!(ticket.status === 'WaitingOnRequester' || ticket.status === 'Resolved')">{{ next(ticket) }}</td>
                  <td class="hd-num hd-meta">{{ ticket.createdDate | date: 'd MMM' }}</td>
                </tr>
              } @empty {
                <tr><td colspan="6" class="hd-empty">{{ view() === 'open' ? 'Nothing open. Raise a ticket when you need help.' : 'No closed tickets yet.' }}</td></tr>
              }
            </tbody>
          </table>
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="5" />
      }
      @if (error()) {
        <p class="alert alert--danger" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i><span>{{ error() }}</span></p>
      }
    </section>

    <gggs-hd-raise-panel [(visible)]="raiseOpen" [presetSubject]="preset().subject" [presetDescription]="preset().description" (raised)="open($event)" />

    <gggs-side-panel [visible]="!!declining()" (visibleChange)="!$event && declining.set(null)" title="Decline request" [subtitle]="declining()?.subject ?? ''" saveLabel="Decline" [danger]="true" [busy]="busy()" [error]="formError()" (save)="decline()">
      <label class="field">
        <span class="field__label">Why are you not approving it? <b class="hd-req">*</b></span>
        <textarea rows="4" maxlength="500" [value]="note()" (input)="note.set($any($event.target).value)"></textarea>
        <span class="field__hint">The ticket is cancelled and {{ declining()?.requesterName }} sees your reason.</span>
      </label>
    </gggs-side-panel>
  `,
})
export class MyTicketsPage {
  private readonly api = inject(HelpdeskApi);
  private readonly router = inject(Router);

  protected readonly me = inject(SessionStore).user()?.employeeId ?? null;
  protected readonly tone = STATUS_TONE;
  protected readonly statusLabel = statusLabel;

  protected readonly tickets = signal<readonly TicketItem[]>([]);
  protected readonly approvals = signal<readonly TicketItem[]>([]);
  protected readonly loaded = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly formError = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly view = signal<'open' | 'closed'>('open');
  protected readonly search = signal('');
  protected readonly raiseOpen = signal(false);
  protected readonly preset = signal<{ subject: string | null; description: string | null }>({ subject: null, description: null });
  protected readonly declining = signal<TicketItem | null>(null);
  protected readonly note = signal('');

  private readonly isCurrent = (ticket: TicketItem) => isOpen(ticket.status) || ticket.status === 'Resolved';
  protected readonly openCount = computed(() => this.tickets().filter(this.isCurrent).length);
  protected readonly closedCount = computed(() => this.tickets().length - this.openCount());
  protected readonly rows = computed(() => {
    const term = this.search().trim().toLowerCase();
    const current = this.view() === 'open';
    return this.tickets().filter((ticket) => this.isCurrent(ticket) === current && (!term || `${ticket.number} ${ticket.subject}`.toLowerCase().includes(term)));
  });

  constructor() {
    const route = inject(ActivatedRoute).snapshot;
    // Handed over from the help assistant (?raise=...), or opened at /me/tickets/new: the form opens straight away.
    const question = route.queryParamMap.get('raise')?.trim() || route.queryParamMap.get('subject')?.trim();
    if (question) {
      this.preset.set({ subject: question, description: route.queryParamMap.get('raise') ? `I asked the help assistant: "${question}" and it had no answer.` : null });
    }

    if (question || route.data['raise']) {
      queueMicrotask(() => this.raiseOpen.set(true));
    }

    this.load();
  }

  protected next(ticket: TicketItem): string {
    switch (ticket.status) {
      case 'PendingApproval':
        return `Waiting for ${ticket.approverName ?? 'approval'}`;
      case 'Open':
        return ticket.assigneeName ? `First reply from ${ticket.assigneeName}` : `Waiting for ${ticket.teamName ?? 'the team'} to pick it up`;
      case 'InProgress':
        return `${ticket.assigneeName ?? 'The team'} is working on it`;
      case 'WaitingOnRequester':
        return 'Your reply is needed';
      case 'Resolved':
        return 'Confirm the fix or reopen';
      case 'Cancelled':
        return ticket.approval === 'Rejected' ? 'Not approved' : 'Cancelled';
      default:
        return ticket.satisfactionRating ? `Closed · rated ${ticket.satisfactionRating} / 5` : 'Closed';
    }
  }

  protected open(id: string): void {
    void this.router.navigate(['/me/tickets', id]);
  }

  protected startDecline(ticket: TicketItem): void {
    this.note.set('');
    this.formError.set(null);
    this.declining.set(ticket);
  }

  protected async approve(ticket: TicketItem): Promise<void> {
    this.busy.set(true);
    try {
      await this.api.decide(ticket.id, true, null);
      this.load();
    } catch (error) {
      this.error.set(message(error, 'The request could not be approved.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected async decline(): Promise<void> {
    const ticket = this.declining();
    if (!ticket) {
      return;
    }

    if (!this.note().trim()) {
      this.formError.set('Say why you are not approving it.');
      return;
    }

    this.busy.set(true);
    try {
      await this.api.decide(ticket.id, false, this.note());
      this.declining.set(null);
      this.load();
    } catch (error) {
      this.formError.set(message(error, 'The request could not be declined.'));
    } finally {
      this.busy.set(false);
    }
  }

  private load(): void {
    this.api.mine().then(
      (tickets) => {
        this.tickets.set(tickets);
        this.loaded.set(true);
      },
      (error: unknown) => this.error.set(message(error, 'Your tickets could not be loaded.')),
    );
    this.api.approvals().then((tickets) => this.approvals.set(tickets), () => undefined);
  }
}
