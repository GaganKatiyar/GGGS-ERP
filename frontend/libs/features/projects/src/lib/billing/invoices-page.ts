import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import type { InvoiceListItem } from '@gggs/shared/models';
import { BillingApi } from '@gggs/shared/money';
import { INVOICE_LABEL, day, message, money } from './billing-shared';

type View = 'draft' | 'sent' | 'overdue' | 'paid' | 'cancelled' | 'all';

/** Every invoice across the projects the caller sees the financials of. */
@Component({
  selector: 'gggs-invoices-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./billing-3d.css', './billing-list.css', './billing-form.css'],
  template: `
    <div class="s-head">
      <h1>Invoices</h1>
      <div class="s-end s-pills">
        <span class="s-pill"><b>{{ count('draft') }}</b> drafts</span>
        <span class="s-pill s-pill--info"><b>{{ count('sent') }}</b> awaiting payment</span>
        <span class="s-pill" [class.s-pill--warn]="count('overdue') > 0"><b>{{ count('overdue') }}</b> overdue</span>
        <span class="s-pill s-pill--ok"><b>{{ count('paid') }}</b> paid</span>
      </div>
    </div>

    <section class="s-card s-fill">
      <div class="s-bar">
        <div class="s-seg" role="group" aria-label="Show">
          @for (option of views; track option.key) {
            <button type="button" [attr.aria-pressed]="view() === option.key" (click)="view.set(option.key)">{{ option.label }}</button>
          }
        </div>
        <label class="s-search">
          <i class="pi pi-search" aria-hidden="true"></i>
          <input type="search" placeholder="Search number, project or customer" aria-label="Search" [value]="search()" (input)="search.set($any($event.target).value)" />
        </label>
      </div>
      <div class="s-scroll">
        @if (error(); as e) {
          <p class="s-empty" role="alert">{{ e }}</p>
        } @else if (!loaded()) {
          <p class="s-empty">Loading…</p>
        } @else if (!shown().length) {
          <p class="s-empty">No invoices here.</p>
        } @else {
          <table class="s-table">
            <thead>
              <tr>
                <th scope="col" style="width: 12%">Invoice</th>
                <th scope="col" style="width: 26%">Project · customer</th>
                <th scope="col" class="h-md" style="width: 18%">For</th>
                <th scope="col" class="h-sm" style="width: 10%">Date</th>
                <th scope="col" class="h-sm" style="width: 10%">Due</th>
                <th scope="col" class="r" style="width: 12%">Total</th>
                <th scope="col" style="width: 12%">Status</th>
              </tr>
            </thead>
            <tbody>
              @for (row of shown(); track row.id) {
                <tr class="s-row" tabindex="0" (click)="open(row)" (keydown.enter)="open(row)">
                  <td class="s-strong">{{ row.number }}</td>
                  <td><span class="s-two s-strong">{{ row.projectCode }} {{ row.projectName }}</span><span class="s-two">{{ row.customerName ?? 'No customer' }}</span></td>
                  <td class="h-md"><span class="s-two">{{ row.title ?? '—' }}</span>@if (row.sentTo) {<span class="s-two">To {{ row.sentTo }}</span>}</td>
                  <td class="h-sm">{{ day(row.invoiceDate) }}</td>
                  <td class="h-sm" [class.b-late]="row.isOverdue">{{ day(row.dueDate) }}</td>
                  <td class="r num s-strong">{{ money(row.amount + row.taxAmount, row.currency) }}</td>
                  <td><span [class]="'b-st b-st--' + tone(row)">{{ row.isOverdue ? 'Overdue' : label[row.status] }}</span></td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
      <div class="s-foot"><span>{{ shown().length }} of {{ rows().length }}</span></div>
    </section>
  `,
})
export class InvoicesPage {
  private readonly api = inject(BillingApi);
  private readonly router = inject(Router);

  protected readonly label = INVOICE_LABEL;
  protected readonly day = day;
  protected readonly money = money;
  protected readonly views: readonly { key: View; label: string }[] = [
    { key: 'all', label: 'All' },
    { key: 'draft', label: 'Drafts' },
    { key: 'sent', label: 'Sent' },
    { key: 'overdue', label: 'Overdue' },
    { key: 'paid', label: 'Paid' },
    { key: 'cancelled', label: 'Cancelled' },
  ];

  protected readonly rows = signal<readonly InvoiceListItem[]>([]);
  protected readonly loaded = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly view = signal<View>('all');
  protected readonly search = signal('');
  protected readonly shown = computed(() => {
    const view = this.view();
    const term = this.search().trim().toLowerCase();
    return this.rows().filter(
      (row) => (view === 'all' || this.matches(row, view)) && (!term || `${row.number} ${row.projectCode} ${row.projectName} ${row.customerName ?? ''}`.toLowerCase().includes(term)),
    );
  });

  constructor() {
    void this.load();
  }

  protected count(view: View): number {
    return this.rows().filter((row) => this.matches(row, view)).length;
  }

  protected tone(row: InvoiceListItem): string {
    if (row.isOverdue) {
      return 'crit';
    }
    return { Draft: 'draft', PendingApproval: 'wait', Sent: 'info', Paid: 'paid', Cancelled: 'idle' }[row.status];
  }

  protected open(row: InvoiceListItem): void {
    void this.router.navigate(['/invoicing/invoices', row.id]);
  }

  private matches(row: InvoiceListItem, view: View): boolean {
    switch (view) {
      case 'draft':
        return row.status === 'Draft' || row.status === 'PendingApproval';
      case 'sent':
        return row.status === 'Sent';
      case 'overdue':
        return row.isOverdue;
      case 'paid':
        return row.status === 'Paid';
      case 'cancelled':
        return row.status === 'Cancelled';
      default:
        return true;
    }
  }

  private async load(): Promise<void> {
    try {
      this.rows.set(await this.api.invoices());
    } catch (error) {
      this.error.set(message(error, 'Invoices could not be loaded.'));
    } finally {
      this.loaded.set(true);
    }
  }
}
