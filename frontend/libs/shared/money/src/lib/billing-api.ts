import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import type { BillingDraft, BillingFile, BillingRequest, BillingTriggerList, DeliveryDashboard, FinanceInvoice, InvoiceCollectionView, InvoiceDocument, InvoiceDraftBody, InvoiceListItem, PersonAdjustment, DisputeOutcome } from '@gggs/shared/models';
import { firstValueFrom } from 'rxjs';

/** Billing from the plan (`/api/v1/billing`): raise, approve, invoice and send. */
@Injectable({ providedIn: 'root' })
export class BillingApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/v1/billing';

  /** Billing milestones and periods on the caller's projects, or on one project. */
  triggers(projectId?: string): Promise<BillingTriggerList> {
    return firstValueFrom(this.http.get<BillingTriggerList>(`${this.base}/triggers`, { params: projectId ? { projectId } : {} }));
  }

  draft(projectId: string, milestoneId: string): Promise<BillingDraft> {
    return firstValueFrom(this.http.get<BillingDraft>(`${this.base}/draft`, { params: { projectId, milestoneId } }));
  }

  raise(body: { projectId: string; milestoneId: string; leftOut?: readonly string[]; note?: string | null; people?: readonly PersonAdjustment[]; noDocumentReason?: string | null }): Promise<BillingRequest> {
    return firstValueFrom(this.http.post<BillingRequest>(`${this.base}/requests`, body));
  }

  requests(view: 'pending' | 'decided' | 'queue'): Promise<readonly BillingRequest[]> {
    return firstValueFrom(this.http.get<readonly BillingRequest[]>(`${this.base}/requests`, { params: { view } }));
  }

  request(id: string): Promise<BillingRequest> {
    return firstValueFrom(this.http.get<BillingRequest>(`${this.base}/requests/${id}`));
  }

  decide(id: string, decision: 'approve' | 'return' | 'reject', comment?: string | null): Promise<BillingRequest> {
    return firstValueFrom(this.http.post<BillingRequest>(`${this.base}/requests/${id}/${decision}`, { comment: comment || null }));
  }

  createInvoice(id: string, body: { invoiceDate?: string | null; dueDate?: string | null; taxPercent?: number | null; notes?: string | null }): Promise<FinanceInvoice> {
    return firstValueFrom(this.http.post<FinanceInvoice>(`${this.base}/requests/${id}/invoice`, body));
  }

  invoices(): Promise<readonly InvoiceListItem[]> {
    return firstValueFrom(this.http.get<readonly InvoiceListItem[]>(`${this.base}/invoices`));
  }

  invoice(invoiceId: string): Promise<InvoiceDocument> {
    return firstValueFrom(this.http.get<InvoiceDocument>(`${this.base}/invoices/${invoiceId}`));
  }

  /** Support documents for a billing milestone. */
  files(projectId: string, milestoneId: string): Promise<readonly BillingFile[]> {
    return firstValueFrom(this.http.get<readonly BillingFile[]>(`${this.base}/projects/${projectId}/milestones/${milestoneId}/files`));
  }

  attach(projectId: string, milestoneId: string, file: File): Promise<BillingFile> {
    const form = new FormData();
    form.append('file', file, file.name);
    return firstValueFrom(this.http.post<BillingFile>(`${this.base}/projects/${projectId}/milestones/${milestoneId}/files`, form));
  }

  async removeFile(projectId: string, milestoneId: string, fileId: string): Promise<void> {
    await firstValueFrom(this.http.delete(`${this.base}/projects/${projectId}/milestones/${milestoneId}/files/${fileId}`));
  }

  fileUrl(projectId: string, milestoneId: string, fileId: string): string {
    return `${this.base}/projects/${projectId}/milestones/${milestoneId}/files/${fileId}/content`;
  }

  deliveryDashboard(): Promise<DeliveryDashboard> {
    return firstValueFrom(this.http.get<DeliveryDashboard>(`${this.base}/delivery-dashboard`));
  }

  /** Saves a draft invoice: details and every line (an id keeps a line, none adds one, one left out comes off). */
  saveDraft(invoiceId: string, body: InvoiceDraftBody): Promise<InvoiceDocument> {
    return firstValueFrom(this.http.put<InvoiceDocument>(`${this.base}/invoices/${invoiceId}/draft`, body));
  }

  /** Generates the invoice: its number and lines become final. */
  issue(invoiceId: string): Promise<InvoiceDocument> {
    return firstValueFrom(this.http.post<InvoiceDocument>(`${this.base}/invoices/${invoiceId}/issue`, {}));
  }

  collection(invoiceId: string): Promise<InvoiceCollectionView> {
    return firstValueFrom(this.http.get<InvoiceCollectionView>(this.base + '/invoices/' + invoiceId + '/collection'));
  }

  recordPayment(invoiceId: string, body: { receivedOn: string; mode?: string | null; amount: number; tds: number; bankCharges: number; inrCredited?: number | null; reference?: string | null; note?: string | null }): Promise<InvoiceCollectionView> {
    return firstValueFrom(this.http.post<InvoiceCollectionView>(this.base + '/invoices/' + invoiceId + '/payments', body));
  }

  /** Written off at once; the project manager and account manager are told. */
  writeOff(invoiceId: string, body: { amount: number; reason: string; note?: string | null }): Promise<InvoiceCollectionView> {
    return firstValueFrom(this.http.post<InvoiceCollectionView>(this.base + '/invoices/' + invoiceId + '/write-off', body));
  }

  raiseDispute(invoiceId: string, body: { reason: string; amount: number; ownerEmployeeId?: string | null; note?: string | null }): Promise<InvoiceCollectionView> {
    return firstValueFrom(this.http.post<InvoiceCollectionView>(this.base + '/invoices/' + invoiceId + '/dispute', body));
  }

  resolveDispute(invoiceId: string, body: { outcome: DisputeOutcome; amount?: number | null; note: string }): Promise<InvoiceCollectionView> {
    return firstValueFrom(this.http.post<InvoiceCollectionView>(this.base + '/invoices/' + invoiceId + '/dispute/resolve', body));
  }

  send(invoiceId: string, body: { to: readonly string[]; subject?: string | null; message?: string | null }): Promise<FinanceInvoice> {
    return firstValueFrom(this.http.post<FinanceInvoice>(`${this.base}/invoices/${invoiceId}/send`, body));
  }
}
