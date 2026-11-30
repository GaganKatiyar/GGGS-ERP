import { ChangeDetectionStrategy, Component, ViewEncapsulation, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { PermissionStore } from '@gggs/core/permissions';
import { EmployeeSelect } from '@gggs/shared/employee-reference';
import { FormDialog, Skeleton } from '@gggs/shared/ui';
import { CrmActivity } from './crm-activity';
import { CrmApi } from './crm-api';
import { CrmDealDialog, CrmLostDialog, type DealDialogSeed } from './crm-dialogs';
import type { CrmOptions, DealDetail, TicketPriority } from './crm-models';
import {
  CrmChip, ESTIMATE_TONE, HANDOVER_LABEL, HANDOVER_TONE, LIFECYCLE_TONE, PRESALES_LABEL, PRIORITIES, PROPOSAL_LABEL, PROPOSAL_TONE, addDays, errorText, money, shortDate, today,
} from './crm-shared';

/**
 * A deal: its stage, activity, presales, estimates, proposals and handover, and the step after
 * winning it: recording the Sales booking that creates the customer and the project.
 */
@Component({
  selector: 'gggs-crm-deal-page',
  imports: [FormsModule, RouterLink, Skeleton, FormDialog, EmployeeSelect, CrmChip, CrmActivity, CrmDealDialog, CrmLostDialog],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-flow.css'],
  template: `
    <div class="crm">
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (deal(); as d) {
        <div class="crm-head">
          <div>
            <a class="crm-sub" routerLink="/crm/pipeline">← Pipeline</a>
            <h1>{{ d.row.name }}</h1>
            <p><a [routerLink]="['/crm/companies', d.row.companyId]">{{ d.row.companyName }}</a> · {{ d.row.stageName }} · {{ d.row.ownerName ?? 'No owner' }}</p>
          </div>
          @if (canManage) {
            <div class="crm-acts">
              <button type="button" class="btn" (click)="edit(d)"><i class="pi pi-pencil" aria-hidden="true"></i> Edit</button>
              @if (d.row.stageKind === 'Open') {
                <button type="button" class="btn" (click)="lostOpen.set(true)">Mark lost</button>
                <button type="button" class="btn btn--primary" [disabled]="busy()" (click)="win()"><i class="pi pi-check" aria-hidden="true"></i> Mark won</button>
              }
            </div>
          }
        </div>

        @if (d.row.stageKind === 'Won') {
          @if (d.projectId) {
            <div class="crm-note crm-note--ok">Booking {{ d.row.bookingReference }} is approved: the customer and project exist.
              <a [routerLink]="['/projects', d.projectId]">Open the project</a> · <a [routerLink]="['/clients', d.clientId]">Open the customer</a></div>
          } @else if (d.row.bookingId) {
            <div class="crm-note">Booking {{ d.row.bookingReference }} is in Sales. Approving it creates the customer and the project.
              <a [routerLink]="['/sales/bookings', d.row.bookingId]">Open the booking</a></div>
          } @else {
            <div class="crm-note crm-note--warn">Won. Next, record the booking in Sales: it opens filled in from this deal, and approving it creates the customer and the project.
              @if (canBook) {
                <a class="btn btn--primary btn--sm" routerLink="/sales/bookings/new" [queryParams]="{ deal: d.row.id }">Record the booking</a>
              }
            </div>
          }
        } @else if (d.row.stageKind === 'Lost') {
          <div class="crm-note crm-note--warn">Lost: {{ d.row.lostReason }}. Move it back to an open stage to reopen it.</div>
        }

        <div class="crm-path">
          @for (stage of openStages(); track stage.id; let i = $index) {
            <button type="button" [class.crm-done]="stageIndex() > i || d.row.stageKind === 'Won'" [class.crm-cur]="stage.id === d.row.stageId" [disabled]="!canManage || busy() || !!d.row.bookingId" (click)="move(stage.id)">{{ stage.name }}</button>
          }
          <button type="button" [class.crm-cur]="d.row.stageKind === 'Won'" [disabled]="!canManage || busy() || d.row.stageKind === 'Won'" (click)="win()">Won</button>
        </div>

        <div class="crm-kpis">
          <div class="crm-card crm-kpi"><span>Amount</span><b>{{ money(d.row.amount, d.row.currency) }}</b></div>
          <div class="crm-card crm-kpi"><span>Probability</span><b>{{ d.row.probability }}%</b><span>from the stage</span></div>
          <div class="crm-card crm-kpi"><span>{{ d.closedOn ? 'Closed' : 'Expected close' }}</span><b>{{ date(d.closedOn ?? d.row.closeOn) }}</b></div>
          <div class="crm-card crm-kpi"><span>In this stage</span><b>{{ d.row.daysInStage }} days</b></div>
        </div>

        <div class="crm-g2">
          <div class="crm-stack">
            <section class="crm-card"><h3>Next step</h3><p style="margin: 0">{{ d.nextStep ?? 'Not set. Edit the deal to add one.' }}</p></section>
            <section class="crm-card">
              <h3>Activity</h3>
              <gggs-crm-activity [items]="d.activities" [dealId]="d.row.id" [canLog]="canManage" (changed)="reload()" />
            </section>
          </div>
          <div class="crm-stack">
            <section class="crm-card">
              <h3>Presales and proposal</h3>
              @for (item of d.presales; track item.id) {
                <a class="crm-mini" [routerLink]="['/crm/presales', item.id]"><b>Presales request <gggs-crm-chip [label]="presalesLabel[item.status]" tone="info" /></b><span class="crm-sub">{{ item.title }} · {{ item.ownerName ?? 'not assigned' }}</span></a>
              }
              @for (item of d.estimates; track item.id) {
                @if (item.status !== 'Superseded') {
                  <a class="crm-mini" [routerLink]="['/crm/estimates', item.id]"><b>Estimate v{{ item.version }} <gggs-crm-chip [label]="item.status" [tone]="estimateTone[item.status]" /></b><span class="crm-sub">{{ item.hours }} hours · {{ money(item.price, item.currency) }}</span></a>
                }
              }
              @for (item of d.proposals; track item.id) {
                <a class="crm-mini" [routerLink]="['/crm/proposals', item.id]"><b>Proposal v{{ item.version }} <gggs-crm-chip [label]="proposalLabel[item.status]" [tone]="proposalTone[item.status]" /></b><span class="crm-sub">{{ money(item.net, item.currency) }} after {{ item.discountPercent }}% discount</span></a>
              }
              @if (d.handover; as h) {
                <a class="crm-mini" [routerLink]="['/crm/handovers', h.id]"><b>Handover <gggs-crm-chip [label]="handoverLabel[h.status]" [tone]="handoverTone[h.status]" /></b><span class="crm-sub">{{ h.done }} of {{ h.total }} checklist items done</span></a>
              }
              @if (d.row.stageKind === 'Open') {
                <div class="crm-acts" style="margin-top: 0.6rem">
                  @if (canManage) {
                    <button type="button" class="btn btn--sm" (click)="askPresales(d)">Ask presales for help</button>
                  }
                  @if (canEstimate) {
                    <button type="button" class="btn btn--sm" [disabled]="busy()" (click)="newEstimate(d)">New estimate</button>
                  }
                  @if (canPropose) {
                    <button type="button" class="btn btn--sm" [disabled]="busy()" (click)="newProposal(d)">New proposal</button>
                  }
                </div>
              }
            </section>
            <section class="crm-card">
              <h3>Company and contacts</h3>
              <a class="crm-mini" [routerLink]="['/crm/companies', d.row.companyId]"><b>{{ d.row.companyName }} <gggs-crm-chip [label]="d.companyLifecycle" [tone]="lifecycleTone[d.companyLifecycle]" /></b><span class="crm-sub">{{ d.territoryName ?? 'No territory' }}</span></a>
              @for (contact of d.contacts; track contact.id) {
                <div class="crm-mini"><b>{{ contact.name }}{{ contact.id === d.contactId ? ' · main contact' : '' }}</b><span class="crm-sub">{{ contact.title ?? '' }}{{ contact.email ? ' · ' + contact.email : '' }}</span></div>
              }
            </section>
            <section class="crm-card">
              <h3>Competing against</h3>
              @for (item of d.competitors; track item.id) {
                <a class="crm-mini" routerLink="/crm/competitors"><b>{{ item.name }}</b><span class="crm-sub">{{ item.howToWin ?? 'No battle card yet.' }}</span></a>
              } @empty {
                <p class="crm-hint">None recorded.</p>
              }
            </section>
            <section class="crm-card">
              <h3>Details</h3>
              <dl class="crm-dl">
                <dt>Source</dt><dd>{{ d.source ?? '—' }}</dd>
                <dt>Campaign</dt><dd>{{ d.campaignName ?? '—' }}</dd>
                @if (d.leadId) {
                  <dt>From lead</dt><dd><a [routerLink]="['/crm/leads', d.leadId]">Open the lead</a></dd>
                }
                @if (d.description) {
                  <dt>Need</dt><dd style="white-space: pre-line">{{ d.description }}</dd>
                }
              </dl>
            </section>
          </div>
        </div>
      } @else if (!error()) {
        <gggs-skeleton [lines]="12" />
      }
    </div>
    <gggs-crm-deal-dialog [(visible)]="editOpen" [seed]="seed()" (saved)="deal.set($event)" />
    <gggs-crm-lost-dialog [(visible)]="lostOpen" [dealId]="id()" (saved)="deal.set($event)" />
    <gggs-form-dialog [(visible)]="presalesOpen" title="Ask presales for help" saveLabel="Send request" [busy]="busy()" [error]="formError()" (save)="sendPresales()">
      <div class="form-grid">
        <label class="field form-grid__full"><span class="field__label field__label--required">What is needed</span><input type="text" maxlength="200" [(ngModel)]="request.title" name="title" /></label>
        <label class="field form-grid__full"><span class="field__label">Requirements</span><textarea rows="4" maxlength="4000" [(ngModel)]="request.requirements" name="requirements"></textarea></label>
        <label class="field"><span class="field__label">Presales owner</span><gggs-employee-select [(ngModel)]="request.ownerEmployeeId" name="owner" /></label>
        <label class="field"><span class="field__label">Needed by</span><input type="date" [(ngModel)]="request.dueOn" name="due" /></label>
        <label class="field"><span class="field__label">Priority</span>
          <select [(ngModel)]="request.priority" name="priority">
            @for (item of priorities; track item) {
              <option [value]="item">{{ item }}</option>
            }
          </select>
        </label>
      </div>
    </gggs-form-dialog>
  `,
})
export class CrmDealPage {
  private readonly api = inject(CrmApi);
  private readonly router = inject(Router);
  private readonly permissions = inject(PermissionStore);

  readonly id = input.required<string>();

  protected readonly canManage = this.permissions.has('crm.deal.manage');
  protected readonly canEstimate = this.permissions.has('crm.presales.manage');
  protected readonly canPropose = this.permissions.has('crm.proposal.manage');
  protected readonly canBook = this.permissions.has('sales.booking.create');
  protected readonly priorities = PRIORITIES;
  protected readonly presalesLabel = PRESALES_LABEL;
  protected readonly estimateTone = ESTIMATE_TONE;
  protected readonly proposalLabel = PROPOSAL_LABEL;
  protected readonly proposalTone = PROPOSAL_TONE;
  protected readonly handoverLabel = HANDOVER_LABEL;
  protected readonly handoverTone = HANDOVER_TONE;
  protected readonly lifecycleTone = LIFECYCLE_TONE;
  protected readonly deal = signal<DealDetail | null>(null);
  protected readonly options = signal<CrmOptions | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly formError = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly editOpen = signal(false);
  protected readonly lostOpen = signal(false);
  protected readonly presalesOpen = signal(false);
  protected readonly seed = signal<DealDialogSeed | null>(null);
  protected request: { title: string; requirements: string; ownerEmployeeId: string | null; dueOn: string; priority: TicketPriority } = { title: '', requirements: '', ownerEmployeeId: null, dueOn: '', priority: 'Normal' };
  protected readonly openStages = computed(() => (this.options()?.stages ?? []).filter((stage) => stage.kind === 'Open'));
  protected readonly stageIndex = computed(() => this.openStages().findIndex((stage) => stage.id === this.deal()?.row.stageId));

  constructor() {
    void this.api.options().then((options) => this.options.set(options));
    effect(() => {
      const id = this.id();
      untracked(() => void this.load(id));
    });
  }

  private async load(id: string): Promise<void> {
    try {
      this.deal.set(await this.api.deal(id));
      this.error.set(null);
    } catch (error) {
      this.error.set(errorText(error, 'The deal could not be loaded.'));
    }
  }

  protected reload(): void {
    void this.load(this.id());
  }

  protected money(value: number, currency: string): string {
    return money(value, currency);
  }

  protected date(iso: string | null): string {
    return shortDate(iso);
  }

  private async act(call: () => Promise<DealDetail>): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      this.deal.set(await call());
    } catch (error) {
      this.error.set(errorText(error, 'That did not work.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected move(stageId: string): void {
    void this.act(() => this.api.moveDeal(this.id(), stageId));
  }

  protected win(): void {
    void this.act(() => this.api.win(this.id()));
  }

  protected edit(d: DealDetail): void {
    this.seed.set({
      title: 'Edit deal',
      dealId: d.row.id,
      values: {
        name: d.row.name, companyId: d.row.companyId, contactId: d.contactId, amount: d.row.amount, currency: d.row.currency, closeOn: d.row.closeOn, nextStep: d.nextStep,
        source: d.source, description: d.description, campaignId: d.campaignId, competitorIds: d.competitors.map((item) => item.id), ownerEmployeeId: d.row.ownerEmployeeId,
      },
    });
    this.editOpen.set(true);
  }

  protected askPresales(d: DealDetail): void {
    this.request = { title: `Solution and estimate for ${d.row.name}`, requirements: d.description ?? '', ownerEmployeeId: null, dueOn: addDays(today(), 7), priority: 'Normal' };
    this.formError.set(null);
    this.presalesOpen.set(true);
  }

  protected async sendPresales(): Promise<void> {
    if (!this.request.title.trim()) {
      this.formError.set('Say what is needed.');
      return;
    }

    this.busy.set(true);
    try {
      const created = await this.api.savePresales(null, {
        dealId: this.id(), title: this.request.title.trim(), requirements: this.request.requirements || null, priority: this.request.priority,
        ownerEmployeeId: this.request.ownerEmployeeId, dueOn: this.request.dueOn || null,
      });
      this.presalesOpen.set(false);
      void this.router.navigate(['/crm/presales', created.row.id]);
    } catch (error) {
      this.formError.set(errorText(error, 'The request could not be sent.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected async newEstimate(d: DealDetail): Promise<void> {
    this.busy.set(true);
    try {
      const created = await this.api.saveEstimate(null, { dealId: d.row.id, lines: [{ role: 'Solution architect', hours: 40, rate: 3000 }, { role: 'Developer', hours: 320, rate: 1600 }], contingencyPercent: 10, marginPercent: 25, assumptions: null });
      void this.router.navigate(['/crm/estimates', created.row.id]);
    } catch (error) {
      this.error.set(errorText(error, 'The estimate could not be started.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected async newProposal(d: DealDetail): Promise<void> {
    const estimate = d.estimates.find((item) => item.status === 'Approved') ?? d.estimates.find((item) => item.status !== 'Superseded');
    this.busy.set(true);
    try {
      const created = await this.api.saveProposal(null, {
        dealId: d.row.id, title: d.row.name, estimateId: estimate?.id ?? null, grossAmount: estimate?.price ?? d.row.amount, currency: d.row.currency, discountPercent: 0,
        validUntil: addDays(today(), 30), scope: d.description, terms: 'Prices exclude GST. Payment 30 days from invoice.',
      });
      void this.router.navigate(['/crm/proposals', created.row.id]);
    } catch (error) {
      this.error.set(errorText(error, 'The proposal could not be started.'));
    } finally {
      this.busy.set(false);
    }
  }
}
