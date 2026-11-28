import { ChangeDetectionStrategy, Component, ElementRef, computed, effect, inject, input, signal, untracked, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ConfirmationService } from 'primeng/api';
import type { InvoiceDocument } from '@gggs/shared/models';
import { BillingApi, ProjectFinancialsApi } from '@gggs/shared/money';
import { SidePanel } from '@gggs/shared/ui';
import { INVOICE_LABEL, day, hours, isTimeBased, message, money, period } from './billing-shared';
import { InvoiceCollection } from './invoice-collection';
import { InvoicePaper } from './invoice-paper';
import { paperFromDocument } from './invoice-paper-data';

/** Styles for the printed copy: the printing frame does not carry the page's own styles. */
const PRINT_CSS = `
  @page { size: A4; margin: 10mm; }
  .gp { max-width: none !important; min-height: 272mm !important; padding: 0 !important; }
  * { box-sizing: border-box; }
  body { margin: 0; font: 11pt/1.45 Inter, 'Segoe UI', Arial, sans-serif; color: #111827; }
  .i-paper { padding: 0; break-after: page; }
  .i-paper:last-child { break-after: auto; }
  .i-row { display: flex; justify-content: space-between; gap: 16px; flex-wrap: wrap; }
  .i-title { font-size: 20pt; font-weight: 700; letter-spacing: .04em; }
  .i-label { font-size: 8pt; font-weight: 700; letter-spacing: .06em; color: #4b5563; text-transform: uppercase; }
  .i-muted { color: #4b5563; }
  .i-right { text-align: right; }
  .i-parties { display: grid; grid-template-columns: 1fr 1fr; gap: 16px; margin: 18px 0; }
  table { width: 100%; border-collapse: collapse; margin-top: 8px; }
  th { text-align: left; font-size: 9pt; border-bottom: 2px solid #111827; padding: 6px 4px; }
  td { padding: 6px 4px; border-bottom: 1px solid #e5e7eb; vertical-align: top; }
  .num { text-align: right; font-variant-numeric: tabular-nums; }
  .i-totals { margin-left: auto; width: 280px; margin-top: 12px; }
  .i-totals div { display: flex; justify-content: space-between; padding: 3px 0; }
  .i-grand { border-top: 2px solid #111827; font-weight: 700; font-size: 13pt; padding-top: 6px !important; }
  .i-foot { margin-top: 18px; border-top: 1px solid #e5e7eb; padding-top: 10px; font-size: 9pt; color: #4b5563; }
  .i-sub { display: block; font-size: 9pt; color: #4b5563; }
`;

/** One invoice: the document as it prints and as the customer receives it, and sending it, recording payment or cancelling. */
@Component({
  selector: 'gggs-invoice-page',
  imports: [RouterLink, SidePanel, InvoicePaper, InvoiceCollection],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./billing-3d.css', './billing-list.css', './billing-form.css'],
  styles: `
    .v-top { display: flex; flex-wrap: wrap; gap: 0.75rem; justify-content: space-between; align-items: center; }
    .v-acts { display: flex; flex-wrap: wrap; gap: 0.5rem; align-items: center; }
    .v-layout { display: flex; flex-wrap: wrap; gap: 0.75rem; align-items: flex-start; }
    .v-side { flex: 1 1 16rem; max-width: 100%; }
    .v-docs { flex: 999 1 36rem; min-width: 0; display: grid; gap: 1rem; }
    .v-paper { box-shadow: 0 30px 60px -30px rgb(16 24 40 / 55%), 0 2px 6px rgb(16 24 40 / 10%); overflow-x: auto; border-radius: 0.3rem; max-width: 794px; }
    .i-paper { background: #fff; color: #111827; border-radius: 0.4rem; padding: 2rem; box-shadow: 0 30px 60px -30px rgb(16 24 40 / 55%), 0 2px 6px rgb(16 24 40 / 10%); overflow-x: auto; }
    .i-row { display: flex; justify-content: space-between; gap: 1rem; flex-wrap: wrap; }
    .i-title { font-size: 1.4rem; font-weight: 700; letter-spacing: 0.04em; }
    .i-label { font-size: 0.68rem; font-weight: 700; letter-spacing: 0.06em; color: #4b5563; text-transform: uppercase; }
    .i-muted { color: #4b5563; }
    .i-right { text-align: end; }
    .i-parties { display: grid; grid-template-columns: repeat(auto-fit, minmax(13rem, 1fr)); gap: 1rem; margin: 1.25rem 0; font-size: 0.85rem; }
    .i-paper table { width: 100%; border-collapse: collapse; font-size: 0.85rem; min-width: 30rem; }
    .i-paper th { text-align: start; font-size: 0.72rem; border-bottom: 2px solid #111827; padding: 0.4rem 0.3rem; color: #111827; }
    .i-paper td { padding: 0.45rem 0.3rem; border-bottom: 1px solid #e5e7eb; vertical-align: top; }
    .i-paper .num { text-align: end; font-variant-numeric: tabular-nums; }
    .i-totals { margin-inline-start: auto; width: min(18rem, 100%); margin-top: 0.75rem; font-size: 0.85rem; }
    .i-totals div { display: flex; justify-content: space-between; padding: 0.15rem 0; }
    .i-grand { border-top: 2px solid #111827; font-weight: 700; font-size: 1.05rem; padding-top: 0.4rem !important; }
    .i-foot { margin-top: 1.25rem; border-top: 1px solid #e5e7eb; padding-top: 0.6rem; font-size: 0.75rem; color: #4b5563; }
    .i-sub { display: block; font-size: 0.75rem; color: #4b5563; }
    .v-contact { display: flex; gap: 0.5rem; align-items: center; font-size: 0.85rem; }
  `,
  template: `
    <nav class="small"><a routerLink="/invoicing/queue">Billing queue</a> · <a routerLink="/invoicing">Invoice Inbox</a> · <a routerLink="/invoicing/invoices">Invoices</a></nav>

    @if (error(); as e) {
      <p class="s-note s-note--crit" role="alert">{{ e }}</p>
    }
    @if (done(); as text) {
      <p class="s-note s-note--ok" role="status">{{ text }}</p>
    }

    @if (doc(); as d) {
      <section class="s-sec v-top">
        <div class="stack-sm">
          <div class="s-pills">
            <span [class]="'b-st b-st--' + tone()">{{ statusText() }}</span>
            @if (d.sentTo) {
              <span class="small muted">Sent {{ day(d.sentOn) }} to {{ d.sentTo }}</span>
            }
          </div>
          <h1>Invoice {{ d.invoice.number }}</h1>
          <p class="muted small">{{ d.projectCode }} {{ d.projectName }} · {{ d.to.name }} · {{ d.title }}</p>
        </div>
        <div class="v-acts">
          @if (d.canManage && d.invoice.status === 'Draft' && !d.invoice.issuedOn && d.requestId) {
            <a class="btn" [routerLink]="['/invoicing/invoices', d.invoice.id, 'edit']"><i class="pi pi-pencil" aria-hidden="true"></i> Edit invoice</a>
          }
          <button type="button" class="btn" (click)="print()"><i class="pi pi-print" aria-hidden="true"></i> Print or save as PDF</button>
          @if (d.canManage && d.invoice.status === 'Draft' && d.requestId) {
            <button type="button" class="btn btn--primary" (click)="openSend()"><i class="pi pi-send" aria-hidden="true"></i> Send to customer</button>
          }
        </div>
      </section>

      <div class="v-layout">
        <aside class="s-sec v-side">
          <h2>Details</h2>
          <div class="stack-sm">
            <div class="s-kv"><span>Invoice date</span><b>{{ day(d.invoice.invoiceDate) }}</b></div>
            <div class="s-kv"><span>Due</span><b [class.b-late]="d.invoice.isOverdue">{{ day(d.invoice.dueDate) }}</b></div>
            @if (d.invoice.periodFrom) {
              <div class="s-kv"><span>Period</span><b>{{ period(d.invoice.periodFrom, d.invoice.periodTo) }}</b></div>
            }
            <div class="s-kv"><span>Before tax</span><b>{{ money(d.invoice.amount, d.currency, 2) }}</b></div>
            <div class="s-kv"><span>Tax</span><b>{{ money(d.invoice.taxAmount, d.currency, 2) }}</b></div>
            <div class="s-kv"><span>Total</span><b>{{ money(d.invoice.amount + d.invoice.taxAmount, d.currency, 2) }}</b></div>
            @if (d.invoice.paidOn) {
              <div class="s-kv"><span>Paid on</span><b>{{ day(d.invoice.paidOn) }}</b></div>
            }
          </div>

          @if (d.canManage && d.invoice.status === 'Draft') {
            <button type="button" class="btn s-danger btn--sm" [disabled]="busy()" (click)="cancel()">Cancel this draft</button>
            <p class="xs muted">Cancelling sends the approved billing back to the queue for a new invoice.</p>
          }
          @if (!d.requestId && d.invoice.status === 'Draft') {
            <p class="s-note">This invoice was made outside billing approval. Send it from the project's <a [routerLink]="['/projects', d.projectId]" [queryParams]="{ tab: 'financials' }">Financials tab</a>.</p>
          }
          <a class="small" [routerLink]="['/projects', d.projectId]" [queryParams]="{ tab: 'financials' }">Project financials</a>
        </aside>

        <div class="v-docs">
          @if (d.invoice.status === 'Sent' || d.invoice.status === 'Paid') {
            <gggs-invoice-collection [invoiceId]="d.invoice.id" (changed)="reload()" />
          }
          <div #documents style="display: grid; gap: 1rem">
          <div class="v-paper"><gggs-invoice-paper [paper]="paper()!" /></div>

          </div>
        </div>
      </div>

      <gggs-side-panel [(visible)]="sendOpen" title="Send invoice to customer" [subtitle]="d.invoice.number + ' · ' + money(d.invoice.amount + d.invoice.taxAmount, d.currency, 2)" saveLabel="Send invoice" [busy]="busy()" [error]="sendError()" (save)="send()">
        <div class="s-f">
          <span>To · customer contacts</span>
          @for (contact of d.contacts; track contact.email) {
            <label class="v-contact"><input type="checkbox" [checked]="chosen().has(contact.email)" (change)="choose(contact.email)" /> {{ contact.name }} &lt;{{ contact.email }}&gt;{{ contact.designation ? ' · ' + contact.designation : '' }}</label>
          } @empty {
            <span class="s-hint">The customer has no contacts with an email address. Type the address below.</span>
          }
        </div>
        <label class="s-f">
          <span>Other addresses</span>
          <input type="text" placeholder="accounts@customer.com, ap@customer.com" [value]="extra()" (input)="extra.set($any($event.target).value)" />
          <span class="s-hint">Separate several with commas.</span>
        </label>
        <label class="s-f"><span>Subject</span><input type="text" maxlength="200" [value]="subject()" (input)="subject.set($any($event.target).value)" /></label>
        <label class="s-f"><span>Message</span><textarea maxlength="2000" [value]="body()" (input)="body.set($any($event.target).value)"></textarea></label>
        <p class="s-note">The email carries the invoice number, date, lines, total and due date. To attach a PDF too, use <b>Print or save as PDF</b> first. The project manager and account manager are told it went.</p>
      </gggs-side-panel>
    } @else if (!error()) {
      <p class="muted">Loading…</p>
    }
  `,
})
export class InvoicePage {
  private readonly billing = inject(BillingApi);
  private readonly finance = inject(ProjectFinancialsApi);
  private readonly confirmation = inject(ConfirmationService);
  private readonly documents = viewChild<ElementRef<HTMLElement>>('documents');

  readonly invoiceId = input<string>();

  /** Set when the editor has just generated the invoice. */
  readonly generated = input<string | undefined>(undefined);

  protected readonly label = INVOICE_LABEL;
  protected readonly day = day;
  protected readonly period = period;
  protected readonly money = money;
  protected readonly hours = hours;

  protected readonly doc = signal<InvoiceDocument | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly done = signal<string | null>(null);
  protected readonly busy = signal(false);

  protected readonly sendOpen = signal(false);
  protected readonly sendError = signal<string | null>(null);
  protected readonly chosen = signal<ReadonlySet<string>>(new Set());
  protected readonly extra = signal('');
  protected readonly subject = signal('');
  protected readonly body = signal('');

  protected readonly tone = computed(() => {
    const invoice = this.doc()?.invoice;
    if (!invoice) {
      return 'idle';
    }
    if (invoice.status === 'Sent' && invoice.isDisputed) {
      return 'wait';
    }
    if (invoice.status === 'Sent' && !invoice.isOverdue && (invoice.receivedAmount ?? 0) > 0) {
      return 'ready';
    }
    return invoice.isOverdue ? 'crit' : { Draft: 'draft', PendingApproval: 'wait', Sent: 'info', Paid: 'paid', Cancelled: 'idle' }[invoice.status];
  });
  protected readonly timeBased = computed(() => isTimeBased(this.doc()?.billingType ?? ''));
  /** The stored status read with payments, write-offs and disputes. */
  protected readonly statusText = computed(() => {
    const invoice = this.doc()?.invoice;
    if (!invoice) {
      return '';
    }
    if (invoice.status === 'Draft') {
      return invoice.issuedOn ? 'Generated · not sent' : 'Draft';
    }
    if (invoice.status === 'Sent') {
      return invoice.isDisputed ? 'Disputed' : invoice.isOverdue ? 'Past due' : (invoice.receivedAmount ?? 0) > 0 ? 'Partial received' : 'Sent';
    }
    if (invoice.status === 'Paid') {
      return (invoice.writtenOffAmount ?? 0) > 0 ? ((invoice.receivedAmount ?? 0) > 0 ? 'Received with write-off' : 'Written off') : (invoice.outstanding ?? 0) < 0 ? 'Excess received' : 'Received';
    }
    return this.label[invoice.status];
  });
  protected readonly paper = computed(() => {
    const doc = this.doc();
    return doc ? paperFromDocument(doc) : null;
  });

  constructor() {
    effect(() => {
      const id = this.invoiceId();
      if (id) {
        untracked(() => {
          if (this.generated()) {
            this.done.set('Invoice generated. Its number and lines are final; send it to the customer.');
          }
          void this.load(id);
        });
      }
    });
  }

  protected openSend(): void {
    const doc = this.doc();
    if (!doc) {
      return;
    }
    const primary = doc.contacts.find((contact) => contact.isPrimary) ?? doc.contacts[0];
    this.chosen.set(new Set(primary ? [primary.email] : []));
    this.extra.set(primary ? '' : (doc.to.email ?? ''));
    this.subject.set(doc.defaultSubject);
    this.body.set(doc.defaultMessage);
    this.sendError.set(null);
    this.sendOpen.set(true);
  }

  protected choose(email: string): void {
    const next = new Set(this.chosen());
    if (next.has(email)) {
      next.delete(email);
    } else {
      next.add(email);
    }
    this.chosen.set(next);
  }

  protected async send(): Promise<void> {
    const doc = this.doc();
    if (!doc) {
      return;
    }
    const to = [...this.chosen(), ...this.extra().split(/[,;\s]+/).map((address) => address.trim()).filter(Boolean)];
    if (!to.length) {
      this.sendError.set('Choose a contact or type an address.');
      return;
    }
    this.busy.set(true);
    this.sendError.set(null);
    try {
      await this.billing.send(doc.invoice.id, { to, subject: this.subject().trim() || null, message: this.body().trim() || null });
      this.sendOpen.set(false);
      this.done.set(`Invoice ${doc.invoice.number} was sent to ${to.join(', ')}.`);
      await this.load(doc.invoice.id);
    } catch (error) {
      this.sendError.set(message(error, 'The invoice could not be sent.'));
    } finally {
      this.busy.set(false);
    }
  }

  protected async reload(): Promise<void> {
    const doc = this.doc();
    if (doc) {
      await this.load(doc.invoice.id);
    }
  }

  protected async cancel(): Promise<void> {
    const doc = this.doc();
    if (!doc || !(await this.confirmCancel(doc.invoice.number))) {
      return;
    }
    await this.act(() => this.finance.invoiceAction(doc.projectId, doc.invoice.id, 'cancel'), 'The draft was cancelled. The approved billing is back in the billing queue.');
  }

  private confirmCancel(number: string): Promise<boolean> {
    return new Promise((resolve) => {
      this.confirmation.confirm({
        header: 'Cancel this draft?',
        message: `Draft invoice ${number} will be cancelled. The approved billing goes back to the billing queue for a new invoice.`,
        icon: 'pi pi-exclamation-triangle',
        acceptLabel: 'Cancel draft',
        rejectLabel: 'Keep it',
        acceptButtonProps: { severity: 'danger' },
        rejectButtonProps: { severity: 'secondary', outlined: true },
        defaultFocus: 'reject',
        closeOnEscape: true,
        accept: () => resolve(true),
        reject: () => resolve(false),
      });
    });
  }

  /** Prints the invoice on its own, so the browser can save it as a PDF. */
  protected print(): void {
    const host = this.documents()?.nativeElement;
    const doc = this.doc();
    if (!host || !doc) {
      return;
    }
    const frame = document.createElement('iframe');
    frame.setAttribute('aria-hidden', 'true');
    frame.style.position = 'fixed';
    frame.style.width = '0';
    frame.style.height = '0';
    frame.style.border = '0';
    document.body.appendChild(frame);
    const target = frame.contentDocument;
    if (!target || !frame.contentWindow) {
      frame.remove();
      return;
    }
    target.open();
    target.write(`<!doctype html><html><head><meta charset="utf-8"><title>${doc.invoice.number}</title><style>${PRINT_CSS}</style></head><body>${host.innerHTML}</body></html>`);
    target.close();
    frame.contentWindow.focus();
    frame.contentWindow.print();
    setTimeout(() => frame.remove(), 1000);
  }

  private async act(action: () => Promise<unknown>, success: string): Promise<void> {
    const doc = this.doc();
    if (!doc) {
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    try {
      await action();
      this.done.set(success);
      await this.load(doc.invoice.id);
    } catch (error) {
      this.error.set(message(error, 'That could not be done.'));
    } finally {
      this.busy.set(false);
    }
  }

  private async load(id: string): Promise<void> {
    this.error.set(null);
    try {
      this.doc.set(await this.billing.invoice(id));
    } catch (error) {
      this.error.set(message(error, 'This invoice could not be loaded.'));
    }
  }
}
