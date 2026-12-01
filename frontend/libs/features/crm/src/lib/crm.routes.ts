import type { Routes } from '@angular/router';
import { withPermissions } from '@gggs/core/permissions';
import { CrmCompaniesPage, CrmCompanyPage, CrmDuplicatesPage } from './company-pages';
import { CrmDealPage } from './deal-page';
import { CrmHomePage } from './home-page';
import { CrmImportPage } from './import-page';
import { CrmFeedPage, CrmForecastPage } from './insight-pages';
import { CrmInboundPage, CrmLeadPage, CrmLeadsPage } from './lead-pages';
import { CrmAudiencePage, CrmAudiencesPage } from './audience-pages';
import { CrmCampaignPage, CrmCampaignsPage } from './campaign-pages';
import { CrmSequencesPage, CrmSuppressionPage } from './marketing-pages';
import { CrmMarketingSettingsPage, CrmTemplatePage, CrmTemplatesPage } from './template-pages';
import { CrmPipelinePage } from './pipeline-page';
import { CrmEstimatePage, CrmPresalesPage, CrmPresalesRequestPage } from './presales-pages';
import { CrmHandoverPage, CrmHandoversPage, CrmProposalPage, CrmProposalsPage } from './proposal-pages';
import { CrmConnectionsPage, CrmScoringPage, CrmStagesPage } from './settings-pages';
import { CrmHealthPage } from './success-pages';

/** Every CRM permission: any one of them opens the CRM. */
export const ANY_CRM = [
  'crm.prospect.view', 'crm.lead.view', 'crm.deal.view', 'crm.presales.view', 'crm.proposal.view', 'crm.campaign.view', 'crm.success.view', 'crm.settings.manage',
];

/** Lazily loaded by the shell at `/crm/*`. Detail pages sit under their list, so the list's tab stays lit. */
export const CRM_ROUTES: Routes = [
  { path: '', pathMatch: 'full', component: CrmHomePage, title: 'Sales home', ...withPermissions(['crm.deal.view']) },
  { path: 'forecast', component: CrmForecastPage, title: 'Forecast', ...withPermissions(['crm.deal.view']) },
  // The scoreboard is a card on Sales home now; old links land there.
  { path: 'scoreboard', redirectTo: '', pathMatch: 'full' },

  { path: 'companies', component: CrmCompaniesPage, title: 'Prospect database', ...withPermissions(['crm.prospect.view']) },
  // Import is the second view of Prospect database (the toggle on both pages), so its tab stays lit.
  { path: 'companies/import', component: CrmImportPage, title: 'Import prospects', ...withPermissions(['crm.prospect.manage']) },
  { path: 'companies/:id', component: CrmCompanyPage, title: 'Company', ...withPermissions(['crm.prospect.view']) },
  { path: 'import', redirectTo: 'companies/import', pathMatch: 'full' },
  { path: 'duplicates', component: CrmDuplicatesPage, title: 'Duplicates', ...withPermissions(['crm.prospect.manage']) },

  { path: 'inbound', component: CrmInboundPage, title: 'Inbound queue', ...withPermissions(['crm.lead.view']) },
  { path: 'leads', component: CrmLeadsPage, title: 'Leads', ...withPermissions(['crm.lead.view']) },
  { path: 'leads/:id', component: CrmLeadPage, title: 'Lead', ...withPermissions(['crm.lead.view']) },

  { path: 'pipeline', component: CrmPipelinePage, title: 'Pipeline', ...withPermissions(['crm.deal.view']) },
  { path: 'pipeline/:id', component: CrmDealPage, title: 'Deal', ...withPermissions(['crm.deal.view']) },
  { path: 'feed', component: CrmFeedPage, title: 'Deal feed', ...withPermissions(['crm.deal.view']) },

  { path: 'presales', component: CrmPresalesPage, title: 'Presales', ...withPermissions(['crm.presales.view']) },
  // One Presales screen: each request shows its estimate. Estimate pages sit under it, so the tab stays lit.
  { path: 'presales/estimates', redirectTo: 'presales', pathMatch: 'full' },
  { path: 'presales/estimates/:id', component: CrmEstimatePage, title: 'Estimate', ...withPermissions(['crm.presales.view', 'crm.proposal.view']) },
  { path: 'presales/:id', component: CrmPresalesRequestPage, title: 'Presales request', ...withPermissions(['crm.presales.view']) },
  { path: 'estimates', redirectTo: 'presales', pathMatch: 'full' },
  { path: 'estimates/:id', redirectTo: 'presales/estimates/:id' },
  { path: 'proposals', component: CrmProposalsPage, title: 'Proposals', ...withPermissions(['crm.proposal.view']) },
  { path: 'proposals/:id', component: CrmProposalPage, title: 'Proposal', ...withPermissions(['crm.proposal.view']) },
  { path: 'handovers', component: CrmHandoversPage, title: 'Handovers', ...withPermissions(['crm.proposal.view', 'crm.deal.view']) },
  { path: 'handovers/:id', component: CrmHandoverPage, title: 'Handover', ...withPermissions(['crm.proposal.view', 'crm.deal.view']) },

  { path: 'campaigns', component: CrmCampaignsPage, title: 'Campaigns', ...withPermissions(['crm.campaign.view']) },
  { path: 'campaigns/:id', component: CrmCampaignPage, title: 'Campaign', ...withPermissions(['crm.campaign.view']) },
  { path: 'audiences', component: CrmAudiencesPage, title: 'Audiences', ...withPermissions(['crm.campaign.view']) },
  { path: 'audiences/:id', component: CrmAudiencePage, title: 'Audience', ...withPermissions(['crm.campaign.view']) },
  { path: 'templates', component: CrmTemplatesPage, title: 'Templates', ...withPermissions(['crm.campaign.view']) },
  { path: 'templates/:id', component: CrmTemplatePage, title: 'Template', ...withPermissions(['crm.campaign.view']) },
  { path: 'sequences', component: CrmSequencesPage, title: 'Sequences', ...withPermissions(['crm.campaign.view', 'crm.lead.manage']) },
  { path: 'marketing-settings', component: CrmMarketingSettingsPage, title: 'Marketing settings', ...withPermissions(['crm.campaign.view']) },
  { path: 'suppression', component: CrmSuppressionPage, title: 'Suppression list', ...withPermissions(['crm.campaign.view']) },

  { path: 'health', component: CrmHealthPage, title: 'Account health', ...withPermissions(['crm.success.view']) },

  { path: 'settings', pathMatch: 'full', redirectTo: 'settings/stages' },
  { path: 'settings/stages', component: CrmStagesPage, title: 'Pipeline stages', ...withPermissions(ANY_CRM) },
  { path: 'settings/scoring', component: CrmScoringPage, title: 'Lead scoring', ...withPermissions(['crm.settings.manage', 'crm.lead.view']) },
  { path: 'settings/connections', component: CrmConnectionsPage, title: 'Connections', ...withPermissions(ANY_CRM) },
];
