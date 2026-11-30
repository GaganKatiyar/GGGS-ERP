import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import type {
  ApprovalSetupView,
  AttachmentPurpose,
  BillingPeriod,
  BillingMilestoneList,
  BookingAttachment,
  BookingCompanyOption,
  BookingCustomerContext,
  BookingCustomerOption,
  BookingInput,
  BookingList,
  BookingMilestone,
  BookingPartnerOption,
  BookingQuery,
  BookingSetup,
  BookingView,
  DealBookingPrefill,
  FormFieldInput,
  FormFieldItem,
} from '@gggs/shared/models';
import { firstValueFrom } from 'rxjs';

/** Drops empty values so the query string carries only what was asked for. */
function query(values: object): Record<string, string | number | boolean> {
  const result: Record<string, string | number | boolean> = {};
  for (const [key, value] of Object.entries(values)) {
    if (value !== undefined && value !== null && value !== '') {
      result[key] = value as string | number | boolean;
    }
  }
  return result;
}

/** Sales bookings, their approval and the booking form's fields (`/api/v1/sales`). */
@Injectable({ providedIn: 'root' })
export class SalesApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/v1/sales';

  // Billing milestones across customers
  milestones(): Promise<BillingMilestoneList> {
    return firstValueFrom(this.http.get<BillingMilestoneList>(`${this.base}/milestones`));
  }

  // Bookings
  list(filters: BookingQuery = {}): Promise<BookingList> {
    return firstValueFrom(this.http.get<BookingList>(`${this.base}/bookings`, { params: query(filters) }));
  }

  get(id: string): Promise<BookingView> {
    return firstValueFrom(this.http.get<BookingView>(`${this.base}/bookings/${id}`));
  }

  save(id: string | null, body: BookingInput): Promise<BookingView> {
    return firstValueFrom(
      id ? this.http.put<BookingView>(`${this.base}/bookings/${id}`, body) : this.http.post<BookingView>(`${this.base}/bookings`, body),
    );
  }

  submit(id: string): Promise<BookingView> {
    return firstValueFrom(this.http.post<BookingView>(`${this.base}/bookings/${id}/submit`, {}));
  }

  withdraw(id: string): Promise<BookingView> {
    return firstValueFrom(this.http.post<BookingView>(`${this.base}/bookings/${id}/withdraw`, {}));
  }

  async remove(id: string): Promise<void> {
    await firstValueFrom(this.http.delete(`${this.base}/bookings/${id}`));
  }

  attach(id: string, file: File, purpose: AttachmentPurpose, documentTypeCode: string | null): Promise<BookingAttachment> {
    const form = new FormData();
    form.append('file', file, file.name);
    form.append('purpose', purpose);
    if (documentTypeCode) {
      form.append('documentTypeCode', documentTypeCode);
    }

    return firstValueFrom(this.http.post<BookingAttachment>(`${this.base}/bookings/${id}/attachments`, form));
  }

  async removeAttachment(id: string, attachmentId: string): Promise<void> {
    await firstValueFrom(this.http.delete(`${this.base}/bookings/${id}/attachments/${attachmentId}`));
  }

  /** Fetched through HttpClient so the session goes with it. */
  attachmentContent(id: string, attachmentId: string): Promise<Blob> {
    return firstValueFrom(this.http.get(`${this.base}/bookings/${id}/attachments/${attachmentId}/content`, { responseType: 'blob' }));
  }

  // What the form picks from
  customers(): Promise<readonly BookingCustomerOption[]> {
    return firstValueFrom(this.http.get<readonly BookingCustomerOption[]>(`${this.base}/customers`));
  }

  customer(id: string): Promise<BookingCustomerContext> {
    return firstValueFrom(this.http.get<BookingCustomerContext>(`${this.base}/customers/${id}`));
  }

  /** What a booking raised from a won CRM deal starts with. */
  dealPrefill(dealId: string): Promise<DealBookingPrefill> {
    return firstValueFrom(this.http.get<DealBookingPrefill>(`/api/v1/crm/deals/${dealId}/booking-prefill`));
  }

  partners(): Promise<readonly BookingPartnerOption[]> {
    return firstValueFrom(this.http.get<readonly BookingPartnerOption[]>(`${this.base}/partners`));
  }

  companies(): Promise<readonly BookingCompanyOption[]> {
    return firstValueFrom(this.http.get<readonly BookingCompanyOption[]>(`${this.base}/companies`));
  }

  /** One billing milestone per period between the dates, for a T&M booking. */
  billingCalendar(startDate: string, endDate: string, period: BillingPeriod): Promise<readonly BookingMilestone[]> {
    return firstValueFrom(this.http.post<readonly BookingMilestone[]>(`${this.base}/billing-calendar`, { startDate, endDate, period }));
  }

  // Approval
  setup(id: string): Promise<ApprovalSetupView> {
    return firstValueFrom(this.http.get<ApprovalSetupView>(`${this.base}/approvals/${id}/setup`));
  }

  saveSetup(id: string, setup: BookingSetup): Promise<ApprovalSetupView> {
    return firstValueFrom(this.http.put<ApprovalSetupView>(`${this.base}/approvals/${id}/setup`, setup));
  }

  approve(id: string, comment: string | null, setup: BookingSetup): Promise<BookingView> {
    return firstValueFrom(this.http.post<BookingView>(`${this.base}/approvals/${id}/approve`, { comment, setup }));
  }

  sendBack(id: string, comment: string, reject: boolean): Promise<BookingView> {
    return firstValueFrom(this.http.post<BookingView>(`${this.base}/approvals/${id}/${reject ? 'reject' : 'return'}`, { comment }));
  }

  // Form fields
  formFields(includeRemoved = false): Promise<readonly FormFieldItem[]> {
    return firstValueFrom(this.http.get<readonly FormFieldItem[]>(`${this.base}/form-fields`, { params: query({ includeRemoved: includeRemoved || null }) }));
  }

  saveFormField(id: string | null, body: FormFieldInput): Promise<readonly FormFieldItem[]> {
    return firstValueFrom(
      id
        ? this.http.put<readonly FormFieldItem[]>(`${this.base}/form-fields/${id}`, body)
        : this.http.post<readonly FormFieldItem[]>(`${this.base}/form-fields`, body),
    );
  }

  configureFormField(id: string, visible: boolean, required: boolean): Promise<readonly FormFieldItem[]> {
    return firstValueFrom(this.http.put<readonly FormFieldItem[]>(`${this.base}/form-fields/${id}/config`, { visible, required }));
  }

  removeFormField(id: string, remove: boolean): Promise<readonly FormFieldItem[]> {
    return firstValueFrom(this.http.post<readonly FormFieldItem[]>(`${this.base}/form-fields/${id}/${remove ? 'remove' : 'restore'}`, {}));
  }
}
