# Module inventory: Nuts and Bolts

What the application contains today, taken from the code (the navigation manifest
`frontend/libs/core/layout/src/lib/navigation.ts`, the 40 backend modules in
`backend/Host/Gggs.Composition/ModuleCatalog.cs`, and the demo seed). Every menu entry listed here
has a built screen; the manifest holds no "planned" entries.

**What the product is:** a multi-tenant CRM, HRMS, payroll, project delivery and billing platform for IT
services and consulting companies, built for India first (statutory payroll, GST-ready invoicing
exports). It is **not** a manufacturing or distribution ERP; see "Not in the product" below.

## Status key

| Status | Meaning |
|---|---|
| Built | Screens, API, permissions and audit exist, and the demo organisation has data for them |
| Built, light demo data | Works, but the demo shows only a few records |
| Built, no demo data | Works, but the demo seed does not fill it yet (screens show their empty state) |
| Not in the product | No entity, API or screen exists; never present it as available |

## Modules

| Area | Menu | What it does | Demo status |
|---|---|---|---|
| Platform | Settings > Companies … Levels | Companies, business units, cost centres, departments and functions, locations, roles, designations, levels (effective-dated) | Built |
| Identity and access | Settings > Users, Roles, Access overview, Audit log; Studio > Single sign-on, Password policy, API keys | Accounts, roles of permissions with data scopes, browser sessions, SSO (OpenID Connect), audit log with old/new values | Built |
| Core HR | HR Portal > Directory, Org chart, Org structure; Employee 360 | Hire, profile, assignments, transfers and promotions, family, encrypted statutory and bank details, documents, history, CSV import | Built |
| Time | HR Portal > Attendance, Leave requests; My Time & Leave; Settings > Shifts, Leave types, policies, holidays | Shifts and rosters, web and device punches, regularization, leave policies on a ledger with accrual | Built (30 days of attendance in the demo) |
| Self-service | My Profile, My Time & Leave, My Pay & Benefits, My Appraisal, My Growth, My Workplace | Everything an employee does for themselves | Built |
| Approvals | Approvals | One inbox for every workflow (leave, expenses, offers, payroll, billing, bookings …) | Built |
| Payroll | Finance & Accounts > Payroll overview, runs, salaries, inputs, payslips, tax declarations | Indian payroll: EPF, ESI, PT, TDS (both regimes), runs approved and finalized into payslips, bank file, statutory returns, Form 16 Part B | Built |
| Compensation and benefits | Finance & Accounts > Salary revisions, Variable pay, Equity; My benefits | Bands, review cycles, revisions into payroll, variable pay, equity vesting, benefit plans | Built, light demo data |
| Loans | Finance & Accounts > Loans; My loans | Employee loans and salary advances recovered through payroll | Built |
| Expenses and travel | Finance & Accounts > Expenses; My expenses | Claims checked against category policy, approved and reimbursed through payroll; travel with advances | Built |
| Compliance | Finance & Accounts > Compliance overview, Filing calendar, Licences | Versioned statutory rules, filing calendar with reminders, registrations watched for expiry | Built |
| CRM | CRM > Sales home, Forecast, Inbound queue, Leads, Pipeline, Deal feed, Presales, Proposals, Handovers, Account health; settings for pipeline stages, lead scoring and connections | Leads scored by rules, an inbound queue, a deal pipeline board with stage probabilities, forecast, presales requests, estimates and proposals with approval, handover to delivery, account health | Built (10 deals across every stage, 8 leads, presales, an estimate and a proposal) |
| Marketing | Marketing > Campaigns, Audiences, Templates, Sequences, Prospect database, Duplicates, Settings, Suppression list | Email campaigns (list, message, schedule, review) with opens and clicks, webinar and event campaigns with their leads, audiences from CRM filters or a file, templates, follow-up sequences (email, call, LinkedIn), prospect companies and contacts, duplicate detection, permanent unsubscribes | Built (3 campaigns, 2 audiences, 2 sequences, 11 companies); campaign email sending was still being finished when the demo was captured |
| Sales | Sales > Booked sales, Add booking, Approvals, Billing milestones, Form fields | Deal bookings (customer, engagement model, value, milestones, rates) approved into delivery | Built, no demo data |
| Customers | Customers > Customers, Projects, Partners, Contacts, Contracts, Lists | Customer master with contacts; MSAs, SOWs and POs with approval-gated activation and renewal reminders | Built |
| Projects | Projects > Project Dashboard, Milestones, Portfolio, Service levels, Documents, Check-in Review, Resource Performance | Projects by engagement model, team, phases, tasks and board, sprints, milestones, RAID, change requests, SLAs, health | Built |
| Resources | Resources > directory, requests, allocation calendar, capacity, bench, utilization, transfers | Allocation with over-allocation flags, matching, bench, utilization from planned effort | Built |
| Invoicing | Invoicing > Invoice Inbox, Billing approvals, Billing queue, Invoices, Monthly billing | Billing raised from project work, approved, invoiced, sent, paid, credited; Tally and CSV export | Built |
| Project financials | Finance & Accounts > Financials; Projects > Portfolio | Budget, costs, revenue by billing type, margin and forecast per project | Built |
| Recruitment | Recruitment > Manpower requests, Requirements, Candidates, Interviews, Offers, Referrals, analytics | Requisition to offer, pipeline, scorecards, background checks, referrals, agencies | Built |
| Onboarding | HR Portal > Onboarding; My onboarding | Checklists by role, tasks for HR, IT, admin, manager and buddy | Built |
| Performance and talent | Appraisal Admin; My Appraisal; Career | Goals (OKR/KPI), review cycles with 360 and calibration, improvement plans, promotions, succession, 9-box | Built |
| Learning | Learning & Development | Courses, paths, mandatory assignments, certificates that lapse | Built |
| Engagement and rewards | HR Portal > Engagement; Star Reward | Surveys with eNPS, recognition, points wallet, catalogue and budgets | Built |
| Helpdesk | Helpdesk | Tickets with SLAs by priority, knowledge base | Built |
| Assets ("Inventory" menu) | Inventory > IT equipment, Admin inventory, Locations, Documents | Company asset register (laptops, furniture, supplies): stock, assignment, repair, retirement, requests | Built |
| Exits | Exits | Resignation, clearance, offboarding, full and final settlement through payroll, disciplinary, absconding, retrenchment, attrition analytics, alumni | Built |
| Analytics | Analytics; module dashboards | Executive, people, workforce, time, projects, resources, payroll, hiring, talent and experience dashboards; digests | Built |
| Studio | Studio | Email senders and templates, SMS and WhatsApp, connectors, automations, work accounts, workflows | Built (the demo administrator can view, not change) |
| AI assistants | AI Assistant | Nine assistants on the Anthropic API; data changes are proposals a person approves | Built; switched off unless an API key is configured |
| Help | Help & Wiki | Product help articles and help assistant | Built |
| Tenant management | Platform console (separate application, repository GGGS-ERP-PLATFORM) | Organisations, plans, subscriptions, platform staff | Built, but outside this application and not part of the customer demo |

## Not in the product

These were asked for in the demo brief but do not exist anywhere in the code (no entity, API or
screen). Do not show or describe them as available.

| Asked for | Closest real feature |
|---|---|
| Vendors / suppliers | Free-text vendor on project costs and assets only |
| Products and product catalogue | None (the Sales booking "offerings" are service lines) |
| Warehouses, stock levels, stock movements, low-stock alerts, inventory valuation | The "Inventory" menu is the company asset register, not trading stock |
| Purchase orders, goods receipts, purchase invoices, vendor payments | Customer POs can be recorded as a contract type |
| Sales orders, product quotations | CRM estimates and proposals (for services), sales bookings (a won deal) and customer contracts (MSA, SOW, PO) |
| Chart of accounts, journal entries, general ledger | Payroll and invoice journals exported to Tally or CSV |
| Accounts payable | None |
| Accounts receivable | Invoice status (sent, overdue, paid) and collections in Invoicing |
| Profit and loss, balance sheet | Project margin and portfolio financials only |
| Manufacturing (BOM, work orders, production) | None |
