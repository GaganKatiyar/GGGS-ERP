import { ChangeDetectionStrategy, Component, ViewEncapsulation, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { SessionStore } from '@gggs/core/auth';
import { PermissionStore } from '@gggs/core/permissions';
import { EmployeeSelect } from '@gggs/shared/employee-reference';
import { FormDialog, Skeleton } from '@gggs/shared/ui';
import { CrmActivity } from './crm-activity';
import { CrmApi } from './crm-api';
import { CrmDealDialog, CrmLeadDialog, type DealDialogSeed } from './crm-dialogs';
import type { CrmOptions, DealDetail, LeadDetail, LeadList, LeadRow, LeadStatus } from './crm-models';
import { CrmAvatar, CrmChip, CrmScore, LEAD_LABEL, LEAD_STATUSES, LEAD_TONE, addDays, errorText, relative, shortDate, today } from './crm-shared';

/** CRM › Inbound queue: new enquiries nobody owns yet, to claim or hand out. */
@Component({
  selector: 'gggs-crm-inbound-page',
  imports: [FormsModule, Skeleton, CrmChip, CrmScore, EmployeeSelect, CrmLeadDialog],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css'],
  template: `
    <div class="crm">
      <div class="crm-head">
        <div><h1>Inbound queue</h1><p>Leads nobody owns yet: added by marketing, imports or a colleague without an owner. Claim one, hand it to a rep, or rule it out.</p></div>
        @if (canManage) {
          <div class="crm-acts"><button type="button" class="btn btn--primary" (click)="addOpen.set(true)"><i class="pi pi-plus" aria-hidden="true"></i> Add an enquiry</button></div>
        }
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (list(); as l) {
        @for (lead of l.items; track lead.id) {
          <section class="crm-card" style="display: grid; gap: 0.5rem">
            <div style="display: flex; justify-content: space-between; gap: 0.75rem; flex-wrap: wrap">
              <div>
                <b style="font-size: 1rem">{{ lead.name }}</b> <span class="crm-muted">{{ lead.title ?? '' }}{{ lead.title && lead.companyName ? ' · ' : '' }}{{ lead.companyName ?? '' }}</span>
                <span class="crm-sub">{{ lead.email ?? 'No email' }}</span>
              </div>
              <div class="crm-acts"><gggs-crm-score [score]="lead.score" [hot]="l.hotThreshold" />@if (lead.source) {<gggs-crm-chip [label]="lead.source" tone="info" />}<span class="crm-muted">{{ when(lead.createdAt) }}</span></div>
            </div>
            @if (lead.message) {
              <p style="margin: 0">“{{ lead.message }}”</p>
            }
            <div class="crm-acts">
              <button type="button" class="btn btn--primary btn--sm" [disabled]="busy()" (click)="claim(lead)">Claim</button>
              @if (canAssign) {
                <span style="min-width: 14rem"><gggs-employee-select [ngModel]="null" (ngModelChange)="assign(lead, $event)" /></span>
                <button type="button" class="btn btn--sm" [disabled]="busy()" (click)="rule(lead)">Not a lead</button>
              }
            </div>
          </section>
        } @empty {
          <div class="crm-card crm-empty">The queue is empty.</div>
        }
      } @else if (!error()) {
        <gggs-skeleton [lines]="6" />
      }
    </div>
    <gggs-crm-lead-dialog [(visible)]="addOpen" (saved)="load()" />
  `,
})
export class CrmInboundPage {
  private readonly api = inject(CrmApi);
  private readonly permissions = inject(PermissionStore);
  private readonly me = inject(SessionStore).user()?.employeeId ?? null;
  protected readonly canManage = this.permissions.has('crm.lead.manage');
  protected readonly canAssign = this.permissions.has('crm.lead.assign');
  protected readonly list = signal<LeadList | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly addOpen = signal(false);

  constructor() {
    void this.load();
  }

  protected async load(): Promise<void> {
    try {
      this.list.set(await this.api.leads({ inbound: true }));
    } catch (error) {
      this.error.set(errorText(error, 'The queue could not be loaded.'));
    }
  }

  protected when(iso: string): string {
    return relative(iso);
  }

  protected claim(lead: LeadRow): void {
    if (this.me) {
      const me = this.me;
      void this.act(() => this.api.assignLead(lead.id, me));
    } else {
      this.error.set('Your account is not linked to an employee record, so leads cannot be yours.');
    }
  }

  protected assign(lead: LeadRow, employeeId: string | null): void {
    if (employeeId) {
      void this.act(() => this.api.assignLead(lead.id, employeeId));
    }
  }

  protected rule(lead: LeadRow): void {
    void this.act(() => this.api.disqualify(lead.id, 'Not a sales lead'));
  }

  private async act(call: () => Promise<unknown>): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await call();
      await this.load();
    } catch (error) {
      this.error.set(errorText(error, 'That did not work.'));
    } finally {
      this.busy.set(false);
    }
  }
}

/** CRM › Leads: owned leads by status, scored. */
@Component({
  selector: 'gggs-crm-leads-page',
  imports: [Skeleton, CrmChip, CrmScore, CrmAvatar, CrmLeadDialog],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css'],
  template: `
    <div class="crm">
      <div class="crm-head">
        <div><h1>Leads</h1><p>Scored by the rules in Lead scoring; {{ list()?.hotThreshold ?? 60 }} or more is hot. Qualify one to open a deal.</p></div>
        @if (canManage) {
          <div class="crm-acts"><button type="button" class="btn btn--primary" (click)="addOpen.set(true)"><i class="pi pi-plus" aria-hidden="true"></i> New lead</button></div>
        }
      </div>
      <div class="crm-filters">
        <button type="button" class="crm-pill" [attr.aria-pressed]="status() === ''" (click)="pick('')">All <i>{{ total() }}</i></button>
        @for (s of statuses; track s) {
          @if (countOf(s)) {
            <button type="button" class="crm-pill" [attr.aria-pressed]="status() === s" (click)="pick(s)">{{ labels[s] }} <i>{{ countOf(s) }}</i></button>
          }
        }
        <span class="grow"></span>
        <input type="search" placeholder="Search name, email or company" [value]="q()" (input)="search($any($event.target).value)" aria-label="Search leads" />
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (list(); as l) {
        <div class="table-wrap">
          <table class="table crm-table">
            <thead><tr><th>Lead</th><th>Company</th><th>Status</th><th>Score</th><th>Source</th><th>Owner</th><th>Added</th></tr></thead>
            <tbody>
              @for (lead of l.items; track lead.id) {
                <tr class="crm-link" (click)="open(lead.id)">
                  <td><b>{{ lead.name }}</b><span class="crm-sub">{{ lead.title ?? '' }}</span></td>
                  <td>{{ lead.companyName ?? '—' }}</td>
                  <td><gggs-crm-chip [label]="labels[lead.status]" [tone]="tones[lead.status]" /></td>
                  <td><gggs-crm-score [score]="lead.score" [hot]="l.hotThreshold" /></td>
                  <td>{{ lead.source ?? '—' }}</td>
                  <td><gggs-crm-avatar [name]="lead.ownerName" /></td>
                  <td>{{ date(lead.createdAt) }}</td>
                </tr>
              } @empty {
                <tr><td colspan="7" class="crm-empty">No leads here.</td></tr>
              }
            </tbody>
          </table>
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="8" />
      }
    </div>
    <gggs-crm-lead-dialog [(visible)]="addOpen" (saved)="open($event.row.id)" />
  `,
})
export class CrmLeadsPage {
  private readonly api = inject(CrmApi);
  private readonly router = inject(Router);
  protected readonly canManage = inject(PermissionStore).has('crm.lead.manage');
  protected readonly statuses = LEAD_STATUSES;
  protected readonly labels = LEAD_LABEL;
  protected readonly tones = LEAD_TONE;
  protected readonly list = signal<LeadList | null>(null);
  protected readonly status = signal<LeadStatus | ''>('');
  protected readonly q = signal('');
  protected readonly error = signal<string | null>(null);
  protected readonly addOpen = signal(false);
  protected readonly total = computed(() => (this.list()?.counts ?? []).reduce((sum, row) => sum + row.count, 0));
  private timer: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    void this.load();
  }

  private async load(): Promise<void> {
    try {
      this.list.set(await this.api.leads({ status: this.status(), q: this.q() }));
    } catch (error) {
      this.error.set(errorText(error, 'The leads could not be loaded.'));
    }
  }

  protected countOf(status: LeadStatus): number {
    return this.list()?.counts.find((row) => row.key === status)?.count ?? 0;
  }

  protected pick(status: LeadStatus | ''): void {
    this.status.set(status);
    void this.load();
  }

  protected search(value: string): void {
    this.q.set(value);
    clearTimeout(this.timer);
    this.timer = setTimeout(() => void this.load(), 250);
  }

  protected date(iso: string): string {
    return shortDate(iso);
  }

  protected open(id: string): void {
    void this.router.navigate(['/crm/leads', id]);
  }
}

/** A lead: status, score and why, signals, sequence, activity, and qualifying it into a deal. */
@Component({
  selector: 'gggs-crm-lead-page',
  imports: [FormsModule, RouterLink, Skeleton, FormDialog, CrmChip, CrmScore, CrmActivity, CrmDealDialog, CrmLeadDialog],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-flow.css'],
  template: `
    <div class="crm">
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (lead(); as l) {
        <div class="crm-head">
          <div>
            <a class="crm-sub" routerLink="/crm/leads">← Leads</a>
            <h1>{{ l.row.name }}</h1>
            <p>{{ l.row.title ?? 'No title' }} · {{ l.row.companyName ?? 'No company' }}</p>
          </div>
          @if (canManage && !closed()) {
            <div class="crm-acts">
              <button type="button" class="btn" (click)="editOpen.set(true)"><i class="pi pi-pencil" aria-hidden="true"></i> Edit</button>
              <button type="button" class="btn" (click)="disqualifyOpen.set(true)">Disqualify</button>
              <button type="button" class="btn btn--primary" (click)="qualify(l)">Qualify and create deal</button>
            </div>
          }
        </div>
        @if (l.row.status === 'Converted' && l.row.dealId) {
          <div class="crm-note crm-note--ok">Qualified into the deal <a [routerLink]="['/crm/pipeline', l.row.dealId]">{{ l.dealName }}</a>.</div>
        } @else if (l.row.status === 'Disqualified') {
          <div class="crm-note crm-note--warn">Disqualified: {{ l.disqualifyReason }}</div>
        } @else {
          <div class="crm-path">
            @for (s of flow; track s; let i = $index) {
              <button type="button" [class.crm-done]="i < flowIndex()" [class.crm-cur]="i === flowIndex()" [disabled]="!canManage || busy()" (click)="setStatus(s)">{{ labels[s] }}</button>
            }
            <button type="button" [class.crm-cur]="l.row.status === 'Nurturing'" [disabled]="!canManage || busy()" (click)="setStatus('Nurturing')">Nurturing</button>
          </div>
        }
        @if (l.suppressed) {
          <div class="crm-note crm-note--warn">This email is on the suppression list: no campaign or sequence reaches it.</div>
        }
        <div class="crm-g2">
          <div class="crm-stack">
            <section class="crm-card">
              <h3>Activity</h3>
              <gggs-crm-activity [items]="l.activities" [leadId]="l.row.id" [companyId]="l.row.companyId" [canLog]="canManage && !closed()" (changed)="reload()" />
            </section>
          </div>
          <div class="crm-stack">
            <section class="crm-card">
              <h3>Lead score <gggs-crm-score [score]="l.row.score" [hot]="hot()" /></h3>
              @for (line of l.scoreLines; track line.label) {
                <div class="crm-task"><span></span><span>{{ line.label }}</span><small>{{ line.points > 0 ? '+' : '' }}{{ line.points }}</small></div>
              } @empty {
                <p class="crm-hint">No rule matches yet.</p>
              }
              @if (options()?.signals?.length && canManage && !closed()) {
                <p class="crm-sub" style="margin: 0.75rem 0 0.35rem">Signals you have seen</p>
                <div class="crm-filters">
                  @for (signal of options()!.signals; track signal.code) {
                    <button type="button" class="crm-pill" [attr.aria-pressed]="l.signals.includes(signal.code)" (click)="toggleSignal(l, signal.code)">{{ signal.label }}</button>
                  }
                </div>
              }
            </section>
            <section class="crm-card">
              <h3>Sequence</h3>
              @for (item of l.sequences; track item.id) {
                <div class="crm-mini">
                  <b>{{ item.sequenceName }} <gggs-crm-chip [label]="item.status" [tone]="item.status === 'Active' ? 'ok' : item.status === 'Replied' ? 'info' : ''" /></b>
                  <span class="crm-sub">Step {{ Math.min(item.nextStep + 1, item.steps) }} of {{ item.steps }} · started {{ date(item.startedOn) }}</span>
                  @if (item.status === 'Active' && canManage) {
                    <span class="crm-acts" style="margin-top: 0.35rem">
                      <button type="button" class="btn btn--sm btn--primary" (click)="endSequence(true)">They replied</button>
                      <button type="button" class="btn btn--sm" (click)="endSequence(false)">Stop</button>
                    </span>
                  }
                </div>
              }
              @if (!activeSequence() && canManage && !closed() && !l.suppressed && l.row.ownerEmployeeId) {
                <div class="crm-log" style="grid-template-columns: minmax(0, 1fr) auto; margin: 0.6rem 0 0">
                  <select [ngModel]="sequenceId()" (ngModelChange)="sequenceId.set($event)" aria-label="Sequence">
                    <option value="">Choose a sequence</option>
                    @for (item of options()?.sequences ?? []; track item.id) {
                      <option [value]="item.id">{{ item.name }}</option>
                    }
                  </select>
                  <button type="button" class="btn" [disabled]="!sequenceId() || busy()" (click)="enroll()">Start</button>
                </div>
              } @else if (!l.sequences.length) {
                <p class="crm-hint">Not in a sequence.</p>
              }
            </section>
            <section class="crm-card">
              <h3>Details</h3>
              <dl class="crm-dl">
                <dt>Company</dt><dd>@if (l.row.companyId) {<a [routerLink]="['/crm/companies', l.row.companyId]">{{ l.row.companyName }}</a>} @else {{{ l.row.companyName ?? '—' }}}</dd>
                <dt>Email</dt><dd>{{ l.row.email ?? '—' }}</dd>
                <dt>Phone</dt><dd>{{ l.phone ?? '—' }}</dd>
                <dt>Source</dt><dd>{{ l.row.source ?? '—' }}</dd>
                <dt>Campaign</dt><dd>{{ l.row.campaignName ?? '—' }}</dd>
                <dt>Owner</dt><dd>{{ l.row.ownerName ?? 'Inbound queue' }}</dd>
                <dt>Added</dt><dd>{{ date(l.row.createdAt) }}</dd>
                @if (l.row.message) {
                  <dt>Asked for</dt><dd>{{ l.row.message }}</dd>
                }
              </dl>
            </section>
          </div>
        </div>
        <gggs-crm-lead-dialog [(visible)]="editOpen" [lead]="l" (saved)="lead.set($event)" />
      } @else if (!error()) {
        <gggs-skeleton [lines]="10" />
      }
    </div>
    <gggs-crm-deal-dialog [(visible)]="dealOpen" [seed]="seed()" (saved)="qualified($event)" />
    <gggs-form-dialog [(visible)]="disqualifyOpen" title="Disqualify the lead" saveLabel="Disqualify" [danger]="true" [busy]="busy()" (save)="disqualify()">
      <label class="field"><span class="field__label field__label--required">Why</span>
        <select [(ngModel)]="reason" name="reason">
          @for (item of reasons; track item) {
            <option [value]="item">{{ item }}</option>
          }
        </select>
      </label>
    </gggs-form-dialog>
  `,
})
export class CrmLeadPage {
  private readonly api = inject(CrmApi);
  private readonly router = inject(Router);

  readonly id = input.required<string>();

  protected readonly Math = Math;
  protected readonly canManage = inject(PermissionStore).has('crm.lead.manage');
  protected readonly labels = LEAD_LABEL;
  protected readonly flow: readonly LeadStatus[] = ['New', 'AttemptedContact', 'Contacted', 'Interested', 'Qualified'];
  protected readonly reasons = ['No budget', 'No need', 'Not the decision maker', 'Bad contact details', 'Competitor or partner', 'Not a sales lead', 'Other'];
  protected readonly lead = signal<LeadDetail | null>(null);
  protected readonly options = signal<CrmOptions | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly editOpen = signal(false);
  protected readonly dealOpen = signal(false);
  protected readonly disqualifyOpen = signal(false);
  protected readonly seed = signal<DealDialogSeed | null>(null);
  protected readonly sequenceId = signal('');
  protected reason = 'No budget';
  protected readonly closed = computed(() => ['Converted', 'Disqualified'].includes(this.lead()?.row.status ?? ''));
  protected readonly flowIndex = computed(() => this.flow.indexOf(this.lead()?.row.status ?? 'New'));
  protected readonly activeSequence = computed(() => (this.lead()?.sequences ?? []).some((item) => item.status === 'Active'));
  protected readonly hot = computed(() => this.options()?.settings.hotThreshold ?? 60);

  constructor() {
    void this.api.options().then((options) => this.options.set(options));
    effect(() => {
      const id = this.id();
      untracked(() => void this.load(id));
    });
  }

  private async load(id: string): Promise<void> {
    try {
      this.lead.set(await this.api.lead(id));
      this.error.set(null);
    } catch (error) {
      this.error.set(errorText(error, 'The lead could not be loaded.'));
    }
  }

  protected reload(): void {
    void this.load(this.id());
  }

  protected date(iso: string): string {
    return shortDate(iso);
  }

  private async act(call: () => Promise<LeadDetail>): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      this.lead.set(await call());
    } catch (error) {
      this.error.set(errorText(error, 'That did not work.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected setStatus(status: LeadStatus): void {
    void this.act(() => this.api.leadStatus(this.id(), status));
  }

  protected toggleSignal(lead: LeadDetail, code: string): void {
    const next = lead.signals.includes(code) ? lead.signals.filter((item) => item !== code) : [...lead.signals, code];
    void this.act(() => this.api.leadSignals(this.id(), next));
  }

  protected enroll(): void {
    void this.act(() => this.api.enroll(this.id(), this.sequenceId()));
  }

  protected endSequence(replied: boolean): void {
    void this.act(() => (replied ? this.api.replied(this.id()) : this.api.stopSequence(this.id())));
  }

  protected async disqualify(): Promise<void> {
    await this.act(() => this.api.disqualify(this.id(), this.reason));
    this.disqualifyOpen.set(false);
  }

  protected qualify(lead: LeadDetail): void {
    const company = lead.row.companyName ?? lead.row.name;
    this.seed.set({
      title: `Qualify ${lead.row.name} into a deal`,
      leadId: lead.row.id,
      values: { name: `${company}: new deal`, companyId: lead.row.companyId ?? undefined, source: lead.row.source, campaignId: lead.row.campaignId, ownerEmployeeId: lead.row.ownerEmployeeId, description: lead.row.message, closeOn: addDays(today(), 90) },
    });
    if (!lead.row.companyId) {
      this.error.set(null);
    }

    this.dealOpen.set(true);
  }

  protected qualified(deal: DealDetail): void {
    void this.router.navigate(['/crm/pipeline', deal.row.id]);
  }
}
