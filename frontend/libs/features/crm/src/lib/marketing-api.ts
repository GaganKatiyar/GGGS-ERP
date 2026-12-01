import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import type { ImportPreview } from './crm-models';
import type {
  AudiencePeople, AudienceSummary, MarketingSettings, MarketingSettingsInput, MarketingSummary, MessageInput, MessageView, PeopleImportResult, PersonInput,
  RecipientPage, TemplateInput, TemplateItem, TestResult,
} from './marketing-models';

/** Email campaigns, templates, audience people and marketing settings, under `/api/v1/crm`. */
@Injectable({ providedIn: 'root' })
export class MarketingApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/v1/crm';

  private get<T>(path: string, params?: HttpParams): Promise<T> {
    return firstValueFrom(this.http.get<T>(`${this.base}${path}`, { params }));
  }

  private post<T>(path: string, body: unknown = {}): Promise<T> {
    return firstValueFrom(this.http.post<T>(`${this.base}${path}`, body));
  }

  private put<T>(path: string, body: unknown): Promise<T> {
    return firstValueFrom(this.http.put<T>(`${this.base}${path}`, body));
  }

  summary(): Promise<MarketingSummary> { return this.get('/marketing/summary'); }

  message(id: string): Promise<MessageView> { return this.get(`/campaigns/${id}/message`); }
  saveMessage(id: string, body: MessageInput): Promise<MessageView> { return this.put(`/campaigns/${id}/message`, body); }
  test(id: string, to: string): Promise<TestResult> { return this.post(`/campaigns/${id}/message/test`, { to }); }
  send(id: string): Promise<MessageView> { return this.post(`/campaigns/${id}/send`); }
  act(id: string, action: 'pause' | 'resume' | 'stop' | 'unschedule' | 'retry'): Promise<MessageView> { return this.post(`/campaigns/${id}/${action}`); }
  duplicate(id: string): Promise<{ readonly id: string }> { return this.post(`/campaigns/${id}/duplicate`); }

  recipients(id: string, show: string, search: string, page: number): Promise<RecipientPage> {
    let params = new HttpParams().set('page', page);
    if (show) {
      params = params.set('show', show);
    }

    if (search.trim()) {
      params = params.set('search', search.trim());
    }

    return this.get(`/campaigns/${id}/recipients`, params);
  }

  templates(): Promise<readonly TemplateItem[]> { return this.get('/email-templates'); }
  saveTemplate(id: string | null, body: TemplateInput): Promise<TemplateItem> { return id ? this.put(`/email-templates/${id}`, body) : this.post('/email-templates', body); }
  deleteTemplate(id: string): Promise<void> { return firstValueFrom(this.http.delete<void>(`${this.base}/email-templates/${id}`)); }

  audiences(): Promise<readonly AudienceSummary[]> { return this.get('/marketing/audiences'); }
  people(id: string): Promise<AudiencePeople> { return this.get(`/audiences/${id}/people`); }
  addPerson(id: string, body: PersonInput): Promise<AudiencePeople> { return this.post(`/audiences/${id}/people`, body); }
  removePerson(id: string, personId: string): Promise<AudiencePeople> { return firstValueFrom(this.http.delete<AudiencePeople>(`${this.base}/audiences/${id}/people/${personId}`)); }

  previewPeople(file: File): Promise<ImportPreview> {
    const form = new FormData();
    form.append('file', file);
    return this.post('/audiences/people/preview', form);
  }

  importPeople(id: string, file: File, mapping: Readonly<Record<string, string | null>>): Promise<PeopleImportResult> {
    const form = new FormData();
    form.append('file', file);
    form.append('mapping', JSON.stringify(mapping));
    return this.post(`/audiences/${id}/people/import`, form);
  }

  settings(): Promise<MarketingSettings> { return this.get('/marketing/settings'); }
  saveSettings(body: MarketingSettingsInput): Promise<MarketingSettings> { return this.put('/marketing/settings', body); }
}
