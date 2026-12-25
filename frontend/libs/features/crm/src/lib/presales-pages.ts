import { ChangeDetectionStrategy, Component, ViewEncapsulation, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { EmployeeSelect } from '@gggs/shared/employee-reference';
import { FormDialog, Skeleton } from '@gggs/shared/ui';
import { CrmApi } from './crm-api';
import type { DealRow, EstimateDetail, EstimateLine, EstimateRow, PresalesDetail, PresalesRow, PresalesStatus, TicketPriority } from './crm-models';
import { CrmAvatar, CrmChip, ESTIMATE_TONE, PRESALES_LABEL, PRESALES_STATUSES, PRIORITIES, PRIORITY_TONE, addDays, errorText, fullMoney, money, shortDate, today } from './crm-shared';

/** One row of the Presales screen: a request with its deal's current estimate, or an estimate nobody asked for. */
interface PresalesLine {
  readonly key: string;
  readonly request: PresalesRow | null;
  readonly estimate: EstimateRow | null;
  readonly dealName: string;
  readonly companyName: string;
}

type PresalesFilter = 'all' | 'need' | 'approval' | 'approved';

/**
 * CRM › Presales: what reps asked presales for and the estimate that answers each one, on one screen.
 * An estimate belongs to the deal, so each request shows its deal's latest estimate; an estimate made
 * straight from a deal, with no request, gets a row of its own so nothing is hidden.
 */
@Component({
  selector: 'gggs-crm-presales-page',
  imports: [FormsModule, Skeleton, FormDialog, EmployeeSelect, CrmAvatar, CrmChip],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css'],
  template: `
    <div class="crm">
      <div class="crm-head">
        <div><h1>Presales</h1><p>What reps asked presales for, and the estimate that answers each one. Submitting an estimate sends it to Approvals.</p></div>
        @if (canRequest) {
          <div class="crm-acts"><button type="button" class="btn btn--primary" (click)="newRequest()"><i class="pi pi-plus" aria-hidden="true"></i> New request</button></div>
        }
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (lines(); as list) {
        <div class="crm-filters">
          @for (f of filters; track f.key) {
            <button type="button" class="crm-pill" [attr.aria-pressed]="filter() === f.key" (click)="filter.set(f.key)">{{ f.label }} <i>{{ counts()[f.key] }}</i></button>
          }
        </div>
        <div class="table-wrap">
          <table class="table crm-table">
            <thead><tr><th>Request</th><th>Deal</th><th>Status</th><th>Priority</th><th>Presales owner</th><th>Due</th><th>Estimate</th><th class="crm-r">Action</th></tr></thead>
            <tbody>
              @for (line of shown(); track line.key) {
                <tr class="crm-link" (click)="openLine(line)">
                  @if (line.request; as r) {
                    <td><b>{{ r.title }}</b></td>
                    <td>{{ line.dealName }}<span class="crm-sub">{{ line.companyName }}</span></td>
                    <td><gggs-crm-chip [label]="labels[r.status]" [tone]="r.status === 'Completed' ? 'ok' : 'info'" /></td>
                    <td><gggs-crm-chip [label]="r.priority" [tone]="priorityTone[r.priority]" /></td>
                    <td><span class="crm-person"><gggs-crm-avatar [name]="r.ownerName" />{{ r.ownerName ?? 'Not assigned' }}</span></td>
                    <td style="white-space: nowrap">{{ date(r.dueOn) }}</td>
                  } @else {
                    <td><span class="crm-muted">No request</span><span class="crm-sub">Estimate made from the deal</span></td>
                    <td>{{ line.dealName }}<span class="crm-sub">{{ line.companyName }}</span></td>
                    <td class="crm-muted">—</td>
                    <td class="crm-muted">—</td>
                    <td class="crm-muted">—</td>
                    <td class="crm-muted">—</td>
                  }
                  <td>
                    @if (line.estimate; as e) {
                      <b>v{{ e.version }}</b> <gggs-crm-chip [label]="e.status" [tone]="estimateTone[e.status]" />
                      <span class="crm-sub">{{ e.hours }} h · {{ money(e.price, e.currency) }}</span>
                    } @else {
                      <span class="crm-muted">Not started</span>
                    }
                  </td>
                  <td class="crm-r">
                    <span class="crm-acts" style="justify-content: flex-end; flex-wrap: nowrap">
                      @if (line.estimate; as e) {
                        <button type="button" class="btn btn--sm btn--icon btn--primary" [attr.aria-label]="'Open estimate v' + e.version" [title]="'Open estimate v' + e.version" (click)="$event.stopPropagation(); openEstimate(e.id)"><i class="pi pi-calculator" aria-hidden="true"></i></button>
                      } @else if (canEstimate && line.request) {
                        <button type="button" class="btn btn--sm btn--icon btn--primary" aria-label="Start an estimate" title="Start an estimate" [disabled]="busy()" (click)="$event.stopPropagation(); startEstimate(line.request)"><i class="pi pi-plus" aria-hidden="true"></i></button>
                      }
                      @if (line.request; as r) {
                        <button type="button" class="btn btn--sm btn--icon" aria-label="Open request" title="Open request" (click)="$event.stopPropagation(); openRequest(r.id)"><i class="pi pi-eye" aria-hidden="true"></i></button>
                      }
                    </span>
                  </td>
                </tr>
              } @empty {
                <tr><td colspan="8" class="crm-empty">{{ filter() === 'all' ? 'No presales requests or estimates yet. Ask from a deal, or use New request.' : 'Nothing here.' }}</td></tr>
              }
            </tbody>
          </table>
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="6" />
      }
    </div>
    <gggs-form-dialog [(visible)]="requestOpen" title="New presales request" saveLabel="Send request" [busy]="busy()" [error]="formError()" (save)="sendRequest()">
      <div class="form-grid">
        <label class="field form-grid__full"><span class="field__label field__label--required">Deal</span>
          <select [(ngModel)]="draft.dealId" name="deal">
            <option value="">{{ deals() ? 'Choose an open deal' : 'Loading deals…' }}</option>
            @for (deal of deals() ?? []; track deal.id) {
              <option [value]="deal.id">{{ deal.name }} · {{ deal.companyName }}</option>
            }
          </select>
        </label>
        <label class="field form-grid__full"><span class="field__label field__label--required">What is needed</span><input type="text" maxlength="200" [(ngModel)]="draft.title" name="title" /></label>
        <label class="field form-grid__full"><span class="field__label">Requirements</span><textarea rows="4" maxlength="4000" [(ngModel)]="draft.requirements" name="requirements"></textarea></label>
        <label class="field"><span class="field__label">Presales owner</span><gggs-employee-select everyone [(ngModel)]="draft.ownerEmployeeId" name="owner" /></label>
        <label class="field"><span class="field__label">Needed by</span><input type="date" [(ngModel)]="draft.dueOn" name="due" /></label>
        <label class="field"><span class="field__label">Priority</span>
          <select [(ngModel)]="draft.priority" name="priority">
            @for (item of priorities; track item) {
              <option [value]="item">{{ item }}</option>
            }
          </select>
        </label>
      </div>
    </gggs-form-dialog>
  `,
})
export class CrmPresalesPage {
  private readonly api = inject(CrmApi);
  private readonly router = inject(Router);
  private readonly permissions = inject(PermissionStore);

  protected readonly canRequest = this.permissions.has('crm.deal.manage') || this.permissions.has('crm.presales.manage');
  protected readonly canEstimate = this.permissions.has('crm.presales.manage');
  protected readonly labels = PRESALES_LABEL;
  protected readonly priorityTone = PRIORITY_TONE;
  protected readonly estimateTone = ESTIMATE_TONE;
  protected readonly priorities = PRIORITIES;
  protected readonly filters: readonly { key: PresalesFilter; label: string }[] = [
    { key: 'all', label: 'All' },
    { key: 'need', label: 'Needs an estimate' },
    { key: 'approval', label: 'In approval' },
    { key: 'approved', label: 'Approved' },
  ];

  protected readonly lines = signal<readonly PresalesLine[] | null>(null);
  protected readonly filter = signal<PresalesFilter>('all');
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly requestOpen = signal(false);
  protected readonly formError = signal<string | null>(null);
  protected readonly deals = signal<readonly DealRow[] | null>(null);
  protected draft = emptyRequest();

  protected readonly counts = computed(() => {
    const list = this.lines() ?? [];
    return Object.fromEntries(this.filters.map((f) => [f.key, list.filter((line) => matches(line, f.key)).length])) as Record<PresalesFilter, number>;
  });
  protected readonly shown = computed(() => (this.lines() ?? []).filter((line) => matches(line, this.filter())));

  constructor() {
    void this.load();
  }

  private async load(): Promise<void> {
    try {
      const [requests, estimates] = await Promise.all([this.api.presales(), this.api.estimates()]);
      this.lines.set(combine(requests, estimates));
    } catch (error) {
      this.error.set(errorText(error, 'Presales could not be loaded.'));
    }
  }

  protected date(iso: string | null): string {
    return shortDate(iso);
  }

  protected money(value: number, currency: string): string {
    return money(value, currency);
  }

  protected openLine(line: PresalesLine): void {
    if (line.request) {
      this.openRequest(line.request.id);
    } else if (line.estimate) {
      this.openEstimate(line.estimate.id);
    }
  }

  protected openRequest(id: string): void {
    void this.router.navigate(['/crm/presales', id]);
  }

  protected openEstimate(id: string): void {
    void this.router.navigate(['/crm/presales/estimates', id]);
  }

  /** Same starting lines as Start an estimate on the request page; the request moves to Estimation. */
  protected async startEstimate(request: PresalesRow): Promise<void> {
    this.busy.set(true);
    try {
      const created = await this.api.saveEstimate(null, { dealId: request.dealId, lines: [{ role: 'Solution architect', hours: 40, rate: 3000 }, { role: 'Developer', hours: 320, rate: 1600 }], contingencyPercent: 10, marginPercent: 25, assumptions: null });
      await this.api.presalesStatus(request.id, 'Estimation');
      this.openEstimate(created.row.id);
    } catch (error) {
      this.error.set(errorText(error, 'The estimate could not be started.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected newRequest(): void {
    this.draft = emptyRequest();
    this.formError.set(null);
    this.requestOpen.set(true);
    if (!this.deals()) {
      this.api.deals({ open: true }).then(
        (list) => this.deals.set(list.items.filter((deal) => deal.stageKind === 'Open')),
        (error: unknown) => this.formError.set(errorText(error, 'The deals could not be loaded.')),
      );
    }
  }

  protected async sendRequest(): Promise<void> {
    if (!this.draft.dealId) {
      this.formError.set('Choose the deal.');
      return;
    }
    if (!this.draft.title.trim()) {
      this.formError.set('Say what is needed.');
      return;
    }

    this.busy.set(true);
    try {
      await this.api.savePresales(null, {
        dealId: this.draft.dealId, title: this.draft.title.trim(), requirements: this.draft.requirements || null, priority: this.draft.priority,
        ownerEmployeeId: this.draft.ownerEmployeeId, dueOn: this.draft.dueOn || null,
      });
      this.requestOpen.set(false);
      this.filter.set('all');
      await this.load();
    } catch (error) {
      this.formError.set(errorText(error, 'The request could not be sent.'));
    } finally {
      this.busy.set(false);
    }
  }
}

/** A blank New request form: due in a week, normal priority. */
function emptyRequest(): { dealId: string; title: string; requirements: string; ownerEmployeeId: string | null; dueOn: string; priority: TicketPriority } {
  return { dealId: '', title: '', requirements: '', ownerEmployeeId: null, dueOn: addDays(today(), 7), priority: 'Normal' };
}

function matches(line: PresalesLine, filter: PresalesFilter): boolean {
  switch (filter) {
    case 'need':
      return !!line.request && !line.estimate;
    case 'approval':
      return line.estimate?.status === 'Submitted';
    case 'approved':
      return line.estimate?.status === 'Approved';
    default:
      return true;
  }
}

/** Requests with their deal's latest estimate, then deals that have an estimate but no request. */
function combine(requests: readonly PresalesRow[], estimates: readonly EstimateRow[]): PresalesLine[] {
  const latest = new Map<string, EstimateRow>();
  for (const estimate of estimates) {
    const current = latest.get(estimate.dealId);
    if (!current || estimate.version > current.version) {
      latest.set(estimate.dealId, estimate);
    }
  }

  const asked = new Set(requests.map((request) => request.dealId));
  return [
    ...requests.map((request) => ({ key: request.id, request, estimate: latest.get(request.dealId) ?? null, dealName: request.dealName, companyName: request.companyName })),
    ...[...latest.values()]
      .filter((estimate) => !asked.has(estimate.dealId))
      .map((estimate) => ({ key: `estimate-${estimate.id}`, request: null, estimate, dealName: estimate.dealName, companyName: estimate.companyName })),
  ];
}

/** A presales request: its status, who has it, what the customer needs, and its estimates. */
@Component({
  selector: 'gggs-crm-presales-request-page',
  imports: [FormsModule, RouterLink, Skeleton, EmployeeSelect, CrmChip],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-flow.css'],
  template: `
    <div class="crm">
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (request(); as r) {
        <div class="crm-head">
          <div>
            <a class="crm-sub" routerLink="/crm/presales">← Presales</a>
            <h1>{{ r.row.title }}</h1>
            <p><a [routerLink]="['/crm/pipeline', r.row.dealId]">{{ r.row.dealName }}</a> · {{ r.row.companyName }} · asked by {{ r.requestedByName ?? 'a colleague' }}</p>
          </div>
          <div class="crm-acts">
            @if (r.estimates.length) {
              <a class="btn btn--primary" [routerLink]="['/crm/presales/estimates', r.estimates[0].id]">Open estimate v{{ r.estimates[0].version }}</a>
            } @else if (canManage) {
              <button type="button" class="btn btn--primary" [disabled]="busy()" (click)="startEstimate(r)">Start an estimate</button>
            }
          </div>
        </div>
        <div class="crm-path">
          @for (s of statuses; track s; let i = $index) {
            <button type="button" [class.crm-done]="i < index()" [class.crm-cur]="i === index()" [disabled]="!canManage || busy()" (click)="setStatus(s)">{{ labels[s] }}</button>
          }
        </div>
        <div class="crm-g2">
          <section class="crm-card"><h3>What the customer needs</h3><p style="margin: 0; white-space: pre-line">{{ r.requirements ?? 'Not written down yet.' }}</p></section>
          <section class="crm-card">
            <h3>Request</h3>
            <dl class="crm-dl">
              <dt>Priority</dt><dd><gggs-crm-chip [label]="r.row.priority" /></dd>
              <dt>Due</dt><dd>{{ date(r.row.dueOn) }}</dd>
              <dt>Presales owner</dt>
              <dd>
                @if (canManage) {
                  <gggs-employee-select everyone [ngModel]="r.row.ownerEmployeeId" (ngModelChange)="reassign(r, $event)" />
                } @else {
                  {{ r.row.ownerName ?? 'Not assigned' }}
                }
              </dd>
            </dl>
          </section>
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="8" />
      }
    </div>
  `,
})
export class CrmPresalesRequestPage {
  private readonly api = inject(CrmApi);
  private readonly router = inject(Router);
  readonly id = input.required<string>();
  protected readonly canManage = inject(PermissionStore).has('crm.presales.manage');
  protected readonly statuses = PRESALES_STATUSES;
  protected readonly labels = PRESALES_LABEL;
  protected readonly request = signal<PresalesDetail | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly index = computed(() => this.statuses.indexOf(this.request()?.row.status ?? 'New'));

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => this.api.presalesRequest(id).then((r) => this.request.set(r), (error: unknown) => this.error.set(errorText(error, 'The request could not be loaded.'))));
    });
  }

  protected date(iso: string | null): string {
    return shortDate(iso);
  }

  private async act(call: () => Promise<PresalesDetail>): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      this.request.set(await call());
    } catch (error) {
      this.error.set(errorText(error, 'That did not work.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected setStatus(status: PresalesStatus): void {
    void this.act(() => this.api.presalesStatus(this.id(), status));
  }

  protected reassign(r: PresalesDetail, ownerEmployeeId: string | null): void {
    if (ownerEmployeeId !== r.row.ownerEmployeeId) {
      void this.act(() => this.api.savePresales(this.id(), { dealId: r.row.dealId, title: r.row.title, requirements: r.requirements, priority: r.row.priority, ownerEmployeeId, dueOn: r.row.dueOn }));
    }
  }

  protected async startEstimate(r: PresalesDetail): Promise<void> {
    this.busy.set(true);
    try {
      const created = await this.api.saveEstimate(null, { dealId: r.row.dealId, lines: [{ role: 'Solution architect', hours: 40, rate: 3000 }, { role: 'Developer', hours: 320, rate: 1600 }], contingencyPercent: 10, marginPercent: 25, assumptions: r.requirements });
      await this.api.presalesStatus(this.id(), 'Estimation');
      void this.router.navigate(['/crm/presales/estimates', created.row.id]);
    } catch (error) {
      this.error.set(errorText(error, 'The estimate could not be started.'));
    } finally {
      this.busy.set(false);
    }
  }
}

/** An estimate: edit roles, hours and rates while it is a draft; the totals follow as you type. */
@Component({
  selector: 'gggs-crm-estimate-page',
  imports: [FormsModule, RouterLink, Skeleton, CrmChip],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-doc.css', './styles/crm-edit.css'],
  template: `
    <div class="crm">
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (estimate(); as e) {
        <div class="crm-head">
          <div>
            <a class="crm-sub" routerLink="/crm/presales">← Presales</a>
            <h1>Estimate v{{ e.row.version }}: {{ e.row.dealName }}</h1>
            <p>{{ e.row.companyName }} · <gggs-crm-chip [label]="e.row.status" [tone]="tones[e.row.status]" /></p>
          </div>
          <div class="crm-acts">
            <a class="btn" [routerLink]="['/crm/pipeline', e.row.dealId]">Open deal</a>
            @if (canManage && editable()) {
              <button type="button" class="btn" [disabled]="busy()" (click)="save()">Save</button>
              <button type="button" class="btn btn--primary" [disabled]="busy()" (click)="submit()">Submit for approval</button>
            } @else if (canManage && e.row.status !== 'Superseded') {
              <button type="button" class="btn" [disabled]="busy()" (click)="revise()">New version</button>
            }
            @if (e.row.workflowInstanceId && e.row.status === 'Submitted') {
              <a class="btn btn--primary" [routerLink]="['/approvals/requests', e.row.workflowInstanceId]">Open in Approvals</a>
            }
          </div>
        </div>
        @if (e.row.status === 'Submitted') {
          <div class="crm-note">Waiting in Approvals. It can change again once it is approved (as a new version) or rejected.</div>
        } @else if (e.row.status === 'Rejected') {
          <div class="crm-note crm-note--warn">Rejected in Approvals. Change it and submit again.</div>
        }
        <div class="table-wrap">
          <table class="table crm-table">
            <thead><tr><th>Role</th><th class="crm-r">Hours</th><th class="crm-r">Rate per hour</th><th class="crm-r">Cost</th><th><span class="sr-only">Remove</span></th></tr></thead>
            <tbody>
              @for (line of lines(); track $index; let i = $index) {
                <tr>
                  <td><input type="text" maxlength="100" style="width: 100%" [disabled]="!editable()" [ngModel]="line.role" (ngModelChange)="setLine(i, 'role', $event)" aria-label="Role" /></td>
                  <td class="crm-r"><input type="number" min="0" style="width: 6rem; text-align: right" [disabled]="!editable()" [ngModel]="line.hours" (ngModelChange)="setLine(i, 'hours', +$event || 0)" aria-label="Hours" /></td>
                  <td class="crm-r"><input type="number" min="0" style="width: 7rem; text-align: right" [disabled]="!editable()" [ngModel]="line.rate" (ngModelChange)="setLine(i, 'rate', +$event || 0)" aria-label="Rate per hour" /></td>
                  <td class="crm-r">{{ full(line.hours * line.rate, e.row.currency) }}</td>
                  <td>@if (editable()) {<button type="button" class="btn btn--sm btn--ghost" (click)="removeLine(i)" aria-label="Remove role"><i class="pi pi-times" aria-hidden="true"></i></button>}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
        @if (editable()) {
          <div><button type="button" class="btn btn--sm" (click)="addLine()"><i class="pi pi-plus" aria-hidden="true"></i> Add a role</button></div>
        }
        <div class="crm-g2">
          <section class="crm-card">
            <h3>Assumptions</h3>
            <div class="form-grid">
              <label class="field"><span class="field__label">Contingency %</span><input type="number" min="0" max="100" [disabled]="!editable()" [ngModel]="contingency()" (ngModelChange)="contingency.set(+$event || 0)" /></label>
              <label class="field"><span class="field__label">Margin %</span><input type="number" min="-50" max="300" [disabled]="!editable()" [ngModel]="margin()" (ngModelChange)="margin.set(+$event || 0)" /></label>
              <label class="field form-grid__full"><span class="field__label">Assumptions and exclusions</span><textarea rows="4" maxlength="4000" [disabled]="!editable()" [ngModel]="assumptions()" (ngModelChange)="assumptions.set($event)"></textarea></label>
            </div>
          </section>
          <section class="crm-card">
            <h3>Totals</h3>
            <dl class="crm-dl">
              <dt>Hours</dt><dd>{{ totals().hours }}</dd>
              <dt>Cost</dt><dd>{{ full(totals().cost, e.row.currency) }}</dd>
              <dt>With {{ contingency() }}% contingency</dt><dd>{{ full(totals().withContingency, e.row.currency) }}</dd>
              <dt>Price at {{ margin() }}% margin</dt><dd style="font-size: 1.25rem; font-weight: 700">{{ full(totals().price, e.row.currency) }}</dd>
            </dl>
          </section>
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="10" />
      }
    </div>
  `,
})
export class CrmEstimatePage {
  private readonly api = inject(CrmApi);
  private readonly router = inject(Router);
  readonly id = input.required<string>();
  protected readonly canManage = inject(PermissionStore).has('crm.presales.manage');
  protected readonly tones = ESTIMATE_TONE;
  protected readonly estimate = signal<EstimateDetail | null>(null);
  protected readonly lines = signal<readonly EstimateLine[]>([]);
  protected readonly contingency = signal(10);
  protected readonly margin = signal(25);
  protected readonly assumptions = signal('');
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly editable = computed(() => ['Draft', 'Rejected'].includes(this.estimate()?.row.status ?? '') && this.canManage);
  protected readonly totals = computed(() => {
    const cost = this.lines().reduce((sum, line) => sum + line.hours * line.rate, 0);
    const withContingency = cost * (1 + this.contingency() / 100);
    return { hours: this.lines().reduce((sum, line) => sum + line.hours, 0), cost, withContingency, price: Math.round(withContingency * (1 + this.margin() / 100)) };
  });

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => this.api.estimate(id).then((e) => this.show(e), (error: unknown) => this.error.set(errorText(error, 'The estimate could not be loaded.'))));
    });
  }

  private show(e: EstimateDetail): void {
    this.estimate.set(e);
    this.lines.set(e.lines);
    this.contingency.set(e.contingencyPercent);
    this.margin.set(e.marginPercent);
    this.assumptions.set(e.assumptions ?? '');
    this.error.set(null);
  }

  protected full(value: number, currency: string): string {
    return fullMoney(value, currency);
  }

  protected setLine(index: number, key: keyof EstimateLine, value: string | number): void {
    this.lines.update((lines) => lines.map((line, i) => (i === index ? { ...line, [key]: value } : line)));
  }

  protected addLine(): void {
    this.lines.update((lines) => [...lines, { role: 'New role', hours: 40, rate: 1500 }]);
  }

  protected removeLine(index: number): void {
    this.lines.update((lines) => lines.filter((_, i) => i !== index));
  }

  private body(e: EstimateDetail) {
    return { dealId: e.row.dealId, lines: this.lines(), contingencyPercent: this.contingency(), marginPercent: this.margin(), assumptions: this.assumptions() || null };
  }

  private async act(call: () => Promise<EstimateDetail>): Promise<EstimateDetail | null> {
    this.busy.set(true);
    this.error.set(null);
    try {
      const saved = await call();
      this.show(saved);
      return saved;
    } catch (error) {
      this.error.set(errorText(error, 'That did not work.'));
      return null;
    } finally {
      this.busy.set(false);
    }
  }

  protected save(): void {
    const e = this.estimate();
    if (e) {
      void this.act(() => this.api.saveEstimate(e.row.id, this.body(e)));
    }
  }

  protected async submit(): Promise<void> {
    const e = this.estimate();
    if (e && (await this.act(() => this.api.saveEstimate(e.row.id, this.body(e))))) {
      await this.act(() => this.api.submitEstimate(e.row.id));
    }
  }

  protected async revise(): Promise<void> {
    const e = this.estimate();
    const created = e ? await this.act(() => this.api.reviseEstimate(e.row.id)) : null;
    if (created) {
      void this.router.navigate(['/crm/presales/estimates', created.row.id]);
    }
  }
}
