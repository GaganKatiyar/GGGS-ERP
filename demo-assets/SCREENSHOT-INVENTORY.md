# Screenshot inventory

Captured from the running application, organisation `demo001`, at 1440x900 with 2x pixel density (2880x1800 files), by `frontend/tools/demo/capture-screenshots.mjs`. Every image is of a real screen with demo data; none is edited or mocked up. The CRM and Marketing screens were captured on 2026-12-01, the rest on 2026-11-28.

Each page was checked as it was captured (see `screenshots/manifest.json`): **0 console errors, 0 failed API calls and 0 empty states across all 54 screenshots**, and every detail page opened its record.

Personal data: all people, companies and addresses are fictional (`.example` domains). No passwords, tokens, bank account numbers or statutory identifiers (PAN, UAN) appear on any captured screen. The CRM suppression list is not captured: it holds one seeded address on a real email provider (see README, Known limitations).

## 1. Login screen

| File | Screen | Signed in as |
|---|---|---|
| [screenshots/login/01-sign-in.png](screenshots/login/01-sign-in.png) | `/sign-in` | Not signed in |

## 2. Main dashboard

| File | Screen | Signed in as |
|---|---|---|
| [screenshots/dashboard/01-home-dashboard.png](screenshots/dashboard/01-home-dashboard.png) | `/dashboard` | Demo Administrator |
| [screenshots/dashboard/02-executive-dashboard.png](screenshots/dashboard/02-executive-dashboard.png) | `/analytics/executive` | Executive |

## 3. Company management

| File | Screen | Signed in as |
|---|---|---|
| [screenshots/company/01-companies.png](screenshots/company/01-companies.png) | `/org/companies` | Demo Administrator |
| [screenshots/company/02-org-structure.png](screenshots/company/02-org-structure.png) | `/org/structure` | Demo Administrator |
| [screenshots/company/03-locations.png](screenshots/company/03-locations.png) | `/org/locations` | Demo Administrator |

## 4. Employee management

| File | Screen | Signed in as |
|---|---|---|
| [screenshots/employees/01-directory.png](screenshots/employees/01-directory.png) | `/employees` | HR Manager |
| [screenshots/employees/02-employee-360.png](screenshots/employees/02-employee-360.png) | `/employees then opened /employees/{id}` | HR Manager |
| [screenshots/employees/03-org-chart.png](screenshots/employees/03-org-chart.png) | `/employees/org-chart` | HR Manager |

## Time and attendance (extra)

| File | Screen | Signed in as |
|---|---|---|
| [screenshots/time/01-attendance.png](screenshots/time/01-attendance.png) | `/attendance` | HR Manager |
| [screenshots/time/02-leave-requests.png](screenshots/time/02-leave-requests.png) | `/leave/requests` | HR Manager |

## 5. Customer management

| File | Screen | Signed in as |
|---|---|---|
| [screenshots/customers/01-clients.png](screenshots/customers/01-clients.png) | `/clients` | Sales Manager |
| [screenshots/customers/02-client-detail.png](screenshots/customers/02-client-detail.png) | `/clients then opened /clients/{id}` | Sales Manager |
| [screenshots/customers/03-contracts.png](screenshots/customers/03-contracts.png) | `/contracts` | Sales Manager |

## 10. Sales management: bookings

| File | Screen | Signed in as |
|---|---|---|
| [screenshots/sales/01-sales-bookings.png](screenshots/sales/01-sales-bookings.png) | `/sales/bookings` | Sales Manager |

## 10. Sales management: CRM

| File | Screen | Signed in as |
|---|---|---|
| [screenshots/crm/01-sales-home.png](screenshots/crm/01-sales-home.png) | `/crm` | Sales Manager |
| [screenshots/crm/02-pipeline.png](screenshots/crm/02-pipeline.png) | `/crm/pipeline` | Sales Manager |
| [screenshots/crm/03-deal-detail.png](screenshots/crm/03-deal-detail.png) | `/crm/pipeline then opened /crm/pipeline/{id}` | Sales Manager |
| [screenshots/crm/04-leads.png](screenshots/crm/04-leads.png) | `/crm/leads` | Sales Manager |
| [screenshots/crm/05-inbound-queue.png](screenshots/crm/05-inbound-queue.png) | `/crm/inbound` | Sales Manager |
| [screenshots/crm/06-forecast.png](screenshots/crm/06-forecast.png) | `/crm/forecast` | Sales Manager |
| [screenshots/crm/07-presales.png](screenshots/crm/07-presales.png) | `/crm/presales` | Sales Manager |
| [screenshots/crm/08-proposals.png](screenshots/crm/08-proposals.png) | `/crm/proposals` | Sales Manager |
| [screenshots/crm/09-account-health.png](screenshots/crm/09-account-health.png) | `/crm/health` | Sales Manager |

## Marketing (extra)

| File | Screen | Signed in as |
|---|---|---|
| [screenshots/marketing/01-campaigns.png](screenshots/marketing/01-campaigns.png) | `/crm/campaigns` | Sales Manager |
| [screenshots/marketing/02-campaign-detail.png](screenshots/marketing/02-campaign-detail.png) | `/crm/campaigns then opened /crm/campaigns/{id}` | Sales Manager |
| [screenshots/marketing/03-audiences.png](screenshots/marketing/03-audiences.png) | `/crm/audiences` | Sales Manager |
| [screenshots/marketing/04-templates.png](screenshots/marketing/04-templates.png) | `/crm/templates` | Sales Manager |
| [screenshots/marketing/05-sequences.png](screenshots/marketing/05-sequences.png) | `/crm/sequences` | Sales Manager |
| [screenshots/marketing/06-prospect-database.png](screenshots/marketing/06-prospect-database.png) | `/crm/companies` | Sales Manager |

## Projects and resources (extra)

| File | Screen | Signed in as |
|---|---|---|
| [screenshots/projects/01-projects.png](screenshots/projects/01-projects.png) | `/projects` | Delivery & Project Manager |
| [screenshots/projects/02-project-workspace.png](screenshots/projects/02-project-workspace.png) | `/projects then opened /projects/{id}` | Delivery & Project Manager |
| [screenshots/projects/03-portfolio.png](screenshots/projects/03-portfolio.png) | `/projects/portfolio` | Delivery & Project Manager |
| [screenshots/projects/04-resource-utilization.png](screenshots/projects/04-resource-utilization.png) | `/resources/utilization` | Delivery & Project Manager |

## 11. Invoice management

| File | Screen | Signed in as |
|---|---|---|
| [screenshots/invoicing/01-invoice-inbox.png](screenshots/invoicing/01-invoice-inbox.png) | `/invoicing` | Finance Manager |
| [screenshots/invoicing/02-invoices.png](screenshots/invoicing/02-invoices.png) | `/invoicing/invoices` | Finance Manager |
| [screenshots/invoicing/03-invoice-detail.png](screenshots/invoicing/03-invoice-detail.png) | `/invoicing/invoices then opened /invoicing/invoices/{id}` | Finance Manager |
| [screenshots/invoicing/04-billing-queue.png](screenshots/invoicing/04-billing-queue.png) | `/invoicing/queue` | Finance Manager |

## 12. Finance dashboard

| File | Screen | Signed in as |
|---|---|---|
| [screenshots/finance/01-project-financials.png](screenshots/finance/01-project-financials.png) | `/projects/financials` | Finance Manager |
| [screenshots/finance/02-payroll-overview.png](screenshots/finance/02-payroll-overview.png) | `/payroll` | Finance Manager |
| [screenshots/finance/03-payroll-runs.png](screenshots/finance/03-payroll-runs.png) | `/payroll/runs` | Finance Manager |
| [screenshots/finance/04-expenses.png](screenshots/finance/04-expenses.png) | `/expenses` | Finance Manager |

## Company assets (closest to 8. Inventory)

| File | Screen | Signed in as |
|---|---|---|
| [screenshots/assets/01-it-assets.png](screenshots/assets/01-it-assets.png) | `/assets/it` | IT & Asset Administrator |

## Recruitment (extra)

| File | Screen | Signed in as |
|---|---|---|
| [screenshots/recruitment/01-requirements.png](screenshots/recruitment/01-requirements.png) | `/recruitment/requirements` | Recruiter |
| [screenshots/recruitment/02-candidates.png](screenshots/recruitment/02-candidates.png) | `/recruitment/candidates` | Recruiter |

## 13. Reports & analytics

| File | Screen | Signed in as |
|---|---|---|
| [screenshots/reports/01-analytics-home.png](screenshots/reports/01-analytics-home.png) | `/analytics` | Demo Administrator |
| [screenshots/reports/02-people-analytics.png](screenshots/reports/02-people-analytics.png) | `/analytics/people` | Demo Administrator |
| [screenshots/reports/03-payroll-analytics.png](screenshots/reports/03-payroll-analytics.png) | `/analytics/payroll` | Demo Administrator |
| [screenshots/reports/04-recruitment-analytics.png](screenshots/reports/04-recruitment-analytics.png) | `/recruitment/analytics` | Recruiter |

## 14. User & role management

| File | Screen | Signed in as |
|---|---|---|
| [screenshots/users-roles/01-users.png](screenshots/users-roles/01-users.png) | `/admin/users` | Demo Administrator |
| [screenshots/users-roles/02-roles.png](screenshots/users-roles/02-roles.png) | `/admin/roles` | Demo Administrator |
| [screenshots/users-roles/03-audit-log.png](screenshots/users-roles/03-audit-log.png) | `/admin/audit` | Demo Administrator |

## Employee self-service (extra)

| File | Screen | Signed in as |
|---|---|---|
| [screenshots/self-service/01-my-profile.png](screenshots/self-service/01-my-profile.png) | `/me/profile` | Employee |
| [screenshots/self-service/02-my-leave.png](screenshots/self-service/02-my-leave.png) | `/me/leave` | Employee |

## Not captured, and why

| Brief item | Reason |
|---|---|
| 6. Vendor management | No vendor module exists in the product |
| 7. Product management | No product catalogue exists in the product |
| 8. Inventory dashboard | No stock or warehouse module exists; the "Inventory" menu is the company asset register, captured under assets |
| 9. Purchase management | No purchasing module exists in the product |
| 15. Tenant management | Lives in the separate platform console (GGGS-ERP-PLATFORM), which is not part of the customer demo |

## Notes on individual screens

- **Sales bookings**: the summary chips show $0 booked because none of the five bookings has been approved yet (three drafts, two pending approval). Switch the currency toggle to INR to see the rupee bookings in the totals column.
- **Campaigns**: the email campaign is a draft, so "Emails sent", "Opened" and "Clicked" are empty; the webinar campaign shows the leads it brought in.
- **Home dashboard**: the Demo Administrator acts as Priya Menon, whose own profile is incomplete, so the "Complete your profile" cards are shown. Sign in as the Executive for a dashboard without them.
- **Project health** shows "Not assessed" until the nightly health job runs on the project (02:45).

## Recapturing

```bash
cd frontend
node tools/demo/capture-screenshots.mjs                       # all, against http://localhost:4200
node tools/demo/capture-screenshots.mjs --only=crm,marketing  # some modules; the manifest keeps the rest
```
