import { ChangeDetectionStrategy, Component, ViewEncapsulation, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { MessageService } from 'primeng/api';
import { PermissionStore } from '@gggs/core/permissions';
import { Skeleton } from '@gggs/shared/ui';
import { CrmApi } from './crm-api';
import { CrmDealDialog, CrmLostDialog, type DealDialogSeed } from './crm-dialogs';
import type { DealDetail, DealList, DealRow, StageItem } from './crm-models';
import { CrmAvatar, CrmChip, errorText, money, shortDate } from './crm-shared';

/**
 * CRM › Pipeline: open deals by stage. Drag a card to move it; dropping it on Won marks it won and
 * offers the booking, dropping it on Lost asks why.
 */
@Component({
  selector: 'gggs-crm-pipeline-page',
  imports: [FormsModule, Skeleton, CrmAvatar, CrmChip, CrmDealDialog, CrmLostDialog],
  changeDetection: ChangeDetectionStrategy.OnPush,
  encapsulation: ViewEncapsulation.None,
  styleUrls: ['./styles/crm-base.css', './styles/crm-parts.css', './styles/crm-board.css', './styles/crm-flow.css'],
  template: `
    <div class="crm">
      <div class="crm-head">
        <div><h1>Pipeline</h1><p>{{ openCount() }} open deals worth {{ money(openAmount(), list()?.currency ?? 'INR') }}. Drag a card to change its stage; Won and Lost show the last year.</p></div>
        @if (canManage) {
          <div class="crm-acts"><button type="button" class="btn btn--primary" (click)="newDeal()"><i class="pi pi-plus" aria-hidden="true"></i> New deal</button></div>
        }
      </div>
      <div class="crm-filters">
        <select [ngModel]="owner()" (ngModelChange)="owner.set($event)" aria-label="Owner">
          <option value="">Everyone I can see</option>
          @for (person of owners(); track person.id) {
            <option [value]="person.id">{{ person.name }}</option>
          }
        </select>
        <button type="button" class="crm-pill" [attr.aria-pressed]="view() === 'board'" (click)="view.set('board')">Board</button>
        <button type="button" class="crm-pill" [attr.aria-pressed]="view() === 'list'" (click)="view.set('list')">List</button>
        <span class="grow"></span>
        <input type="search" placeholder="Search deal or company" [value]="q()" (input)="q.set($any($event.target).value)" aria-label="Search deals" />
      </div>
      @if (error()) {
        <p class="alert alert--danger" role="alert">{{ error() }}</p>
      }
      @if (list(); as l) {
        @if (view() === 'board') {
          <div class="crm-board">
            @for (stage of l.stages; track stage.id) {
              <section class="crm-col" [class.crm-col--over]="over() === stage.id" (dragover)="dragOver($event, stage.id)" (dragleave)="over.set(null)" (drop)="drop($event, stage)">
                <header><i [style.background]="stage.colour"></i><b>{{ stage.name }}</b><span>{{ inStage(stage.id).length }}</span><em>{{ money(sumOf(inStage(stage.id)), l.currency) }}{{ stage.kind === 'Open' ? ' · ' + stage.probability + '%' : '' }}</em></header>
                <div class="crm-cards">
                  @for (deal of inStage(stage.id); track deal.id) {
                    <button type="button" class="crm-deal" [class.crm-deal--dragging]="dragging() === deal.id" [draggable]="canManage" (dragstart)="dragging.set(deal.id)" (dragend)="dragging.set(null)" (click)="open(deal.id)">
                      <b>{{ deal.name }}</b>
                      <span>{{ deal.companyName }}</span>
                      <div><strong>{{ money(deal.amount, deal.currency) }}</strong><small>{{ date(deal.closeOn) }}</small><gggs-crm-avatar [name]="deal.ownerName" /></div>
                      @if (deal.stageKind === 'Open' && deal.daysInStage > 21) {
                        <span class="crm-stale">{{ deal.daysInStage }} days in this stage</span>
                      }
                      @if (deal.lostReason) {
                        <span class="crm-stale" style="color: var(--gggs-color-danger)">Lost: {{ deal.lostReason }}</span>
                      }
                      @if (deal.bookingReference) {
                        <span class="crm-sub">Booking {{ deal.bookingReference }}</span>
                      }
                    </button>
                  } @empty {
                    <p class="crm-hint">{{ canManage ? 'Drop a deal here' : 'No deals' }}</p>
                  }
                </div>
              </section>
            }
          </div>
        } @else {
          <div class="table-wrap">
            <table class="table crm-table">
              <thead><tr><th>Deal</th><th>Company</th><th>Stage</th><th>Close</th><th>Owner</th><th class="crm-r">Amount</th></tr></thead>
              <tbody>
                @for (deal of shown(); track deal.id) {
                  <tr class="crm-link" (click)="open(deal.id)">
                    <td><b>{{ deal.name }}</b></td>
                    <td>{{ deal.companyName }}</td>
                    <td><gggs-crm-chip [label]="deal.stageName" [tone]="deal.stageKind === 'Won' ? 'ok' : deal.stageKind === 'Lost' ? 'bad' : ''" /></td>
                    <td>{{ date(deal.closeOn) }}</td>
                    <td><gggs-crm-avatar [name]="deal.ownerName" /></td>
                    <td class="crm-r">{{ money(deal.amount, deal.currency) }}</td>
                  </tr>
                } @empty {
                  <tr><td colspan="6" class="crm-empty">No deals match.</td></tr>
                }
              </tbody>
            </table>
          </div>
        }
      } @else if (!error()) {
        <gggs-skeleton [lines]="10" />
      }
    </div>
    <gggs-crm-deal-dialog [(visible)]="dealOpen" [seed]="seed()" (saved)="created($event)" />
    <gggs-crm-lost-dialog [(visible)]="lostOpen" [dealId]="lostId()" (saved)="load()" />
  `,
})
export class CrmPipelinePage {
  private readonly api = inject(CrmApi);
  private readonly router = inject(Router);
  private readonly messages = inject(MessageService);
  protected readonly canManage = inject(PermissionStore).has('crm.deal.manage');
  protected readonly list = signal<DealList | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly view = signal<'board' | 'list'>('board');
  protected readonly owner = signal('');
  protected readonly q = signal('');
  protected readonly dragging = signal<string | null>(null);
  protected readonly over = signal<string | null>(null);
  protected readonly dealOpen = signal(false);
  protected readonly lostOpen = signal(false);
  protected readonly lostId = signal<string | null>(null);
  protected readonly seed = signal<DealDialogSeed | null>(null);

  protected readonly shown = computed(() => {
    const term = this.q().trim().toLowerCase();
    return (this.list()?.items ?? []).filter((deal) => (!this.owner() || deal.ownerEmployeeId === this.owner()) && (!term || deal.name.toLowerCase().includes(term) || deal.companyName.toLowerCase().includes(term)));
  });
  protected readonly owners = computed(() => {
    const seen = new Map<string, string>();
    for (const deal of this.list()?.items ?? []) {
      seen.set(deal.ownerEmployeeId, deal.ownerName ?? 'Former employee');
    }

    return [...seen].map(([id, name]) => ({ id, name })).sort((a, b) => a.name.localeCompare(b.name));
  });
  private readonly byStage = computed(() => {
    const map = new Map<string, DealRow[]>();
    for (const deal of this.shown()) {
      map.set(deal.stageId, [...(map.get(deal.stageId) ?? []), deal]);
    }

    return map;
  });
  protected readonly openCount = computed(() => this.shown().filter((deal) => deal.stageKind === 'Open').length);
  protected readonly openAmount = computed(() => this.sumOf(this.shown().filter((deal) => deal.stageKind === 'Open')));

  constructor() {
    void this.load();
  }

  protected async load(): Promise<void> {
    try {
      this.list.set(await this.api.deals());
      this.error.set(null);
    } catch (error) {
      this.error.set(errorText(error, 'The pipeline could not be loaded.'));
    }
  }

  protected inStage(id: string): readonly DealRow[] {
    return this.byStage().get(id) ?? [];
  }

  protected sumOf(deals: readonly DealRow[]): number {
    return deals.reduce((sum, deal) => sum + deal.amount, 0);
  }

  protected money(value: number, currency: string): string {
    return money(value, currency);
  }

  protected date(iso: string): string {
    return shortDate(iso);
  }

  protected open(id: string): void {
    void this.router.navigate(['/crm/pipeline', id]);
  }

  protected dragOver(event: DragEvent, stageId: string): void {
    if (this.dragging()) {
      event.preventDefault();
      this.over.set(stageId);
    }
  }

  protected async drop(event: DragEvent, stage: StageItem): Promise<void> {
    event.preventDefault();
    this.over.set(null);
    const id = this.dragging();
    this.dragging.set(null);
    const deal = this.list()?.items.find((item) => item.id === id);
    if (!deal || deal.stageId === stage.id) {
      return;
    }

    if (stage.kind === 'Lost') {
      this.lostId.set(deal.id);
      this.lostOpen.set(true);
      return;
    }

    // Move it on the board at once; the server's answer replaces it.
    this.list.update((list) => list && { ...list, items: list.items.map((item) => (item.id === deal.id ? { ...item, stageId: stage.id, stageName: stage.name, stageKind: stage.kind } : item)) });
    try {
      if (stage.kind === 'Won') {
        await this.api.win(deal.id);
        this.messages.add({ severity: 'success', summary: `${deal.name} won`, detail: 'Its handover has started. Record the booking from the deal to create the customer and project.' });
        void this.router.navigate(['/crm/pipeline', deal.id]);
        return;
      }

      await this.api.moveDeal(deal.id, stage.id);
    } catch (error) {
      this.error.set(errorText(error, 'The deal could not be moved.'));
    }

    await this.load();
  }

  protected newDeal(): void {
    this.seed.set({ title: 'New deal', values: {} });
    this.dealOpen.set(true);
  }

  protected created(deal: DealDetail): void {
    void this.router.navigate(['/crm/pipeline', deal.row.id]);
  }
}
