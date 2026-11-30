import type { Routes } from '@angular/router';
import { withPermissions } from '@gggs/core/permissions';
import { CrmCompaniesPage, CrmCompanyPage, CrmDuplicatesPage } from './company-pages';
import { CrmDealPage } from './deal-page';
import { CrmHomePage } from './home-page';
import { CrmImportPage } from './import-page';
import { CrmFeedPage, CrmForecastPage, CrmScoreboardPage } from './insight-pages';
import { CrmInboundPage, CrmLeadPage, CrmLeadsPage } from './lead-pages';
import { CrmAudiencesPage, CrmCampaignPage, CrmCampaignsPage, CrmSequencesPage, CrmSuppressionPage } from './marketing-pages';
import { CrmPipelinePage } from './pipeline-page';
import { CrmEstimatePage, CrmEstimatesPage, CrmPresalesPage, CrmPresalesRequestPage } from './presales-pages';
import { CrmHandoverPage, CrmHandoversPage, CrmProposalPage, CrmProposalsPage } from './proposal-pages';
import { CrmConnectionsPage, CrmScoringPage, CrmSlaPage, CrmStagesPage, CrmTerritoriesPage } from './settings-pages';
import { CrmCompetitorsPage, CrmHealthPage, CrmTicketsPage } from './success-pages';

/** Every CRM permission: any one of them opens the CRM. */
export const ANY_CRM = [
  'crm.prospect.view', 'crm.lead.view', 'crm.deal.view', 'crm.presales.view', 'crm.proposal.view', 'crm.campaign.view', 'crm.success.view', 'crm.settings.manage',
];

/** Lazily loaded by the shell at `/crm/*`. Detail pages sit under their list, so the list's tab stays lit. */
export const CRM_ROUTES: Routes = [
  { path: '', pathMatch: 'full', component: CrmHomePage, title: 'Sales home', ...withPermissions(['crm.deal.view']) },
  { path: 'forecast', component: CrmForecastPage, title: 'Forecast', ...withPermissions(['crm.deal.view']) },
  { path: 'scoreboard', component: CrmScoreboardPage, title: 'Scoreboard', ...withPermissions(['crm.deal.view']) },

  { path: 'companies', component: CrmCompaniesPage, title: 'Prospect database', ...withPermissions(['crm.prospect.view']) },
  { path: 'companies/:id', component: CrmCompanyPage, title: 'Company', ...withPermissions(['crm.prospect.view']) },
  { path: 'import', component: CrmImportPage, title: 'Import prospects', ...withPermissions(['crm.prospect.manage']) },
  { path: 'duplicates', component: CrmDuplicatesPage, title: 'Duplicates', ...withPermissions(['crm.prospect.manage']) },

  { path: 'inbound', component: CrmInboundPage, title: 'Inbound queue', ...withPermissions(['crm.lead.view']) },
  { path: 'leads', component: CrmLeadsPage, title: 'Leads', ...withPermissions(['crm.lead.view']) },
  { path: 'leads/:id', component: CrmLeadPage, title: 'Lead', ...withPermissions(['crm.lead.view']) },

  { path: 'pipeline', component: CrmPipelinePage, title: 'Pipeline', ...withPermissions(['crm.deal.view']) },
  { path: 'pipeline/:id', component: CrmDealPage, title: 'Deal', ...withPermissions(['crm.deal.view']) },
  { path: 'feed', component: CrmFeedPage, title: 'Deal feed', ...withPermissions(['crm.deal.view']) },

  { path: 'presales', component: CrmPresalesPage, title: 'Presales requests', ...withPermissions(['crm.presales.view']) },
  { path: 'presales/:id', component: CrmPresalesRequestPage, title: 'Presales request', ...withPermissions(['crm.presales.view']) },
  { path: 'estimates', component: CrmEstimatesPage, title: 'Estimates', ...withPermissions(['crm.presales.view']) },
  { path: 'estimates/:id', component: CrmEstimatePage, title: 'Estimate', ...withPermissions(['crm.presales.view', 'crm.proposal.view']) },
  { path: 'proposals', component: CrmProposalsPage, title: 'Proposals', ...withPermissions(['crm.proposal.view']) },
  { path: 'proposals/:id', component: CrmProposalPage, title: 'Proposal', ...withPermissions(['crm.proposal.view']) },
  { path: 'handovers', component: CrmHandoversPage, title: 'Handovers', ...withPermissions(['crm.proposal.view', 'crm.deal.view']) },
  { path: 'handovers/:id', component: CrmHandoverPage, title: 'Handover', ...withPermissions(['crm.proposal.view', 'crm.deal.view']) },

  { path: 'campaigns', component: CrmCampaignsPage, title: 'Campaigns', ...withPermissions(['crm.campaign.view']) },
  { path: 'campaigns/:id', component: CrmCampaignPage, title: 'Campaign', ...withPermissions(['crm.campaign.view']) },
  { path: 'audiences', component: CrmAudiencesPage, title: 'Audiences', ...withPermissions(['crm.campaign.view']) },
  { path: 'sequences', component: CrmSequencesPage, title: 'Sequences', ...withPermissions(['crm.campaign.view', 'crm.lead.manage']) },
  { path: 'suppression', component: CrmSuppressionPage, title: 'Suppression list', ...withPermissions(['crm.campaign.view']) },

  { path: 'health', component: CrmHealthPage, title: 'Account health', ...withPermissions(['crm.success.view']) },
  { path: 'tickets', component: CrmTicketsPage, title: 'Customer tickets', ...withPermissions(['crm.success.view']) },
  { path: 'competitors', component: CrmCompetitorsPage, title: 'Competitors', ...withPermissions(ANY_CRM) },

  { path: 'settings', pathMatch: 'full', redirectTo: 'settings/stages' },
  { path: 'settings/stages', component: CrmStagesPage, title: 'Pipeline stages', ...withPermissions(ANY_CRM) },
  { path: 'settings/scoring', component: CrmScoringPage, title: 'Lead scoring', ...withPermissions(['crm.settings.manage', 'crm.lead.view']) },
  { path: 'settings/territories', component: CrmTerritoriesPage, title: 'Territories', ...withPermissions(ANY_CRM) },
  { path: 'settings/sla', component: CrmSlaPage, title: 'SLA policies', ...withPermissions(['crm.settings.manage', 'crm.success.view']) },
  { path: 'settings/connections', component: CrmConnectionsPage, title: 'Connections', ...withPermissions(ANY_CRM) },
];
