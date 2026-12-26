import { ChangeDetectionStrategy, Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import type { InvoiceDocument, InvoiceTaxMode } from '@gggs/shared/models';
import { BillingApi } from '@gggs/shared/money';
import { InvoicePaper } from './invoice-paper';
import { type InvoicePaperData, addDays, daysBetween, lineAmount, paperFromDocument, plainAmount, totalsOf } from './invoice-paper-data';
import { message, money } from './billing-shared';

interface EditLine {
  readonly key: number;
  readonly id?: string;
  readonly description: string;
  readonly quantity: number;
  readonly unit: string;
  readonly rate: number;
}

const UNITS = ['Man Hours', 'Man Days', 'Man Months', 'Fixed', 'Units', 'Licences'];
const TERMS = [0, 7, 15, 30, 45, 60, 90];

/**
 * The invoice editor (accounts): a draft made from approved billing, before it is generated. Bill-to comes from the
 * customer; here go the invoice number and dates, PO, tax, payment details and the lines, with a live preview.
 */
@Component({
  selector: 'gggs-invoice-editor-page',
  imports: [RouterLink, InvoicePaper],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./billing-3d.css', './billing-list.css', './billing-form.css'],
  styles: `
    .e-top { display: flex; flex-wrap: wrap; gap: 0.6rem; align-items: center; }
    .e-top .e-title { flex: 1 1 18rem; min-width: 0; }
    .e-title b { font-size: 1.05rem; }
    .e-layout { display: flex; flex-wrap: wrap; gap: 0.9rem; align-items: flex-start; margin-top: 0.75rem; }
    .e-form { flex: 999 1 34rem; min-width: 0; display: grid; gap: 0.75rem; }
    .e-preview { flex: 1 1 30rem; min-width: 0; position: sticky; top: 0.5rem; }
    .e-frame { width: 100%; max-width: 500px; aspect-ratio: 794 / 1123; overflow: hidden; border: 1px solid var(--gggs-color-border); border-radius: 0.6rem; background: #e5e7eb; }
    .e-scale { width: 794px; transform-origin: top left; }
    .e-lines input, .e-lines select { height: 2rem; width: 100%; box-sizing: border-box; font-size: 0.8125rem; }
    .e-lines .r input { text-align: end; }
    .e-row-acts { display: flex; gap: 0.5rem; flex-wrap: wrap; align-items: center; }
    .e-row-acts .e-gap { flex: 1; }
    .e-x { border: 0; background: none; cursor: pointer; color: var(--gggs-color-text-muted); width: 2rem; height: 2rem; border-radius: 0.4rem; }
    .e-x:hover { background: var(--gggs-color-danger-subtle); color: var(--gggs-color-danger); }
  `,
  template: `
    <nav class="small"><a routerLink="/invoicing/queue">Billing queue</a> · <a routerLink="/invoicing">Invoice Inbox</a></nav>
    @if (error(); as e) {
      <p class="s-note s-note--crit" role="alert">{{ e }}</p>
    }
    @if (done(); as text) {
      <p class="s-note s-note--ok" role="status">{{ text }}</p>
    }

    @if (doc(); as d) {
      <div class="e-top">
        <div class="e-title">
          <b>Invoice {{ number() }}</b> <span class="b-st b-st--draft">Draft</span>
          <span class="s-two small muted">{{ d.to.name }} · {{ d.projectCode }} {{ d.projectName }}{{ d.approvedAmount !== undefined && d.approvedAmount !== null ? ' · approved ' + money(d.approvedAmount, d.currency, 2) : '' }}</span>
        </div>
        <a class="btn" [routerLink]="['/invoicing/invoices', d.invoice.id]">Open invoice</a>
        <button type="button" class="btn" [disabled]="busy()" (click)="save(false)">Save draft</button>
        <button type="button" class="btn btn--primary" [disabled]="busy() || problems().length > 0" (click)="save(true)">Generate invoice</button>
      </div>

      <div class="e-layout">
        <div class="e-form">
          <section class="s-sec">
            <div class="s-sec__h"><h2>Invoice</h2></div>
            <div class="s-grid">
              <label class="s-f"><span>Invoice no.</span><input type="text" maxlength="40" [value]="number()" (input)="number.set($any($event.target).value)" /></label>
              <label class="s-f"><span>Invoice date</span><input type="date" [value]="invoiceDate()" (change)="invoiceDate.set($any($event.target).value)" /></label>
              <label class="s-f">
                <span>Pay term (days)</span>
                <select [value]="payTerm()" (change)="payTerm.set(+$any($event.target).value)">
                  @for (term of terms(); track term) {
                    <option [value]="term" [selected]="term === payTerm()">{{ term }}</option>
                  }
                </select>
              </label>
              <label class="s-f"><span>Pay by</span><input type="text" readonly [value]="dueText()" /></label>
              <label class="s-f"><span>PO / reference no.</span><input type="text" maxlength="100" [value]="poNumber()" (input)="poNumber.set($any($event.target).value)" /></label>
              <label class="s-f"><span>PO date</span><input type="date" [value]="poDate()" (change)="poDate.set($any($event.target).value)" /></label>
            </div>
            <p class="small muted">Bill-to and the company's address and GSTIN come from the customer and Organization › Companies. Change them there.</p>
          </section>

          <section class="s-sec">
            <div class="s-sec__h e-row-acts"><h2>Line items</h2><span class="e-gap"></span><button type="button" class="btn btn--ghost btn--sm" (click)="reset()">Undo unsaved line changes</button></div>
            <label class="s-f"><span>Service title (first line on the invoice)</span><input type="text" maxlength="300" [value]="title()" (input)="title.set($any($event.target).value)" /></label>
            <div class="s-gt">
              <table class="s-table e-lines">
                <thead>
                  <tr>
                    <th scope="col">Description</th>
                    <th scope="col" class="r" style="width: 6.5rem">Qty</th>
                    <th scope="col" style="width: 8.5rem">Unit</th>
                    <th scope="col" class="r" style="width: 8rem">Unit price</th>
                    <th scope="col" class="r" style="width: 8rem">Amount</th>
                    <th scope="col" style="width: 2.5rem"><span class="sr-only">Remove</span></th>
                  </tr>
                </thead>
                <tbody>
                  @for (line of lines(); track line.key; let index = $index) {
                    <tr>
                      <td>
                        <input type="text" maxlength="300" [value]="line.description" (input)="change(index, 'description', $any($event.target).value)" [attr.aria-label]="'Description, line ' + (index + 1)" />
                      </td>
                      <td class="r"><input type="number" min="0" step="0.5" [value]="line.quantity" (input)="change(index, 'quantity', +$any($event.target).value)" [attr.aria-label]="'Quantity, line ' + (index + 1)" /></td>
                      <td>
                        <select [value]="line.unit" (change)="change(index, 'unit', $any($event.target).value)" [attr.aria-label]="'Unit, line ' + (index + 1)">
                          <option value="">—</option>
                          @for (unit of units; track unit) {
                            <option [value]="unit" [selected]="unit === line.unit">{{ unit }}</option>
                          }
                        </select>
                      </td>
                      <td class="r"><input type="number" step="0.01" [value]="line.rate" (input)="change(index, 'rate', +$any($event.target).value)" [attr.aria-label]="'Unit price, line ' + (index + 1)" /></td>
                      <td class="r num"><b>{{ plain(amount(line)) }}</b></td>
                      <td><button type="button" class="e-x" [attr.aria-label]="'Remove line ' + (index + 1)" [disabled]="lines().length === 1" (click)="remove(index)"><i class="pi pi-trash" aria-hidden="true"></i></button></td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
            <div class="e-row-acts">
              <button type="button" class="btn btn--sm" (click)="add('', 1, 'Man Hours')"><i class="pi pi-plus" aria-hidden="true"></i> Add line</button>
              <button type="button" class="btn btn--sm" (click)="add('Travel and stay (actuals)', 1, 'Fixed')">Add expense</button>
              <button type="button" class="btn btn--sm" (click)="add('Discount', 1, 'Fixed', -1)">Add discount</button>
              <span class="e-gap"></span>
              <span class="small">Subtotal <b class="num">{{ money(totals().subtotal, d.currency, 2) }}</b> · Total <b class="num">{{ money(totals().total, d.currency, 2) }}</b></span>
            </div>
            @if (difference() !== 0) {
              <p class="s-note s-note--warn">Lines are {{ money(abs(difference()), d.currency, 2) }} {{ difference() > 0 ? 'more' : 'less' }} than the approved billing of {{ money(d.approvedAmount ?? 0, d.currency, 2) }}. Check this is agreed before you generate.</p>
            } @else if (d.approvedAmount !== undefined && d.approvedAmount !== null) {
              <p class="s-note s-note--ok">Lines match the approved billing of {{ money(d.approvedAmount, d.currency, 2) }}.</p>
            }
            @for (problem of problems(); track problem) {
              <p class="s-note s-note--crit">{{ problem }}</p>
            }
          </section>

          <section class="s-sec">
            <div class="s-sec__h"><h2>Tax and payment</h2></div>
            <div class="s-grid">
              <label class="s-f">
                <span>Tax</span>
                <select [value]="taxMode()" (change)="taxMode.set($any($event.target).value)">
                  <option value="None">No tax (export of services under LUT)</option>
                  <option value="Igst">IGST 18% (customer in another state)</option>
                  <option value="CgstSgst">CGST 9% + SGST 9% (same state)</option>
                </select>
              </label>
            </div>
            @if (taxNote(); as note) {
              <p class="s-note" [class.s-note--warn]="note.warn" [class.s-note--ok]="!note.warn" [attr.role]="note.warn ? 'alert' : null">{{ note.text }}</p>
            }
            <label class="s-f"><span>Payment instructions</span><textarea rows="3" maxlength="1000" [value]="payment()" (input)="payment.set($any($event.target).value)" placeholder="Bank, account, IFSC / SWIFT"></textarea><span class="s-hint">The last invoice's instructions are filled in for you.</span></label>
            <label class="s-f"><span>Note on the invoice (optional)</span><textarea rows="2" maxlength="1000" [value]="notes()" (input)="notes.set($any($event.target).value)"></textarea></label>
          </section>
        </div>

        <aside class="e-preview" aria-label="Preview">
          <p class="small"><b>Live preview</b> <span class="muted">· as the PDF will look</span></p>
          <div class="e-frame">
            <div class="e-scale" [style.transform]="'scale(' + scale + ')'">
              <gggs-invoice-paper [paper]="preview()" />
            </div>
          </div>
        </aside>
      </div>
    } @else if (!error()) {
      <p class="muted">Loading…</p>
    }
  `,
})
export class InvoiceEditorPage {
  private readonly api = inject(BillingApi);
  private readonly router = inject(Router);

  readonly invoiceId = input<string>();

  protected readonly money = money;
  protected readonly units = UNITS;
  protected readonly scale = 500 / 794;

  protected readonly doc = signal<InvoiceDocument | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly done = signal<string | null>(null);
  protected readonly busy = signal(false);

  protected readonly number = signal('');
  protected readonly invoiceDate = signal('');
  protected readonly payTerm = signal(30);
  protected readonly poNumber = signal('');
  protected readonly poDate = signal('');
  protected readonly title = signal('');
  protected readonly taxMode = signal<InvoiceTaxMode>('None');
  protected readonly payment = signal('');
  protected readonly notes = signal('');
  protected readonly lines = signal<readonly EditLine[]>([]);
  private nextKey = 1;
  private original: readonly EditLine[] = [];

  protected readonly terms = computed(() => (TERMS.includes(this.payTerm()) ? TERMS : [...TERMS, this.payTerm()].sort((a, b) => a - b)));
  protected readonly dueDate = computed(() => (this.invoiceDate() ? addDays(this.invoiceDate(), this.payTerm()) : ''));
  protected readonly dueText = computed(() => {
    const due = this.dueDate();
    return due ? new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', year: 'numeric' }).format(new Date(`${due}T00:00:00`)) : '';
  });
  protected readonly preview = computed<InvoicePaperData>(() => {
    const doc = this.doc();
    const base = doc ? paperFromDocument(doc) : null;
    return {
      ...(base ?? { heading: 'INVOICE', currency: 'USD', to: { name: '', lines: [] }, lines: [], taxMode: 'None' as InvoiceTaxMode, number: '', invoiceDate: '' }),
      number: this.number(),
      invoiceDate: this.invoiceDate() || (base?.invoiceDate ?? ''),
      dueDate: this.dueDate() || undefined,
      poNumber: this.poNumber() || undefined,
      poDate: this.poDate() || undefined,
      title: this.title() || undefined,
      lines: this.lines(),
      taxMode: this.taxMode(),
      taxAmount: undefined,
      paymentInstructions: this.payment() || undefined,
      notes: this.notes() || undefined,
    };
  });
  protected readonly totals = computed(() => totalsOf(this.preview()));
  protected readonly difference = computed(() => {
    const approved = this.doc()?.approvedAmount;
    return approved === undefined || approved === null ? 0 : Math.round((this.totals().subtotal - approved) * 100) / 100;
  });
  /** Why this tax, or a warning when it is not the one that fits the customer. */
  protected readonly taxNote = computed(() => {
    const advice = this.doc()?.taxAdvice;
    if (!advice) {
      return null;
    }
    return this.taxMode() === advice.mode
      ? { warn: advice.needsCheck, text: advice.reason }
      : { warn: true, text: `Check the tax. ${advice.reason}` };
  });
  protected readonly problems = computed(() => {
    const list: string[] = [];
    if (!this.number().trim()) {
      list.push('Give the invoice a number.');
    }
    if (this.lines().some((line) => !line.description.trim())) {
      list.push('Every line needs a description.');
    }
    if (this.totals().subtotal <= 0) {
      list.push('The invoice must be for more than zero.');
    }
    return list;
  });

  constructor() {
    effect(() => {
      const id = this.invoiceId();
      if (id) {
        untracked(() => void this.load(id));
      }
    });
  }

  protected plain(amount: number): string {
    return plainAmount(amount, this.doc()?.currency ?? 'USD');
  }

  protected amount(line: EditLine): number {
    return lineAmount(line);
  }

  protected abs(value: number): number {
    return Math.abs(value);
  }

  protected change(index: number, field: 'description' | 'quantity' | 'unit' | 'rate', value: string | number): void {
    this.lines.update((lines) => lines.map((line, at) => (at === index ? { ...line, [field]: value } : line)));
  }

  protected add(description: string, quantity: number, unit: string, rate = 0): void {
    this.lines.update((lines) => [...lines, { key: this.nextKey++, description, quantity, unit, rate }]);
  }

  protected remove(index: number): void {
    this.lines.update((lines) => lines.filter((_, at) => at !== index));
  }

  protected reset(): void {
    this.lines.set(this.original.map((line) => ({ ...line, key: this.nextKey++ })));
  }

  protected async save(generate: boolean): Promise<void> {
    const doc = this.doc();
    if (!doc) {
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    this.done.set(null);
    try {
      const saved = await this.api.saveDraft(doc.invoice.id, {
        number: this.number().trim(),
        invoiceDate: this.invoiceDate(),
        payTermDays: this.payTerm(),
        dueDate: this.dueDate() || null,
        title: this.title().trim() || null,
        poNumber: this.poNumber().trim() || null,
        poDate: this.poDate() || null,
        taxMode: this.taxMode(),
        paymentInstructions: this.payment().trim() || null,
        notes: this.notes().trim() || null,
        lines: this.lines().map((line) => ({ id: line.id ?? null, description: line.description.trim(), quantity: Number(line.quantity) || 0, unit: line.unit || null, rate: Number(line.rate) || 0 })),
      });
      if (generate) {
        await this.api.issue(doc.invoice.id);
        await this.router.navigate(['/invoicing/invoices', doc.invoice.id], { queryParams: { generated: 1 } });
        return;
      }
      this.fill(saved);
      this.done.set(`Draft ${saved.invoice.number} saved.`);
    } catch (error) {
      this.error.set(message(error, generate ? 'The invoice could not be generated.' : 'The draft could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }

  private fill(doc: InvoiceDocument): void {
    this.doc.set(doc);
    this.number.set(doc.invoice.number);
    this.invoiceDate.set(doc.invoice.invoiceDate);
    this.payTerm.set(doc.invoice.dueDate ? Math.max(0, daysBetween(doc.invoice.invoiceDate, doc.invoice.dueDate)) : 30);
    this.poNumber.set(doc.poNumber ?? '');
    this.poDate.set(doc.poDate ?? '');
    this.title.set(doc.title ?? '');
    this.taxMode.set(doc.taxMode ?? 'None');
    this.payment.set(doc.paymentInstructions ?? '');
    this.notes.set(doc.invoice.notes ?? '');
    const lines = (doc.invoice.lines ?? []).map((line) => ({
      key: this.nextKey++,
      id: line.id,
      description: line.description,
      quantity: line.quantity,
      unit: line.unit ?? '',
      rate: line.rate,
    }));
    this.lines.set(lines);
    this.original = lines;
  }

  private async load(id: string): Promise<void> {
    this.error.set(null);
    try {
      const doc = await this.api.invoice(id);
      if (doc.invoice.status !== 'Draft' || doc.invoice.issuedOn || !doc.canManage) {
        await this.router.navigate(['/invoicing/invoices', id], { replaceUrl: true });
        return;
      }
      this.fill(doc);
    } catch (error) {
      this.error.set(message(error, 'This invoice could not be loaded.'));
    }
  }
}
