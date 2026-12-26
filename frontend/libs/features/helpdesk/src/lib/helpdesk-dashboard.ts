import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { SessionStore } from '@gggs/core/auth';
import { PermissionStore } from '@gggs/core/permissions';
import { HelpdeskApi } from '@gggs/shared/experience';
import type { HelpdeskCategoryItem, HelpdeskDashboard, TicketItem, TicketStatus } from '@gggs/shared/models';
import { PageHeader, Skeleton } from '@gggs/shared/ui';
import { STATUS_TONE, isOpen, message, slaState, statusLabel } from './helpdesk-shared';
import { RaisePanel } from './raise-panel';

type QueueTab = 'mine' | 'teams' | 'unassigned' | 'overdue' | 'all';

const OPEN_STATUSES: readonly TicketStatus[] = ['Open', 'PendingApproval', 'InProgress', 'WaitingOnRequester'];
const PAGE = 25;

/** The helpdesk queue: a strip of counts, the queues to work, and one plain list, most urgent first. */
@Component({
  selector: 'gggs-helpdesk-page',
  imports: [DatePipe, RouterLink, PageHeader, Skeleton, RaisePanel],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./hd-base.css'],
  styles: `
    :host { display: grid; gap: var(--gggs-space-4, 1.25rem); }
    .hd-stats { display: grid; grid-template-columns: repeat(auto-fit, minmax(9rem, 1fr)); }
    .hd-stat { padding: 0.85rem 1.1rem; border-inline-end: 1px solid var(--gggs-color-border); }
    .hd-stat:last-child { border-inline-end: 0; }
    .hd-stat span { display: block; font-size: 0.75rem; color: var(--gggs-color-text-muted); }
    .hd-stat b { display: block; margin-top: 0.1rem; font-size: 1.25rem; font-weight: 600; font-variant-numeric: tabular-nums; }
    .hd-stat b.hd-crit { color: var(--gggs-color-danger); }
    .hd-foot { display: flex; justify-content: space-between; align-items: center; gap: 0.5rem; flex-wrap: wrap; padding: 0.6rem 0.75rem; }
    @media (max-width: 40rem) { .hd-stat { border-inline-end: 0; border-block-end: 1px solid var(--gggs-color-border); } }
  `,
  template: `
    <gggs-page-header title="Helpdesk" subtitle="Tickets for the types you work on.">
      @if (canSetUp) {
        <a class="btn" routerLink="/helpdesk/setup">Setup</a>
      }
      <button type="button" class="btn btn--primary" (click)="raiseOpen.set(true)"><i class="pi pi-plus" aria-hidden="true"></i> Raise ticket</button>
    </gggs-page-header>

    @if (dashboard(); as d) {
      <div class="hd-panel hd-stats">
        <div class="hd-stat"><span>Open</span><b>{{ d.open }}</b></div>
        <div class="hd-stat"><span>Unassigned</span><b>{{ d.unassigned }}</b></div>
        <div class="hd-stat"><span>Overdue</span><b [class.hd-crit]="overdueCount() > 0">{{ overdueCount() }}</b></div>
        <div class="hd-stat"><span>Due today</span><b>{{ d.dueToday ?? 0 }}</b></div>
        <div class="hd-stat"><span>Waiting for approval</span><b>{{ d.pendingApproval ?? 0 }}</b></div>
        <div class="hd-stat"><span>Avg. resolution</span><b>{{ (d.averageResolutionHours ?? null) !== null ? d.averageResolutionHours + ' h' : '—' }}</b></div>
        <div class="hd-stat"><span>Satisfaction</span><b>{{ (d.averageSatisfaction ?? null) !== null ? d.averageSatisfaction + ' / 5' : '—' }}</b></div>
      </div>
    } @else if (!error()) {
      <gggs-skeleton [lines]="2" />
    }

    <section class="hd-panel">
      <div class="hd-tabs" role="tablist" aria-label="Queues">
        @for (item of tabs(); track item.key) {
          <button type="button" role="tab" [attr.aria-selected]="tab() === item.key" (click)="tab.set(item.key); limit.set(page)">{{ item.label }}<small>{{ item.count }}</small></button>
        }
      </div>
      <div class="hd-filters">
        <input class="hd-search" type="search" placeholder="Search ticket no., subject or requester" aria-label="Search tickets" [value]="search()" (input)="search.set($any($event.target).value)" />
        <select aria-label="Type" [value]="typeFilter()" (change)="typeFilter.set($any($event.target).value); subFilter.set('')">
          <option value="">All types</option>
          @for (type of types(); track type.id) { <option [value]="type.id" [selected]="type.id === typeFilter()">{{ type.name }}</option> }
        </select>
        <select aria-label="Sub type" [value]="subFilter()" [disabled]="!typeFilter()" (change)="subFilter.set($any($event.target).value)">
          <option value="">All sub types</option>
          @for (sub of subTypes(); track sub.id) { <option [value]="sub.id" [selected]="sub.id === subFilter()">{{ sub.name }}</option> }
        </select>
        <select aria-label="Priority" [value]="priority()" (change)="priority.set($any($event.target).value)">
          <option value="">All</option>
          <option>Urgent</option><option>High</option><option>Medium</option><option>Low</option>
        </select>
        <select aria-label="Status" [value]="statusFilter()" (change)="statusFilter.set($any($event.target).value)">
          <option value="open">Open statuses</option>
          <option value="">All statuses</option>
          @for (status of statuses; track status) { <option [value]="status" [selected]="status === statusFilter()">{{ statusLabel(status) }}</option> }
        </select>
      </div>
      <div class="hd-table-wrap">
        <table class="hd-table">
          <thead><tr><th>Ticket</th><th>Type / sub type</th><th>Requester</th><th>Priority</th><th>Status</th><th>Assigned to</th><th>SLA</th><th>Raised</th></tr></thead>
          <tbody>
            @for (row of shown(); track row.ticket.id) {
              <tr class="hd-row" tabindex="0" (click)="open(row.ticket)" (keydown.enter)="open(row.ticket)">
                <td><a class="hd-subject" [routerLink]="['/helpdesk/tickets', row.ticket.id]" (click)="$event.stopPropagation()">{{ row.ticket.subject }}</a><span class="hd-sub hd-num">{{ row.ticket.number }}{{ row.ticket.isConfidential ? ' · confidential' : '' }}</span></td>
                <td>{{ row.ticket.categoryName }}<span class="hd-sub">{{ row.ticket.requestTypeName ?? '—' }}</span></td>
                <td>{{ row.ticket.requesterName }}</td>
                <td><span [class]="'hd-prio hd-prio--' + row.ticket.priority">{{ row.ticket.priority }}</span></td>
                <td><span [class]="'hd-status hd-status--' + tone[row.ticket.status]">{{ statusLabel(row.ticket.status) }}</span></td>
                <td>{{ row.ticket.assigneeName ?? '' }}@if (!row.ticket.assigneeName) {<span class="hd-sub">{{ row.ticket.teamName ? row.ticket.teamName + ' queue' : 'Unassigned' }}</span>}</td>
                <td><span [class]="'hd-sla hd-sla--' + row.sla.kind">{{ row.sla.label }}</span></td>
                <td class="hd-num hd-meta">{{ row.ticket.createdDate | date: 'd MMM' }}</td>
              </tr>
            } @empty {
              <tr><td colspan="8" class="hd-empty">No tickets match these filters.</td></tr>
            }
          </tbody>
        </table>
      </div>
      <div class="hd-foot">
        <span class="hd-meta">{{ shown().length }} of {{ filtered().length }} tickets · most urgent first</span>
        @if (filtered().length > shown().length) {
          <button type="button" class="btn btn--sm" (click)="limit.set(limit() + page)">Show {{ page }} more</button>
        }
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i><span>{{ error() }}</span></p>
      }
    </section>

    <gggs-hd-raise-panel [(visible)]="raiseOpen" (raised)="raised($event)" />
  `,
})
export class HelpdeskPage {
  private readonly api = inject(HelpdeskApi);
  private readonly router = inject(Router);
  private readonly me = inject(SessionStore).user()?.employeeId ?? null;

  protected readonly canSetUp = inject(PermissionStore).has('helpdesk.category.manage');
  protected readonly statuses: readonly TicketStatus[] = [...OPEN_STATUSES, 'Resolved', 'Closed', 'Cancelled'];
  protected readonly tone = STATUS_TONE;
  protected readonly page = PAGE;
  protected readonly statusLabel = statusLabel;

  protected readonly dashboard = signal<HelpdeskDashboard | null>(null);
  protected readonly tickets = signal<readonly TicketItem[]>([]);
  protected readonly types = signal<readonly HelpdeskCategoryItem[]>([]);
  protected readonly error = signal<string | null>(null);
  protected readonly raiseOpen = signal(false);

  protected readonly tab = signal<QueueTab>('all');
  protected readonly search = signal('');
  protected readonly typeFilter = signal('');
  protected readonly subFilter = signal('');
  protected readonly priority = signal('');
  protected readonly statusFilter = signal('open');
  protected readonly limit = signal(PAGE);

  private readonly now = new Date();

  protected readonly subTypes = computed(() => this.types().find((type) => type.id === this.typeFilter())?.requestTypes ?? []);

  private readonly overdue = (ticket: TicketItem) => isOpen(ticket.status) && slaState(ticket, this.now).kind === 'late';

  private readonly tabTests = computed<Record<QueueTab, (ticket: TicketItem) => boolean>>(() => {
    const teams = new Set(this.dashboard()?.myTeamIds ?? []);
    return {
      mine: (ticket) => !!this.me && ticket.assigneeEmployeeId === this.me,
      teams: (ticket) => !!ticket.teamId && teams.has(ticket.teamId),
      unassigned: (ticket) => !ticket.assigneeEmployeeId && isOpen(ticket.status) && ticket.status !== 'PendingApproval',
      overdue: (ticket) => this.overdue(ticket),
      all: () => true,
    };
  });

  protected readonly tabs = computed(() => {
    const tests = this.tabTests();
    const open = this.tickets().filter((ticket) => isOpen(ticket.status));
    const tabs: { key: QueueTab; label: string }[] = [
      { key: 'mine', label: 'Assigned to me' },
      { key: 'teams', label: 'My teams' },
      { key: 'unassigned', label: 'Unassigned' },
      { key: 'overdue', label: 'Overdue' },
      { key: 'all', label: 'All' },
    ];
    return tabs.filter((item) => item.key !== 'teams' || (this.dashboard()?.myTeamIds?.length ?? 0) > 0).map((item) => ({ ...item, count: open.filter(tests[item.key]).length }));
  });

  protected readonly filtered = computed(() => {
    const test = this.tabTests()[this.tab()];
    const term = this.search().trim().toLowerCase();
    const type = this.typeFilter();
    const sub = this.subFilter();
    const priority = this.priority();
    const status = this.statusFilter();
    return this.tickets()
      .filter(
        (ticket) =>
          test(ticket) &&
          (status === 'open' ? isOpen(ticket.status) : !status || ticket.status === status) &&
          (!type || ticket.categoryId === type) &&
          (!sub || ticket.requestTypeId === sub) &&
          (!priority || ticket.priority === priority) &&
          (!term || `${ticket.number} ${ticket.subject} ${ticket.requesterName ?? ''}`.toLowerCase().includes(term)),
      )
      .map((ticket) => ({ ticket, sla: slaState(ticket, this.now) }))
      .sort((a, b) => a.sla.rank - b.sla.rank);
  });

  protected readonly shown = computed(() => this.filtered().slice(0, this.limit()));
  protected readonly overdueCount = computed(() => this.tickets().filter(this.overdue).length);

  constructor() {
    this.api.dashboard().then((d) => this.dashboard.set(d), (error: unknown) => this.error.set(message(error, 'The counts could not be loaded.')));
    this.api.categories().then((types) => this.types.set(types), () => undefined);
    this.api.tickets().then((tickets) => this.tickets.set(tickets), (error: unknown) => this.error.set(message(error, 'The queue could not be loaded.')));
  }

  protected open(ticket: TicketItem): void {
    void this.router.navigate(['/helpdesk/tickets', ticket.id]);
  }

  protected raised(id: string): void {
    void this.router.navigate(['/me/tickets', id]);
  }
}
