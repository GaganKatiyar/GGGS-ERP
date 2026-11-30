import { ChangeDetectionStrategy, Component, ViewEncapsulation, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { EmployeeSelect } from '@gggs/shared/employee-reference';
import { FormDialog, Skeleton } from '@gggs/shared/ui';
import { CrmApi } from './crm-api';
import type { CompanyRow, CompetitorItem, HealthItem, TicketPriority, TicketRow, TicketStatus } from './crm-models';
import { CrmAvatar, CrmChip, PRIORITIES, PRIORITY_TONE, TICKET_LABEL, TICKET_STATUSES, errorText, money, shortDate } from './crm-shared';

/** CRM › Account health: every customer scored, worst first, with what is pulling it down. */
@Component({
  selector: 'gggs-crm-health-page',
  imports: [Skeleton, CrmChip, CrmAvatar],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css'],
  template: `
    <div class="crm">
      <div class="crm-head"><div><h1>Account health</h1><p>Out of 100: open tickets, missed SLAs in the last 90 days, no contact for 60 days and a renewal within 90 days take points off. Revenue is won deals in the last 12 months.</p></div></div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (rows(); as list) {
        <div class="table-wrap">
          <table class="table crm-table">
            <thead><tr><th>Customer</th><th>Health</th><th>Why</th><th class="crm-r">Revenue, 12 months</th><th>Renews</th><th>Owner</th></tr></thead>
            <tbody>
              @for (row of list; track row.companyId) {
                <tr class="crm-link" (click)="open(row.companyId)">
                  <td><b>{{ row.name }}</b></td>
                  <td><span class="crm-score" [class.crm-score--hot]="row.score < 55" [class.crm-score--warm]="row.score >= 55 && row.score < 70" [style.background]="row.score >= 70 ? 'var(--gggs-color-success-subtle)' : null" [style.color]="row.score >= 70 ? 'var(--gggs-color-success)' : null">{{ row.score }}</span></td>
                  <td>{{ row.signals.join(' · ') }}</td>
                  <td class="crm-r">{{ money(row.arr, row.currency) }}</td>
                  <td>{{ date(row.renewalOn) }} @if (soon(row.renewalOn)) {<gggs-crm-chip label="Within 90 days" tone="warn" />}</td>
                  <td><gggs-crm-avatar [name]="row.ownerName" /></td>
                </tr>
              } @empty {
                <tr><td colspan="6" class="crm-empty">No customers yet. Companies become customers when a deal is won or a booking approved.</td></tr>
              }
            </tbody>
          </table>
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="6" />
      }
    </div>
  `,
})
export class CrmHealthPage {
  private readonly api = inject(CrmApi);
  private readonly router = inject(Router);
  protected readonly rows = signal<readonly HealthItem[] | null>(null);
  protected readonly error = signal<string | null>(null);

  constructor() {
    this.api.health().then((rows) => this.rows.set(rows), (error: unknown) => this.error.set(errorText(error, 'Account health could not be loaded.')));
  }

  protected money(value: number, currency: string): string {
    return money(value, currency);
  }

  protected date(iso: string | null): string {
    return shortDate(iso);
  }

  protected soon(iso: string | null): boolean {
    return !!iso && new Date(iso).getTime() - Date.now() < 90 * 86400000;
  }

  protected open(id: string): void {
    void this.router.navigate(['/crm/companies', id]);
  }
}

/** CRM › Customer tickets: what customers raised, with the SLA clock on each. Employee tickets stay in Helpdesk. */
@Component({
  selector: 'gggs-crm-tickets-page',
  imports: [FormsModule, Skeleton, FormDialog, EmployeeSelect, CrmChip, CrmAvatar],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css'],
  template: `
    <div class="crm">
      <div class="crm-head">
        <div><h1>Customer tickets</h1><p>Raised by or for customers, each with response and resolution deadlines from its SLA policy. Employees' own tickets stay in Helpdesk.</p></div>
        <div class="crm-acts">
          <button type="button" class="crm-pill" [attr.aria-pressed]="openOnly()" (click)="toggleOpen()">Open only</button>
          @if (canManage) {
            <button type="button" class="btn btn--primary" (click)="raise()"><i class="pi pi-plus" aria-hidden="true"></i> Raise a ticket</button>
          }
        </div>
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (rows(); as list) {
        <div class="table-wrap">
          <table class="table crm-table">
            <thead><tr><th>Ticket</th><th>Customer</th><th>Priority</th><th>SLA clock</th><th>Status</th><th>Assignee</th></tr></thead>
            <tbody>
              @for (row of list; track row.id) {
                <tr>
                  <td><b>{{ row.code }}</b> · {{ row.subject }}<span class="crm-sub">{{ row.contactName ?? '' }}</span></td>
                  <td>{{ row.companyName }}</td>
                  <td><gggs-crm-chip [label]="row.priority" [tone]="priorityTone[row.priority]" /></td>
                  <td><gggs-crm-chip [label]="clock(row)" [tone]="clockTone(row)" /></td>
                  <td>
                    @if (canManage) {
                      <select [ngModel]="row.status" (ngModelChange)="move(row, $event)" [attr.aria-label]="'Status of ' + row.code">@for (s of statuses; track s) {<option [value]="s">{{ labels[s] }}</option>}</select>
                    } @else {
                      {{ labels[row.status] }}
                    }
                  </td>
                  <td><gggs-crm-avatar [name]="row.assigneeName" /></td>
                </tr>
              } @empty {
                <tr><td colspan="6" class="crm-empty">No tickets.</td></tr>
              }
            </tbody>
          </table>
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="6" />
      }
    </div>
    <gggs-form-dialog [(visible)]="open" title="Raise a customer ticket" [busy]="busy()" [error]="formError()" (save)="save()">
      <div class="form-grid">
        <label class="field form-grid__full"><span class="field__label field__label--required">Customer</span>
          <select [(ngModel)]="companyId" name="company"><option value="">Choose</option>@for (c of companies(); track c.id) {<option [value]="c.id">{{ c.name }}</option>}</select>
        </label>
        <label class="field form-grid__full"><span class="field__label field__label--required">Subject</span><input type="text" maxlength="200" [(ngModel)]="subject" name="subject" /></label>
        <label class="field"><span class="field__label">Priority</span><select [(ngModel)]="priority" name="priority">@for (p of priorities; track p) {<option [value]="p">{{ p }}</option>}</select></label>
        <label class="field"><span class="field__label">Raised by</span><input type="text" maxlength="200" [(ngModel)]="contactName" name="contact" /></label>
        <label class="field form-grid__full"><span class="field__label">Assignee</span><gggs-employee-select [(ngModel)]="assignee" name="assignee" /></label>
        <label class="field form-grid__full"><span class="field__label">Description</span><textarea rows="4" maxlength="4000" [(ngModel)]="description" name="description"></textarea></label>
      </div>
    </gggs-form-dialog>
  `,
})
export class CrmTicketsPage {
  private readonly api = inject(CrmApi);
  protected readonly canManage = inject(PermissionStore).has('crm.ticket.manage');
  protected readonly statuses = TICKET_STATUSES;
  protected readonly labels = TICKET_LABEL;
  protected readonly priorities = PRIORITIES;
  protected readonly priorityTone = PRIORITY_TONE;
  protected readonly rows = signal<readonly TicketRow[] | null>(null);
  protected readonly companies = signal<readonly CompanyRow[]>([]);
  protected readonly openOnly = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly formError = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly open = signal(false);
  protected companyId = '';
  protected subject = '';
  protected priority: TicketPriority = 'Normal';
  protected contactName = '';
  protected assignee: string | null = null;
  protected description = '';

  constructor() {
    void this.load();
  }

  private async load(): Promise<void> {
    try {
      this.rows.set(await this.api.tickets(this.openOnly()));
    } catch (error) {
      this.error.set(errorText(error, 'The tickets could not be loaded.'));
    }
  }

  protected toggleOpen(): void {
    this.openOnly.update((value) => !value);
    void this.load();
  }

  /** "Breached 20 min ago", "45 min left", "6 h left", "3 days left", or done. */
  protected clock(row: TicketRow): string {
    if (row.status === 'Resolved' || row.status === 'Closed') {
      return row.breached ? 'Resolved late' : 'Resolved in time';
    }

    const due = new Date(row.firstResponseAt ? row.resolveDueAt : row.responseDueAt).getTime();
    const minutes = Math.round((due - Date.now()) / 60000);
    const what = row.firstResponseAt ? 'to resolve' : 'to respond';
    if (minutes < 0) {
      return `Breached ${this.span(-minutes)} ago`;
    }

    return `${this.span(minutes)} left ${what}`;
  }

  protected clockTone(row: TicketRow): string {
    if (row.status === 'Resolved' || row.status === 'Closed') {
      return row.breached ? 'warn' : 'ok';
    }

    const due = new Date(row.firstResponseAt ? row.resolveDueAt : row.responseDueAt).getTime();
    const minutes = (due - Date.now()) / 60000;
    return minutes < 0 || row.breached ? 'bad' : minutes < 60 ? 'warn' : '';
  }

  private span(minutes: number): string {
    return minutes < 60 ? `${minutes} min` : minutes < 1440 ? `${Math.round(minutes / 60)} h` : `${Math.round(minutes / 1440)} days`;
  }

  protected async move(row: TicketRow, status: TicketStatus): Promise<void> {
    try {
      const saved = await this.api.ticketStatus(row.id, status);
      this.rows.update((rows) => rows?.map((item) => (item.id === saved.id ? saved : item)) ?? null);
    } catch (error) {
      this.error.set(errorText(error, 'The ticket could not be updated.'));
    }
  }

  protected async raise(): Promise<void> {
    this.companyId = '';
    this.subject = '';
    this.priority = 'Normal';
    this.contactName = '';
    this.assignee = null;
    this.description = '';
    this.formError.set(null);
    this.open.set(true);
    if (!this.companies().length) {
      const list = await this.api.companies({ lifecycle: 'Customer' }).catch(() => null);
      this.companies.set(list?.items ?? []);
    }
  }

  protected async save(): Promise<void> {
    if (!this.companyId || !this.subject.trim()) {
      this.formError.set('Pick the customer and give the ticket a subject.');
      return;
    }

    this.busy.set(true);
    try {
      await this.api.raiseTicket({ companyId: this.companyId, subject: this.subject.trim(), description: this.description || null, contactName: this.contactName || null, priority: this.priority, assigneeEmployeeId: this.assignee });
      this.open.set(false);
      await this.load();
    } catch (error) {
      this.formError.set(errorText(error, 'The ticket could not be raised.'));
    } finally {
      this.busy.set(false);
    }
  }
}

/** CRM › Competitors: battle cards, with how we have done against each. */
@Component({
  selector: 'gggs-crm-competitors-page',
  imports: [FormsModule, RouterLink, Skeleton, FormDialog, CrmChip],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-doc.css', './styles/crm-edit.css'],
  template: `
    <div class="crm">
      <div class="crm-head">
        <div><h1>Competitors</h1><p>Name the competitors on a deal and its battle card shows there. Wins and losses count deals that named them.</p></div>
        @if (canManage) {
          <div class="crm-acts"><button type="button" class="btn btn--primary" (click)="edit(null)"><i class="pi pi-plus" aria-hidden="true"></i> Add competitor</button></div>
        }
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (rows(); as list) {
        <div class="crm-g3">
          @for (row of list; track row.id) {
            <section class="crm-tile">
              <h3>{{ row.name }} <gggs-crm-chip [label]="'Won ' + row.won + ' · lost ' + row.lost" [tone]="row.won >= row.lost ? 'ok' : 'bad'" /></h3>
              <p><b>Strong at:</b> {{ row.strengths ?? '—' }}</p>
              <p><b>Weak at:</b> {{ row.weaknesses ?? '—' }}</p>
              <p><b>How we win:</b> {{ row.howToWin ?? '—' }}</p>
              <p>
                @for (deal of row.openDeals; track deal.id; let last = $last) {
                  <a [routerLink]="['/crm/pipeline', deal.id]">{{ deal.name }}</a>{{ last ? '' : ' · ' }}
                } @empty {
                  No open deals against them.
                }
              </p>
              @if (canManage) {
                <div><button type="button" class="btn btn--sm" (click)="edit(row)">Edit</button></div>
              }
            </section>
          } @empty {
            <div class="crm-card crm-empty">No competitors yet.</div>
          }
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="6" />
      }
    </div>
    <gggs-form-dialog [(visible)]="open" [title]="editing() ? 'Edit competitor' : 'Add a competitor'" [busy]="busy()" [error]="formError()" (save)="save()">
      <div class="form-grid">
        <label class="field"><span class="field__label field__label--required">Name</span><input type="text" maxlength="100" [(ngModel)]="form.name" name="name" /></label>
        <label class="field"><span class="field__label">Website</span><input type="text" maxlength="200" [(ngModel)]="form.website" name="website" /></label>
        <label class="field form-grid__full"><span class="field__label">Strong at</span><textarea rows="2" maxlength="1000" [(ngModel)]="form.strengths" name="strengths"></textarea></label>
        <label class="field form-grid__full"><span class="field__label">Weak at</span><textarea rows="2" maxlength="1000" [(ngModel)]="form.weaknesses" name="weaknesses"></textarea></label>
        <label class="field form-grid__full"><span class="field__label">How we win</span><textarea rows="2" maxlength="1000" [(ngModel)]="form.howToWin" name="how"></textarea></label>
      </div>
    </gggs-form-dialog>
  `,
})
export class CrmCompetitorsPage {
  private readonly api = inject(CrmApi);
  protected readonly canManage = inject(PermissionStore).hasAny(['crm.ticket.manage', 'crm.settings.manage']);
  protected readonly rows = signal<readonly CompetitorItem[] | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly formError = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly open = signal(false);
  protected readonly editing = signal<CompetitorItem | null>(null);
  protected form = { name: '', website: '', strengths: '', weaknesses: '', howToWin: '' };

  constructor() {
    this.api.competitors().then((rows) => this.rows.set(rows), (error: unknown) => this.error.set(errorText(error, 'The competitors could not be loaded.')));
  }

  protected edit(row: CompetitorItem | null): void {
    this.editing.set(row);
    this.form = { name: row?.name ?? '', website: row?.website ?? '', strengths: row?.strengths ?? '', weaknesses: row?.weaknesses ?? '', howToWin: row?.howToWin ?? '' };
    this.formError.set(null);
    this.open.set(true);
  }

  protected async save(): Promise<void> {
    if (!this.form.name.trim()) {
      this.formError.set('Give the competitor a name.');
      return;
    }

    this.busy.set(true);
    try {
      this.rows.set(await this.api.saveCompetitor(this.editing()?.id ?? null, {
        name: this.form.name.trim(), website: this.form.website || null, strengths: this.form.strengths || null, weaknesses: this.form.weaknesses || null, howToWin: this.form.howToWin || null,
      }));
      this.api.forgetOptions();
      this.open.set(false);
    } catch (error) {
      this.formError.set(errorText(error, 'The competitor could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }
}
