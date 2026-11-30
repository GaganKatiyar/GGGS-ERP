import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import type {
  ActivityInput, ActivityItem, AudienceInput, AudienceItem, AudienceMember, CampaignDetail, CampaignInput, CampaignList, CompanyDetail, CompanyInput, CompanyList,
  CompetitorInput, CompetitorItem, ContactInput, ContactItem, CrmHome, CrmOptions, CrmSettings, DealDetail, DealInput, DealList, DuplicatePair, EstimateDetail,
  EstimateInput, EstimateRow, ForecastView, HandoverDetail, HandoverInput, HandoverRow, HealthItem, ImportPreview, ImportResult, LeadDetail, LeadInput, LeadList,
  LeadStatus, LifecycleStage, PresalesDetail, PresalesInput, PresalesRow, PresalesStatus, ProposalDetail, ProposalInput, ProposalRow, Scoreboard, ScoringView,
  SequenceInput, SequenceItem, SlaItem, StageInput, StageItem, SuppressionItem, TerritoryInput, TerritoryItem, TicketInput, TicketRow, TicketStatus,
} from './crm-models';

function params(values: Record<string, string | number | boolean | null | undefined>): HttpParams {
  let result = new HttpParams();
  for (const [key, value] of Object.entries(values)) {
    if (value !== null && value !== undefined && value !== '') {
      result = result.set(key, String(value));
    }
  }

  return result;
}

/** The CRM's endpoints, `/api/v1/crm`. */
@Injectable({ providedIn: 'root' })
export class CrmApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/v1/crm';
  private optionsCache: Promise<CrmOptions> | null = null;

  private get<T>(path: string, query: Record<string, string | number | boolean | null | undefined> = {}): Promise<T> {
    return firstValueFrom(this.http.get<T>(`${this.base}${path}`, { params: params(query) }));
  }

  private post<T>(path: string, body: unknown = {}): Promise<T> {
    return firstValueFrom(this.http.post<T>(`${this.base}${path}`, body));
  }

  private put<T>(path: string, body: unknown): Promise<T> {
    return firstValueFrom(this.http.put<T>(`${this.base}${path}`, body));
  }

  private delete<T>(path: string): Promise<T> {
    return firstValueFrom(this.http.delete<T>(`${this.base}${path}`));
  }

  /** Stages, competitors, campaigns and the other lists forms pick from; kept until set-up changes. */
  options(fresh = false): Promise<CrmOptions> {
    if (fresh || !this.optionsCache) {
      this.optionsCache = this.get<CrmOptions>('/options');
      this.optionsCache.catch(() => (this.optionsCache = null));
    }

    return this.optionsCache;
  }

  forgetOptions(): void {
    this.optionsCache = null;
  }

  home(): Promise<CrmHome> { return this.get('/home'); }
  forecast(year?: number, quarter?: number): Promise<ForecastView> { return this.get('/forecast', { year, quarter }); }
  scoreboard(): Promise<Scoreboard> { return this.get('/scoreboard'); }
  saveTarget(ownerEmployeeId: string, year: number, quarter: number, amount: number): Promise<void> { return this.put('/targets', { ownerEmployeeId, year, quarter, amount }); }

  companies(query: { q?: string; lifecycle?: LifecycleStage | ''; ownerId?: string; territoryId?: string } = {}): Promise<CompanyList> { return this.get('/companies', query); }
  company(id: string): Promise<CompanyDetail> { return this.get(`/companies/${id}`); }
  saveCompany(id: string | null, body: CompanyInput): Promise<CompanyDetail> { return id ? this.put(`/companies/${id}`, body) : this.post('/companies', body); }
  saveContact(companyId: string, contactId: string | null, body: ContactInput): Promise<ContactItem> {
    return contactId ? this.put(`/companies/${companyId}/contacts/${contactId}`, body) : this.post(`/companies/${companyId}/contacts`, body);
  }
  deleteContact(companyId: string, contactId: string): Promise<void> { return this.delete(`/companies/${companyId}/contacts/${contactId}`); }
  duplicates(): Promise<DuplicatePair[]> { return this.get('/companies/duplicates'); }
  merge(keepId: string, otherId: string): Promise<CompanyDetail> { return this.post(`/companies/${keepId}/merge/${otherId}`); }
  previewImport(file: File): Promise<ImportPreview> {
    const form = new FormData();
    form.append('file', file);
    return this.post('/imports/preview', form);
  }
  runImport(file: File, mapping: Record<string, string | null>, apply: boolean): Promise<ImportResult> {
    const form = new FormData();
    form.append('file', file);
    form.append('mapping', JSON.stringify(mapping));
    form.append('apply', String(apply));
    return this.post('/imports', form);
  }
  health(): Promise<HealthItem[]> { return this.get('/health'); }

  leads(query: { status?: LeadStatus | ''; inbound?: boolean; ownerId?: string; q?: string } = {}): Promise<LeadList> { return this.get('/leads', query); }
  lead(id: string): Promise<LeadDetail> { return this.get(`/leads/${id}`); }
  saveLead(id: string | null, body: LeadInput): Promise<LeadDetail> { return id ? this.put(`/leads/${id}`, body) : this.post('/leads', body); }
  assignLead(id: string, ownerEmployeeId: string): Promise<LeadDetail> { return this.post(`/leads/${id}/assign`, { ownerEmployeeId }); }
  leadStatus(id: string, status: LeadStatus): Promise<LeadDetail> { return this.post(`/leads/${id}/status`, { status }); }
  leadSignals(id: string, signals: readonly string[]): Promise<LeadDetail> { return this.post(`/leads/${id}/signals`, { signals }); }
  disqualify(id: string, reason: string): Promise<LeadDetail> { return this.post(`/leads/${id}/disqualify`, { reason }); }
  qualify(id: string, body: DealInput): Promise<DealDetail> { return this.post(`/leads/${id}/qualify`, body); }
  enroll(id: string, sequenceId: string): Promise<LeadDetail> { return this.post(`/leads/${id}/enroll`, { sequenceId }); }
  replied(id: string): Promise<LeadDetail> { return this.post(`/leads/${id}/replied`); }
  stopSequence(id: string): Promise<LeadDetail> { return this.post(`/leads/${id}/stop-sequence`); }

  deals(query: { ownerId?: string; stageId?: string; open?: boolean; companyId?: string; q?: string } = {}): Promise<DealList> { return this.get('/deals', query); }
  deal(id: string): Promise<DealDetail> { return this.get(`/deals/${id}`); }
  saveDeal(id: string | null, body: DealInput): Promise<DealDetail> { return id ? this.put(`/deals/${id}`, body) : this.post('/deals', body); }
  moveDeal(id: string, stageId: string): Promise<DealDetail> { return this.post(`/deals/${id}/stage`, { stageId }); }
  win(id: string): Promise<DealDetail> { return this.post(`/deals/${id}/win`); }
  lose(id: string, reason: string, competitorId: string | null): Promise<DealDetail> { return this.post(`/deals/${id}/lose`, { reason, competitorId }); }
  feed(): Promise<ActivityItem[]> { return this.get('/deals/feed'); }
  log(body: ActivityInput): Promise<ActivityItem> { return this.post('/activities', body); }
  complete(id: string, done: boolean): Promise<ActivityItem> { return this.post(`/activities/${id}/done`, { done }); }
  tasks(): Promise<ActivityItem[]> { return this.get('/tasks'); }

  presales(): Promise<PresalesRow[]> { return this.get('/presales'); }
  presalesRequest(id: string): Promise<PresalesDetail> { return this.get(`/presales/${id}`); }
  savePresales(id: string | null, body: PresalesInput): Promise<PresalesDetail> { return id ? this.put(`/presales/${id}`, body) : this.post('/presales', body); }
  presalesStatus(id: string, status: PresalesStatus): Promise<PresalesDetail> { return this.post(`/presales/${id}/status`, { status }); }
  estimates(): Promise<EstimateRow[]> { return this.get('/estimates'); }
  estimate(id: string): Promise<EstimateDetail> { return this.get(`/estimates/${id}`); }
  saveEstimate(id: string | null, body: EstimateInput): Promise<EstimateDetail> { return id ? this.put(`/estimates/${id}`, body) : this.post('/estimates', body); }
  submitEstimate(id: string): Promise<EstimateDetail> { return this.post(`/estimates/${id}/submit`); }
  reviseEstimate(id: string): Promise<EstimateDetail> { return this.post(`/estimates/${id}/revise`); }
  proposals(): Promise<ProposalRow[]> { return this.get('/proposals'); }
  proposal(id: string): Promise<ProposalDetail> { return this.get(`/proposals/${id}`); }
  saveProposal(id: string | null, body: ProposalInput): Promise<ProposalDetail> { return id ? this.put(`/proposals/${id}`, body) : this.post('/proposals', body); }
  proposalAction(id: string, action: 'submit' | 'sent' | 'accepted' | 'declined' | 'revise'): Promise<ProposalDetail> { return this.post(`/proposals/${id}/${action}`); }
  handovers(): Promise<HandoverRow[]> { return this.get('/handovers'); }
  handover(id: string): Promise<HandoverDetail> { return this.get(`/handovers/${id}`); }
  saveHandover(id: string, body: HandoverInput): Promise<HandoverDetail> { return this.put(`/handovers/${id}`, body); }
  acceptHandover(id: string): Promise<HandoverDetail> { return this.post(`/handovers/${id}/accept`); }

  campaigns(): Promise<CampaignList> { return this.get('/campaigns'); }
  campaign(id: string): Promise<CampaignDetail> { return this.get(`/campaigns/${id}`); }
  saveCampaign(id: string | null, body: CampaignInput): Promise<CampaignDetail> { return id ? this.put(`/campaigns/${id}`, body) : this.post('/campaigns', body); }
  audiences(): Promise<AudienceItem[]> { return this.get('/audiences'); }
  audienceMembers(id: string): Promise<AudienceMember[]> { return this.get(`/audiences/${id}/members`); }
  saveAudience(id: string | null, body: AudienceInput): Promise<AudienceItem> { return id ? this.put(`/audiences/${id}`, body) : this.post('/audiences', body); }
  deleteAudience(id: string): Promise<void> { return this.delete(`/audiences/${id}`); }
  sequences(): Promise<SequenceItem[]> { return this.get('/sequences'); }
  saveSequence(id: string | null, body: SequenceInput): Promise<SequenceItem[]> { return id ? this.put(`/sequences/${id}`, body) : this.post('/sequences', body); }
  suppressions(): Promise<SuppressionItem[]> { return this.get('/suppressions'); }
  suppress(value: string, reason: string): Promise<SuppressionItem[]> { return this.post('/suppressions', { value, reason }); }
  unsuppress(id: string): Promise<SuppressionItem[]> { return this.delete(`/suppressions/${id}`); }

  tickets(open = false, companyId?: string): Promise<TicketRow[]> { return this.get('/tickets', { open, companyId }); }
  raiseTicket(body: TicketInput): Promise<TicketRow> { return this.post('/tickets', body); }
  saveTicket(id: string, body: TicketInput): Promise<TicketRow> { return this.put(`/tickets/${id}`, body); }
  ticketStatus(id: string, status: TicketStatus): Promise<TicketRow> { return this.post(`/tickets/${id}/status`, { status }); }
  competitors(): Promise<CompetitorItem[]> { return this.get('/competitors'); }
  saveCompetitor(id: string | null, body: CompetitorInput): Promise<CompetitorItem[]> { return id ? this.put(`/competitors/${id}`, body) : this.post('/competitors', body); }

  saveSettings(body: CrmSettings): Promise<CrmSettings> { return this.put('/settings', body); }
  stages(): Promise<StageItem[]> { return this.get('/stages'); }
  saveStages(body: readonly StageInput[]): Promise<StageItem[]> { return this.put('/stages', body); }
  scoring(): Promise<ScoringView> { return this.get('/scoring'); }
  saveScoring(body: ScoringView): Promise<ScoringView> { return this.put('/scoring', body); }
  territories(): Promise<TerritoryItem[]> { return this.get('/territories'); }
  saveTerritory(id: string | null, body: TerritoryInput): Promise<TerritoryItem[]> { return id ? this.put(`/territories/${id}`, body) : this.post('/territories', body); }
  deleteTerritory(id: string): Promise<TerritoryItem[]> { return this.delete(`/territories/${id}`); }
  sla(): Promise<SlaItem[]> { return this.get('/sla'); }
  saveSla(body: readonly SlaItem[]): Promise<SlaItem[]> { return this.put('/sla', body); }
}
