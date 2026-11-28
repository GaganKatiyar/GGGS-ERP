import type { Routes } from '@angular/router';
import { withPermissions } from '@gggs/core/permissions';
import { BillingApprovalsPage } from './billing/billing-approvals-page';
import { BillingQueuePage } from './billing/billing-queue-page';
import { InvoicePage } from './billing/invoice-page';
import { InvoicesPage } from './billing/invoices-page';
import { InvoiceEditorPage } from './billing/invoice-editor-page';
import { InvoiceInboxPage } from './billing/invoice-inbox-page';
import { RaiseBillingPage } from './billing/raise-billing-page';
import { ProjectDashboardPage } from './portfolio/project-dashboard-page';
import { BillingPage } from './portfolio/billing-page';
import { PortfolioPage } from './portfolio/portfolio-page';
import { ServiceLevelsPage } from './portfolio/service-levels-page';
import { ProjectDocumentsPage } from './portfolio/project-documents-page';
import { PortfolioFinancialsPage } from './portfolio/financials-page';
import { MilestonesPage } from './portfolio/milestones-page';
import { ProjectSettingsPage } from './project-settings-page';
import { ActivityTrackingPage } from './checkins/activity-tracking-page';
import { CheckInReviewPage } from './checkins/check-in-review-page';
import { MyCheckInsPage } from './checkins/my-check-ins-page';
import { ResourcePerformancePage } from './checkins/resource-performance-page';
import { ProjectWorkspacePage } from './workspace/project-workspace-page';

/** Lazily loaded by the shell at `/projects/*`. The cross-project registers come before `:id`. */
export const PROJECTS_ROUTES: Routes = [
  { path: '', component: ProjectDashboardPage, title: 'Project Dashboard' },
  { path: 'delivery', redirectTo: '/projects' },
  { path: 'milestones', component: MilestonesPage, title: 'Project Milestones', ...withPermissions(['project.milestone.view']) },
  { path: 'portfolio', component: PortfolioPage, title: 'Portfolio', ...withPermissions(['project.financials.view']) },
  { path: 'financials', component: PortfolioFinancialsPage, title: 'Project financials', ...withPermissions(['project.financials.view']) },
  { path: 'service-levels', component: ServiceLevelsPage, title: 'Service levels', ...withPermissions(['project.task.view']) },
  { path: 'documents', component: ProjectDocumentsPage, title: 'Project Documents', ...withPermissions(['document.file.view']) },
  { path: 'check-in-review', component: CheckInReviewPage, title: 'Check-in Review', ...withPermissions(['project.checkin.review']) },
  { path: 'resource-performance', component: ResourcePerformancePage, title: 'Resource Performance', ...withPermissions(['project.checkin.review']) },
  { path: 'activity-tracking', component: ActivityTrackingPage, title: 'Check-in settings', ...withPermissions(['project.settings.manage']) },
  { path: 'billing-triggers', redirectTo: '/projects/milestones?billing=raise' },
  // Billing and invoices moved to Invoicing; old links still open.
  { path: 'billing-approvals', redirectTo: '/invoicing/approvals', pathMatch: 'full' },
  { path: 'billing', redirectTo: '/invoicing/queue', pathMatch: 'full' },
  { path: 'billing/monthly', redirectTo: '/invoicing/monthly', pathMatch: 'full' },
  { path: 'invoice-inbox', redirectTo: '/invoicing', pathMatch: 'full' },
  { path: 'invoices', redirectTo: '/invoicing/invoices', pathMatch: 'full' },
  { path: 'invoices/:invoiceId/edit', redirectTo: '/invoicing/invoices/:invoiceId/edit', pathMatch: 'full' },
  { path: 'invoices/:invoiceId', redirectTo: '/invoicing/invoices/:invoiceId', pathMatch: 'full' },
  { path: 'settings', component: ProjectSettingsPage, title: 'Project settings', ...withPermissions(['project.settings.manage']) },
  { path: ':id', component: ProjectWorkspacePage, title: 'Project' },
  {
    path: ':id/billing/:milestoneId',
    component: RaiseBillingPage,
    title: 'Raise for billing',
    ...withPermissions(['project.billing.raise', 'project.financials.view', 'project.billing.approve']),
  },
];

/** Lazily loaded by the shell at `/me/check-ins`. */
export const MY_CHECK_INS_ROUTES: Routes = [{ path: '', component: MyCheckInsPage, title: 'My check-ins' }];

/** Lazily loaded by the shell at `/invoicing/*`: approving what project managers raise, invoicing it and tracking every invoice. */
export const INVOICING_ROUTES: Routes = [
  { path: '', component: InvoiceInboxPage, title: 'Invoice Inbox', ...withPermissions(['project.financials.view']) },
  { path: 'approvals', component: BillingApprovalsPage, title: 'Billing approvals', ...withPermissions(['project.billing.approve']) },
  { path: 'queue', component: BillingQueuePage, title: 'Billing queue', ...withPermissions(['project.financials.view']) },
  { path: 'invoices', component: InvoicesPage, title: 'Invoices', ...withPermissions(['project.financials.view']) },
  { path: 'invoices/:invoiceId/edit', component: InvoiceEditorPage, title: 'Edit invoice', ...withPermissions(['project.financials.manage']) },
  { path: 'invoices/:invoiceId', component: InvoicePage, title: 'Invoice', ...withPermissions(['project.financials.view']) },
  { path: 'monthly', component: BillingPage, title: 'Monthly billing', ...withPermissions(['project.financials.view']) },
];
