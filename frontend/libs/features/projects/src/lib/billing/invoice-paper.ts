import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { type InvoicePaperData, amountInWords, daysBetween, lineAmount, longDate, paperDate, plainAmount, totalsOf } from './invoice-paper-data';

/**
 * The printed invoice in the company's format: logo and address, the invoice box, bill-to and PO, the lines, the amount
 * in words, payment instructions and the footer band. Styles are inline so the copy sent to the printer looks the same.
 */
@Component({
  selector: 'gggs-invoice-paper',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let p = paper();
    @let t = totals();
    <div class="gp" style="width: 100%; max-width: 794px; min-height: 1123px; box-sizing: border-box; padding: 34px 40px 30px; background: #ffffff; color: #111111; font-family: 'Times New Roman', Tinos, Georgia, serif; font-size: 12.5px; line-height: 1.35; display: flex; flex-direction: column">
      <div style="display: flex; justify-content: space-between; align-items: flex-start; gap: 20px">
        <img [src]="logo" alt="GGGS Technologies" style="width: 230px; height: auto; margin-top: 8px" />
        <div style="text-align: right; line-height: 1.55; font-size: 11.5px">
          <div style="font-size: 15px; font-weight: 700">{{ p.from?.name ?? 'Set up the billing company under Organization › Companies' }}</div>
          @for (line of p.from?.lines ?? []; track $index) {
            <div>{{ line }}</div>
          }
          @if (p.from?.gstin || p.from?.pan) {
            <div>{{ p.from?.gstin ? 'GSTIN: ' + p.from?.gstin : '' }}{{ p.from?.gstin && p.from?.pan ? ' · ' : '' }}{{ p.from?.pan ? 'PAN: ' + p.from?.pan : '' }}</div>
          }
        </div>
      </div>

      <div style="margin-top: 18px; border-top: 2px solid #d71920"></div>
      <div style="display: flex; justify-content: space-between; align-items: center; gap: 16px; padding: 6px 0">
        <div>
          <div style="font-size: 26px; font-weight: 700; letter-spacing: 0.5px">{{ p.heading }}</div>
          <div style="font-size: 13px; font-weight: 700; margin-top: 6px">CUSTOMER COPY</div>
        </div>
        <table style="border-collapse: separate; border-spacing: 0 2px; font-size: 13px; min-width: 60%">
          <tr><td style="background: #d6d6d6; padding: 3px 8px; width: 36%">Invoice No</td><td style="background: #f1f1f1; padding: 3px 10px; font-weight: 700">{{ p.number }}</td></tr>
          <tr><td style="background: #d6d6d6; padding: 3px 8px">Invoice Date</td><td style="background: #f1f1f1; padding: 3px 10px; font-weight: 700">{{ date(p.invoiceDate) }}</td></tr>
          <tr><td style="background: #d6d6d6; padding: 3px 8px">Amount Payable</td><td style="background: #f1f1f1; padding: 3px 10px; font-weight: 700">{{ p.currency }}&nbsp; {{ plain(t.total) }}</td></tr>
          <tr><td style="background: #d6d6d6; padding: 3px 8px">Pay By</td><td style="background: #f1f1f1; padding: 3px 10px; font-weight: 700">{{ long(p.dueDate) }}</td></tr>
        </table>
      </div>
      <div style="border-top: 2px solid #d71920"></div>

      <div style="display: flex; gap: 20px; margin-top: 8px; align-items: stretch">
        <div style="flex: 1; border: 1px solid #9a9a9a">
          <div style="background: #8f8f8f; font-weight: 700; font-size: 15px; padding: 6px 9px">Bill To</div>
          <div style="padding: 5px 9px; line-height: 1.85">
            <div style="font-weight: 700">{{ p.to.name }}</div>
            @if (p.to.forCustomer) {
              <div>For {{ p.to.forCustomer }}</div>
            }
            @for (line of p.to.lines; track $index) {
              <div>{{ line }}</div>
            }
            @if (p.to.attention) {
              <div>Attn: {{ p.to.attention }}</div>
            }
            @if (p.to.taxId) {
              <div>GSTIN / Tax ID: {{ p.to.taxId }}</div>
            }
          </div>
        </div>
        <div style="flex: 1; border: 1px solid #9a9a9a; display: flex; flex-direction: column">
          <div style="background: #8f8f8f; font-weight: 700; font-size: 15px; padding: 6px 9px">Purchase Order / Reference Details</div>
          <div style="display: flex; text-align: center; font-size: 13px; border-bottom: 1px solid #9a9a9a">
            <div style="flex: 1; padding: 5px; border-right: 1px solid #9a9a9a">Number</div>
            <div style="flex: 1; padding: 5px">Date</div>
          </div>
          <div style="display: flex; flex: 1; text-align: center; font-weight: 700; min-height: 48px">
            <div style="flex: 1; display: flex; align-items: center; justify-content: center; border-right: 1px solid #9a9a9a">{{ p.poNumber || '-' }}</div>
            <div style="flex: 1; display: flex; align-items: center; justify-content: center">{{ p.poDate ? date(p.poDate) : '-' }}</div>
          </div>
        </div>
      </div>

      <table style="width: 100%; margin-top: 14px; border-collapse: collapse; border: 1px solid #9a9a9a; font-size: 12.5px; table-layout: fixed">
        <thead>
          <tr style="background: #8f8f8f; font-weight: 700; font-size: 13px">
            <th style="padding: 7px; text-align: center">Description</th>
            <th style="padding: 7px; width: 84px; text-align: center">Quantity</th>
            <th style="padding: 7px; width: 104px; text-align: center">Unit</th>
            <th style="padding: 7px; width: 104px; text-align: center">Unit Price</th>
            <th style="padding: 7px; width: 124px; text-align: center">Amount</th>
          </tr>
        </thead>
        <tbody>
          @if (p.title) {
            <tr><td style="padding: 5px 9px 2px">{{ p.title }}</td><td style="border-left: 1px solid #9a9a9a"></td><td style="border-left: 1px solid #9a9a9a"></td><td style="border-left: 1px solid #9a9a9a"></td><td style="border-left: 1px solid #9a9a9a"></td></tr>
          }
          @if (p.period) {
            <tr><td style="padding: 4px 9px">{{ p.period }}</td><td style="border-left: 1px solid #9a9a9a"></td><td style="border-left: 1px solid #9a9a9a"></td><td style="border-left: 1px solid #9a9a9a"></td><td style="border-left: 1px solid #9a9a9a"></td></tr>
          }
          @for (line of p.lines; track $index) {
            <tr>
              <td style="padding: 4px 9px; overflow-wrap: anywhere">{{ line.description }}</td>
              <td style="padding: 4px 8px; text-align: center; border-left: 1px solid #9a9a9a">{{ fixed(line.unit) ? '' : number(line.quantity, 2) }}</td>
              <td style="padding: 4px 8px; text-align: center; border-left: 1px solid #9a9a9a">{{ fixed(line.unit) ? '' : (line.unit ?? '') }}</td>
              <td style="padding: 4px 8px; text-align: center; border-left: 1px solid #9a9a9a">{{ fixed(line.unit) ? '' : number(line.rate, 3) }}</td>
              <td style="padding: 4px 9px; text-align: right; border-left: 1px solid #9a9a9a">{{ number(amount(line), 2) }}</td>
            </tr>
          }
          <tr [style.height.px]="filler()"><td></td><td style="border-left: 1px solid #9a9a9a"></td><td style="border-left: 1px solid #9a9a9a"></td><td style="border-left: 1px solid #9a9a9a"></td><td style="border-left: 1px solid #9a9a9a"></td></tr>
          @if (t.taxes.length) {
            <tr style="border-top: 1px solid #9a9a9a"><td colspan="4" style="padding: 4px 9px; text-align: right">Subtotal</td><td style="padding: 4px 9px; text-align: right; border-left: 1px solid #9a9a9a">{{ plain(t.subtotal) }}</td></tr>
            @for (tax of t.taxes; track tax.label) {
              <tr><td colspan="4" style="padding: 4px 9px; text-align: right">{{ tax.label }}</td><td style="padding: 4px 9px; text-align: right; border-left: 1px solid #9a9a9a">{{ plain(tax.amount) }}</td></tr>
            }
          }
          <tr style="background: #8f8f8f; border-top: 1px solid #9a9a9a; font-size: 13px">
            <td colspan="4" style="padding: 7px 12px">Amount Payable (In {{ p.currency }}):</td>
            <td style="padding: 7px 9px; text-align: right; font-weight: 700; background: #ffffff; border-left: 1px solid #9a9a9a">{{ plain(t.total) }}</td>
          </tr>
          <tr style="border-top: 1px solid #9a9a9a"><td colspan="5" style="padding: 7px 12px; font-size: 13px">Amount in Words: <b>{{ words() }}</b></td></tr>
          <tr style="border-top: 1px solid #9a9a9a"><td colspan="5" style="padding: 7px 12px; font-size: 13px">Pay Term Days: <b>{{ payTerm() }}</b></td></tr>
        </tbody>
      </table>

      @if (p.notes) {
        <div style="margin-top: 10px; font-size: 12px">{{ p.notes }}</div>
      }
      @if (p.paymentInstructions) {
        <div style="margin-top: 14px; border: 1px solid #9a9a9a">
          <div style="background: #8f8f8f; font-weight: 700; font-size: 12.5px; padding: 7px 9px">PAYMENT INSTRUCTIONS</div>
          <div style="padding: 9px; font-size: 12.5px; line-height: 1.4; white-space: pre-line">{{ p.paymentInstructions }}</div>
        </div>
      }

      <div style="flex: 1; min-height: 24px"></div>
      <div style="text-align: center; font-style: italic; font-size: 11px; margin-bottom: 12px">This is a computer generated invoice and does not require a signature</div>
      <div style="display: flex; justify-content: space-between; align-items: center; gap: 12px; background: #d71920; color: #ffffff; font-weight: 700; font-size: 14px; padding: 11px 9px">
        <span>{{ p.from?.name ?? '' }}</span>
        <span>Please quote {{ p.number }} with your payment</span>
      </div>
    </div>
  `,
})
export class InvoicePaper {
  readonly paper = input.required<InvoicePaperData>();

  /** An absolute address, so the printing frame loads it too. */
  protected readonly logo = new URL('/gggs-technologies.png', document.baseURI).href;
  protected readonly totals = computed(() => totalsOf(this.paper()));
  protected readonly words = computed(() => amountInWords(this.totals().total, this.paper().currency));
  protected readonly payTerm = computed(() => {
    const paper = this.paper();
    return paper.dueDate ? Math.max(0, daysBetween(paper.invoiceDate, paper.dueDate)) : 0;
  });
  /** Keeps the lines box a steady height, as on a printed form. */
  protected readonly filler = computed(() => {
    const rows = this.paper().lines.length + (this.paper().title ? 1 : 0) + (this.paper().period ? 1 : 0);
    return Math.max(12, 200 - rows * 26);
  });

  protected date(iso: string | null | undefined): string {
    return paperDate(iso);
  }

  protected long(iso: string | null | undefined): string {
    return longDate(iso);
  }

  protected plain(amount: number): string {
    return plainAmount(amount, this.paper().currency);
  }

  protected number(value: number, places: number): string {
    return (Number(value) || 0).toFixed(places);
  }

  protected amount(line: { quantity: number; rate: number }): number {
    return lineAmount(line);
  }

  protected fixed(unit: string | null | undefined): boolean {
    return unit === 'Fixed';
  }
}
