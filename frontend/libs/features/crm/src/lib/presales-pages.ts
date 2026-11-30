import { ChangeDetectionStrategy, Component, ViewEncapsulation, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { EmployeeSelect } from '@gggs/shared/employee-reference';
import { Skeleton } from '@gggs/shared/ui';
import { CrmApi } from './crm-api';
import type { EstimateDetail, EstimateLine, EstimateRow, PresalesDetail, PresalesRow, PresalesStatus } from './crm-models';
import { CrmAvatar, CrmChip, ESTIMATE_TONE, PRESALES_LABEL, PRESALES_STATUSES, PRIORITY_TONE, errorText, fullMoney, money, shortDate } from './crm-shared';

/** CRM › Requests: what reps have asked presales for, by status and due date. */
@Component({
  selector: 'gggs-crm-presales-page',
  imports: [Skeleton, CrmAvatar, CrmChip],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css'],
  template: `
    <div class="crm">
      <div class="crm-head"><div><h1>Presales requests</h1><p>Reps ask from a deal. Presales engineers are employees; book their time through Resources when a request becomes real work.</p></div></div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (rows(); as list) {
        <div class="table-wrap">
          <table class="table crm-table">
            <thead><tr><th>Request</th><th>Deal</th><th>Status</th><th>Priority</th><th>Presales owner</th><th>Due</th></tr></thead>
            <tbody>
              @for (row of list; track row.id) {
                <tr class="crm-link" (click)="open(row.id)">
                  <td><b>{{ row.title }}</b></td>
                  <td>{{ row.dealName }}<span class="crm-sub">{{ row.companyName }}</span></td>
                  <td><gggs-crm-chip [label]="labels[row.status]" [tone]="row.status === 'Completed' ? 'ok' : 'info'" /></td>
                  <td><gggs-crm-chip [label]="row.priority" [tone]="priorityTone[row.priority]" /></td>
                  <td><span class="crm-person"><gggs-crm-avatar [name]="row.ownerName" />{{ row.ownerName ?? 'Not assigned' }}</span></td>
                  <td>{{ date(row.dueOn) }}</td>
                </tr>
              } @empty {
                <tr><td colspan="6" class="crm-empty">No requests. Ask presales from a deal.</td></tr>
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
export class CrmPresalesPage {
  private readonly api = inject(CrmApi);
  private readonly router = inject(Router);
  protected readonly labels = PRESALES_LABEL;
  protected readonly priorityTone = PRIORITY_TONE;
  protected readonly rows = signal<readonly PresalesRow[] | null>(null);
  protected readonly error = signal<string | null>(null);

  constructor() {
    this.api.presales().then((rows) => this.rows.set(rows), (error: unknown) => this.error.set(errorText(error, 'The requests could not be loaded.')));
  }

  protected date(iso: string | null): string {
    return shortDate(iso);
  }

  protected open(id: string): void {
    void this.router.navigate(['/crm/presales', id]);
  }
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
            <a class="crm-sub" routerLink="/crm/presales">← Presales requests</a>
            <h1>{{ r.row.title }}</h1>
            <p><a [routerLink]="['/crm/pipeline', r.row.dealId]">{{ r.row.dealName }}</a> · {{ r.row.companyName }} · asked by {{ r.requestedByName ?? 'a colleague' }}</p>
          </div>
          <div class="crm-acts">
            @if (r.estimates.length) {
              <a class="btn btn--primary" [routerLink]="['/crm/estimates', r.estimates[0].id]">Open estimate v{{ r.estimates[0].version }}</a>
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
                  <gggs-employee-select [ngModel]="r.row.ownerEmployeeId" (ngModelChange)="reassign(r, $event)" />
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
      void this.router.navigate(['/crm/estimates', created.row.id]);
    } catch (error) {
      this.error.set(errorText(error, 'The estimate could not be started.'));
    } finally {
      this.busy.set(false);
    }
  }
}

/** CRM › Estimates: the current version of every deal's estimate. */
@Component({
  selector: 'gggs-crm-estimates-page',
  imports: [Skeleton, CrmChip],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css'],
  template: `
    <div class="crm">
      <div class="crm-head"><div><h1>Estimates</h1><p>Roles, hours and rates, with contingency and margin, giving the price. Submitting one sends it to Approvals.</p></div></div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (rows(); as list) {
        <div class="table-wrap">
          <table class="table crm-table">
            <thead><tr><th>Deal</th><th>Version</th><th>Status</th><th class="crm-r">Hours</th><th class="crm-r">Price</th><th>Updated</th></tr></thead>
            <tbody>
              @for (row of list; track row.id) {
                <tr class="crm-link" (click)="open(row.id)">
                  <td><b>{{ row.dealName }}</b><span class="crm-sub">{{ row.companyName }}</span></td>
                  <td>v{{ row.version }}</td>
                  <td><gggs-crm-chip [label]="row.status" [tone]="tones[row.status]" /></td>
                  <td class="crm-r">{{ row.hours }}</td>
                  <td class="crm-r">{{ money(row.price, row.currency) }}</td>
                  <td>{{ date(row.updatedAt) }}</td>
                </tr>
              } @empty {
                <tr><td colspan="6" class="crm-empty">No estimates yet. Start one from a deal or a presales request.</td></tr>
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
export class CrmEstimatesPage {
  private readonly api = inject(CrmApi);
  private readonly router = inject(Router);
  protected readonly tones = ESTIMATE_TONE;
  protected readonly rows = signal<readonly EstimateRow[] | null>(null);
  protected readonly error = signal<string | null>(null);

  constructor() {
    this.api.estimates().then((rows) => this.rows.set(rows), (error: unknown) => this.error.set(errorText(error, 'The estimates could not be loaded.')));
  }

  protected money(value: number, currency: string): string {
    return money(value, currency);
  }

  protected date(iso: string): string {
    return shortDate(iso);
  }

  protected open(id: string): void {
    void this.router.navigate(['/crm/estimates', id]);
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
            <a class="crm-sub" routerLink="/crm/estimates">← Estimates</a>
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
      void this.router.navigate(['/crm/estimates', created.row.id]);
    }
  }
}
