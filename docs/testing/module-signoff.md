# Module sign-off checklist

We test the app one module at a time, starting with **HR Portal**. When a screen looks good and works, mark it **Looks good**. When every screen in a module is Looks good, the module is signed off.

The modules and screens follow the left menu of the HR app (`frontend/libs/core/layout/src/lib/navigation.ts`). Log in as the tenant admin (`gggs` / `admin@gggs.example`) unless a row says otherwise. "My …" screens need a login that is linked to an employee.

## How to mark a screen

| Status | Meaning |
|---|---|
| Not tested | Nobody has gone through it yet |
| In progress | Being tested now, or fixes are being made |
| Needs fixes | Tested; something is wrong (write what in Notes) |
| Looks good | Tested and confirmed: it works and looks right |

Fill in **Tested on** (date) and, under **Notes**, anything found or fixed. A module signed off "tested manually" was clicked through by hand in the browser, on top of the automated tests.

## Summary

| # | Module | Screens | Status | Signed off on |
|---|---|---|---|---|
| 1 | HR Portal | 12 (+ sub-screens) | Looks good | 2026-11-18 (tested manually, re-checked 2026-11-20) |
| 2 | Settings | 37 | Not tested | |
| 3 | Dashboard and Approvals | 2 | Not tested | |
| 4 | My Profile & Documents | 5 | Not tested | |
| 5 | My Time & Leave | 3 | Not tested | |
| 6 | My Pay & Benefits | 6 | Not tested | |
| 7 | My Appraisal | 3 | Not tested | |
| 8 | My Growth | 2 | Not tested | |
| 9 | Star Reward | 2 | Not tested | |
| 10 | My Workplace | 5 | Not tested | |
| 11 | My Team | 3 | Not tested | |
| 12 | Appraisal Admin | 5 | Not tested | |
| 13 | Learning & Development | 5 | Not tested | |
| 14 | Recruitment | 7 | Looks good | 2026-11-20 (tested manually) |
| 15 | Finance & Accounts | 16 | Not tested | |
| 16 | General Administration | 2 | Not tested | |
| 17 | Exits | 7 | Not tested | |
| 18 | Clients | 3 | Not tested | |
| 19 | Projects | 8 | Not tested | |
| 20 | Resources | 7 | Not tested | |
| 21 | Analytics, Calendar and AI Assistant | 3 | Not tested | |
| 22 | Studio | 13 | Not tested | |
| 23 | Helpdesk | 5 | Looks good | 2026-11-20 (tested manually) |
| 24 | Sales | 5 (+ currency rates) | Looks good | 2026-11-23 (browser walkthrough) |
| 25 | Invoicing | 5 (+ invoice and editor) | Not tested | |

---

## 1. HR Portal

Menu: **HR Portal**. Signed off on 2026-11-18, tested manually; re-checked 2026-11-20.

| # | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|
| 1.1 | Directory | `/employees` | Looks good | 2026-11-18 | |
| 1.1a | → Employee 360 (open a person) | `/employees/{id}` | Looks good | 2026-11-18 | Fact cards made compact (option C); tab row now scrolls with arrows and the mouse wheel |
| 1.1b | → Employee 360 tabs: Overview, Employment, Organization, Personal, Family & emergency, Education, Experience, Statutory & bank, History | `/employees/{id}` | Looks good | 2026-11-18 | |
| 1.1c | → Employee 360 module tabs: Onboarding, Attendance, Leave, Projects, Allocation, Skills, Payroll, Compensation, Benefits, Performance, Goals, Learning, Career, Rewards, Documents, Assets, Expenses, Loans, Helpdesk, Accounts | `/employees/{id}` | Looks good | 2026-11-18 | Leave tab shows where the policy comes from (cost center or engagement type) |
| 1.1d | → Hire employee | `/employees/new` | Looks good | 2026-11-18 | |
| 1.1e | → Hire drafts | `/employees/drafts` | Looks good | 2026-11-18 | |
| 1.2 | Org chart | `/employees/org-chart` | Looks good | 2026-11-18 | |
| 1.3 | Org structure | `/org/structure` | Looks good | 2026-11-18 | Department → function → role → level |
| 1.4 | Onboarding | `/onboarding` | Looks good | 2026-11-18 | |
| 1.4a | → Onboarding case (open a joiner) | `/onboarding/cases/{id}` | Looks good | 2026-11-18 | Known gap, accepted for now: the employee cannot upload joining documents; HR uploads them on Employee 360 → Documents |
| 1.5 | Attendance | `/attendance` | Looks good | 2026-11-18 | |
| 1.6 | Leave requests | `/leave/requests` | Looks good | 2026-11-18 | |
| 1.7 | Skills | `/skills` | Looks good | 2026-11-18 | |
| 1.8 | Career paths | `/career` | Looks good | 2026-11-18 | |
| 1.9 | Engagement | `/engagement` | Looks good | 2026-11-18 | |
| 1.10 | Work anniversaries | `/engagement/anniversaries` | Looks good | 2026-11-18 | |
| 1.11 | Birthday wishes | `/engagement/birthdays` | Looks good | 2026-11-18 | |
| 1.12 | Policies | `/policies` | Looks good | 2026-11-18 | |

## 2. Settings

Menu: **Settings** (the cog), or the Settings link at the end of a module's tab row. Grouped as the cards on the Settings page.

| # | Card | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|---|
| 2.1 | Organization | Companies | `/org/companies` | Not tested | | |
| 2.2 | Organization | Cost centers | `/org/cost-centers` | Not tested | | |
| 2.3 | Organization | Business units | `/org/business-units` | Not tested | | |
| 2.4 | Organization | Departments & functions | `/org/departments` | Not tested | | |
| 2.5 | Organization | Locations | `/org/locations` | Not tested | | |
| 2.6 | Organization | Roles | `/org/roles` | Not tested | | |
| 2.7 | Organization | Designations | `/org/designations` | Not tested | | |
| 2.8 | Organization | Levels | `/org/levels` | Not tested | | |
| 2.9 | Time & attendance | Shifts & rosters | `/attendance/shifts` | Not tested | | |
| 2.10 | Time & attendance | Leave types | `/leave/types` | Not tested | | |
| 2.11 | Time & attendance | Leave policies | `/leave/policies` | Not tested | | |
| 2.12 | Time & attendance | Leave policy assignment | `/leave/policy-assignment` | In progress | 2026-11-18 | Cost centers tab added: everyone policy plus per-engagement-type policy, falling back to the organisation default |
| 2.13 | Time & attendance | Holidays | `/leave/holidays` | Not tested | | |
| 2.14 | Projects | Check-in settings | `/projects/activity-tracking` | Not tested | | Replaces timesheet settings (timesheets removed 2026-11-28) |
| 2.15 | Payroll & finance | Payroll settings | `/payroll/settings` | Not tested | | |
| 2.16 | Payroll & finance | Salary structures | `/payroll/structures` | Not tested | | |
| 2.17 | Payroll & finance | Salary bands | `/compensation/bands` | Not tested | | |
| 2.18 | Payroll & finance | Loan types | `/loans/types` | Not tested | | |
| 2.19 | Payroll & finance | Statutory rules | `/compliance/rules` | Not tested | | |
| 2.20 | Hiring | Recruitment settings | `/recruitment/settings` | Not tested | | |
| 2.21 | Joiners & leavers | Onboarding checklists | `/onboarding/templates` | Not tested | | |
| 2.22 | Joiners & leavers | Separation policy | `/separation/policy` | Not tested | | |
| 2.23 | Joiners & leavers | Offboarding checklists | `/separation/offboarding-checklists` | Not tested | | |
| 2.24 | Joiners & leavers | Exit survey | `/separation/exit-survey` | Not tested | | |
| 2.25 | Projects | Project settings | `/projects/settings` | Not tested | | |
| 2.26 | Lookups | Master data | `/admin/master-data` | Not tested | | |
| 2.27 | Access & security | Users | `/admin/users` | Not tested | | |
| 2.28 | Access & security | Roles | `/admin/roles` | Not tested | | |
| 2.29 | Access & security | Access overview | `/admin/access` | Not tested | | |
| 2.30 | Access & security | Audit log | `/admin/audit` | Not tested | | |
| 2.31 | Platform | General settings | `/admin/settings` | Not tested | | |
| 2.32 | Platform | Dashboard banner | `/engagement/banner` | Not tested | | |
| 2.33 | Platform | Imports | `/admin/data/imports` | Not tested | | |
| 2.34 | Platform | Import employees | `/employees/import` | Not tested | | |
| 2.35 | Platform | About Nuts and Bolts | `/admin/about` | Not tested | | |
| 2.36 | Organization | Structure import | `/org/import` | Not tested | | Department / function / role / level from CSV or markdown |
| 2.37 | (search) | Settings search box | `/settings` | Not tested | | |
| 2.38 | Lookups | Helpdesk setup | `/helpdesk/setup` | Looks good | 2026-11-20 | Signed off with the Helpdesk module (section 23) |

## 3. Dashboard and Approvals

| # | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|
| 3.1 | Dashboard | `/dashboard` | Not tested | | |
| 3.2 | Approvals | `/approvals` | Not tested | | |

## 4. My Profile & Documents

| # | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|
| 4.1 | My profile | `/me/profile` | Not tested | | |
| 4.2 | My documents | `/me/documents` | Not tested | | View, download and sign only; no upload |
| 4.3 | My assets | `/me/assets` | Not tested | | |
| 4.4 | My policies | `/me/policies` | Not tested | | |
| 4.5 | My preferences | `/me/preferences` | Not tested | | |

## 5. My Time & Leave

| # | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|
| 5.1 | My attendance | `/me/attendance` | Not tested | | |
| 5.2 | My leave | `/me/leave` | Not tested | | Shows the leave policy and where it comes from |
| 5.3 | My check-ins | `/me/check-ins` | Not tested | | Daily or weekly check-in per project; replaces My timesheet |

## 6. My Pay & Benefits

| # | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|
| 6.1 | My payslips | `/me/payslips` | Not tested | | |
| 6.2 | My tax declaration | `/me/tax-declaration` | Not tested | | |
| 6.3 | My compensation | `/me/compensation` | Not tested | | |
| 6.4 | My benefits | `/me/benefits` | Not tested | | |
| 6.5 | My expenses | `/me/expenses` | Not tested | | |
| 6.6 | My loans | `/me/loans` | Not tested | | |

## 7. My Appraisal

| # | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|
| 7.1 | My goals | `/me/goals` | Not tested | | |
| 7.2 | My reviews | `/me/reviews` | Not tested | | |
| 7.3 | My feedback | `/me/feedback` | Not tested | | |

## 8. My Growth

| # | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|
| 8.1 | My skills | `/me/skills` | Not tested | | |
| 8.2 | My career | `/me/career` | Not tested | | |

## 9. Star Reward

| # | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|
| 9.1 | Wall of Fame (medals of the season, awards by year, cheers, 3D view, unboxing) | `/me/rewards` | Not tested | | Rebuilt 2026-11-28 as the Wall of Fame |
| 9.2 | My trophy cabinet | `/me/rewards/cabinet` | Not tested | | |
| 9.3 | Give a star | `/me/rewards/give` | Not tested | | Manager medals only for own team; peer medals within the monthly allowance |
| 9.4 | Rewards store | `/me/rewards/store` | Not tested | | |
| 9.5 | My points | `/me/rewards/points` | Not tested | | |
| 9.6 | Programme overview | `/rewards` | Not tested | | |
| 9.7 | Reward approvals | `/rewards/approvals` | Not tested | | Decisions are taken in Approvals |
| 9.8 | Redemptions | `/rewards/redemptions` | Not tested | | |
| 9.9 | Catalogue | `/rewards/catalogue` | Not tested | | |
| 9.10 | Medals & awards (medal editor, Annual Day winners) | `/rewards/medals` | Not tested | | |
| 9.11 | Rules & budgets | `/rewards/programme` | Not tested | | |

## 10. My Workplace

| # | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|
| 10.1 | My onboarding | `/me/onboarding` | Not tested | | |
| 10.2 | Jobs & referrals | `/me/jobs` | Not tested | | |
| 10.3 | My interviews | `/me/interviews` | Not tested | | |
| 10.4 | My surveys | `/me/surveys` | Not tested | | |
| 10.5 | My resignation | `/me/separation` | Not tested | | |

## 11. My Team

| # | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|
| 11.1 | Team overview | `/team` | Not tested | | Needs a login that manages people |
| 11.2 | Team attendance | `/team/attendance` | Not tested | | |
| 11.3 | Team leave | `/team/leave` | Not tested | | |

## 12. Appraisal Admin

| # | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|
| 12.1 | Review cycles | `/performance` | Not tested | | |
| 12.2 | Goals | `/goals` | Not tested | | |
| 12.3 | Improvement plans | `/performance/pips` | Not tested | | |
| 12.4 | Promotions | `/career/promotions` | Not tested | | Moved here from HR Portal |
| 12.5 | Succession | `/career/succession` | Not tested | | Moved here from HR Portal |

## 13. Learning & Development

| # | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|
| 13.1 | My learning | `/me/learning` | Not tested | | |
| 13.2 | Learning overview | `/learning` | Not tested | | |
| 13.3 | Courses | `/learning/courses` | Not tested | | |
| 13.4 | Enrollments | `/learning/enrollments` | Not tested | | |
| 13.5 | Certificates | `/learning/certificates` | Not tested | | |

## 14. Recruitment

Menu: **Recruitment**. Signed off on 2026-11-20, tested manually.

| # | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|
| 14.1 | Manpower requests | `/workforce/requests` | Looks good | 2026-11-20 | |
| 14.2 | Requirements | `/recruitment/requirements` | Looks good | 2026-11-20 | Includes the New requirement form. Large pipelines: board shows 5 per stage with "Show all", list view with filters, bulk move and reject. Dropped tab with drop kind and reason, and Reopen |
| 14.3 | Candidates | `/recruitment/candidates` | Looks good | 2026-11-20 | Board and list views; CV autofill on the candidate form |
| 14.4 | Interviews | `/recruitment/interviews` | Looks good | 2026-11-20 | |
| 14.5 | Offers | `/recruitment/offers` | Looks good | 2026-11-20 | Declining an offer asks for a reason; background verification recorded per check |
| 14.6 | Referrals & incentives | `/recruitment/referrals` | Looks good | 2026-11-20 | |
| 14.7 | Recruitment analytics | `/recruitment/analytics` | Looks good | 2026-11-20 | |

## 15. Finance & Accounts

| # | Group | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|---|
| 15.1 | Payroll | Payroll overview | `/payroll` | Not tested | | |
| 15.2 | Payroll | Payroll runs | `/payroll/runs` | Not tested | | |
| 15.3 | Payroll | Salaries | `/payroll/salaries` | Not tested | | |
| 15.4 | Payroll | Inputs | `/payroll/inputs` | Not tested | | |
| 15.5 | Payroll | Loans | `/loans` | Not tested | | |
| 15.6 | Payroll | Payslips | `/payroll/payslips` | Not tested | | |
| 15.7 | Payroll | Tax declarations | `/payroll/declarations` | Not tested | | |
| 15.8 | Compensation | Salary revisions | `/compensation/revisions` | Not tested | | |
| 15.9 | Compensation | Variable pay | `/compensation/variable-pay` | Not tested | | |
| 15.10 | Compensation | Equity | `/compensation/equity` | Not tested | | |
| 15.11 | Expenses | Expenses | `/expenses` | Not tested | | |
| 15.12 | Project finance | Financials | `/projects/financials` | Not tested | | |
| 15.13 | Compliance | Compliance overview | `/compliance` | Not tested | | |
| 15.14 | Compliance | Filing calendar | `/compliance/filings` | Not tested | | |
| 15.15 | Compliance | Licences and certificates | `/compliance/registrations` | Not tested | | |
| 15.16 | Payroll | A full payroll run, start to payslip | `/payroll/runs` | Not tested | | End-to-end flow, not a single screen |

## 16. General Administration

| # | Group | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|---|
| 16.1 | Inventory & assets | Assets | `/assets` | Not tested | | |
| 16.2 | Records | Documents | `/documents` | Not tested | | All employees' documents, letter templates, document types |

## 17. Exits

| # | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|
| 17.1 | Separations | `/separation` | Not tested | | |
| 17.2 | Clearance | `/separation/clearance` | Not tested | | |
| 17.3 | Offboarding | `/separation/offboarding` | Not tested | | |
| 17.4 | Disciplinary | `/separation/disciplinary` | Not tested | | |
| 17.5 | Absconding | `/separation/absconding` | Not tested | | |
| 17.6 | Retrenchment | `/separation/retrenchment` | Not tested | | |
| 17.7 | Attrition | `/separation/analytics` | Not tested | | |

## 18. Clients

| # | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|
| 18.1 | Clients | `/clients` | Not tested | | |
| 18.2 | Contacts | `/clients/contacts` | Not tested | | |
| 18.3 | Contracts | `/contracts` | Not tested | | |

## 19. Projects

| # | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|
| 19.1 | Project Dashboard | `/projects` | Not tested | | |
| 19.2 | Project Milestones | `/projects/milestones` | Not tested | | Raise or resend billing from here |
| 19.3 | → Raise for billing | `/projects/{id}/billing/{milestoneId}` | Not tested | | Time and material: the project manager enters each person's hours |
| 19.4 | Portfolio | `/projects/portfolio` | Not tested | | |
| 19.5 | Service levels | `/projects/service-levels` | Not tested | | |
| 19.6 | Project Documents | `/projects/documents` | Not tested | | |
| 19.7 | Check-in Review | `/projects/check-in-review` | Not tested | | |
| 19.8 | Resource Performance | `/projects/resource-performance` | Not tested | | |

## 20. Resources

| # | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|
| 20.1 | Resource directory | `/resources` | Not tested | | |
| 20.2 | Requests | `/resources/requests` | Not tested | | |
| 20.3 | Allocation calendar | `/resources/calendar` | Not tested | | |
| 20.4 | Capacity & demand | `/resources/capacity` | Not tested | | |
| 20.5 | Bench | `/resources/bench` | Not tested | | |
| 20.6 | Utilization | `/resources/utilization` | Not tested | | |
| 20.7 | Transfers | `/resources/transfers` | Not tested | | |

## 21. Analytics, Calendar and AI Assistant

| # | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|
| 21.1 | Analytics | `/analytics` | Not tested | | |
| 21.2 | Calendar | `/calendar` | Not tested | | |
| 21.3 | AI Assistant | `/ai` | Not tested | | |

## 22. Studio

| # | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|
| 22.1 | Overview | `/studio` | Not tested | | |
| 22.2 | Email senders | `/studio/email-senders` | Not tested | | |
| 22.3 | Email templates | `/admin/notifications` | Not tested | | |
| 22.4 | Email log | `/studio/email-log` | In progress | 2026-11-18 | Log settings (keep 30/60/90 days, failed only), retries, failure alerts, Resend all failed |
| 22.5 | Text messages | `/studio/sending` | Not tested | | |
| 22.6 | Single sign-on | `/admin/identity-providers` | Not tested | | |
| 22.7 | Password policy | `/admin/password-policy` | Not tested | | |
| 22.8 | Connectors | `/studio/connectors` | Not tested | | |
| 22.9 | Work accounts | `/studio/accounts` | Not tested | | |
| 22.10 | Automations | `/studio/automations` | Not tested | | |
| 22.11 | Automation log | `/studio/deliveries` | Not tested | | |
| 22.12 | Workflows | `/admin/workflows` | Not tested | | |
| 22.13 | API keys | `/studio/api-keys` | Not tested | | |

## 23. Helpdesk

Menu: **Helpdesk** (its own app, after My Workplace). Signed off on 2026-11-20, tested manually. Moved out of My Workplace and General Administration; the knowledge base was removed.

| # | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|
| 23.1 | My tickets | `/me/tickets` | Looks good | 2026-11-20 | Waiting for your approval (approve, or decline with a reason), Open and Closed, next step per ticket |
| 23.2 | → Raise ticket (panel from the right) | `/me/tickets/new` | Looks good | 2026-11-20 | Type and Sub type dropdowns, extra fields per sub type, on behalf of someone, project for project-manager approval, attachments, CC, routing note |
| 23.3 | Ticket desk | `/helpdesk` | Looks good | 2026-11-20 | Counts strip; Assigned to me, My teams, Unassigned, Overdue, All; filters by type, sub type, priority and status; SLA per row |
| 23.4 | → Ticket (open a ticket) | `/helpdesk/tickets/{id}`, `/me/tickets/{id}` | Looks good | 2026-11-20 | Resolve, return to requester (clock pauses), take, assign, transfer; approve or decline; conversation with internal notes; attachments and CC; confirm, reopen and rate |
| 23.5 | Helpdesk setup | `/helpdesk/setup` | Looks good | 2026-11-20 | Types and sub types with team, approval, targets and extra fields; resolver teams with round robin, least busy or manual |

## 24. Sales

Walked through in the browser on 2026-11-23 as a sales user (Rohan Das, role Sales Executive: `sales.booking.create` only), the tenant admin (approver) and the project manager (Anita Rao). Covered: a fixed-price booking for a new customer (NN, USD) and a time & material booking for an existing customer (EN, INR), return and resubmit, approval, notifications and a change booking.

| # | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|
| 24.1 | Booked sales | `/sales/bookings` | Looks good | 2026-11-23 | Sales users see only their own bookings; totals in USD and INR at the booking month's rate; model, status and search filters; advanced filters; CSV export |
| 24.2 | Add booking / booking | `/sales/bookings/new`, `/sales/bookings/{id}` | Looks good | 2026-11-23 | Checklist and section ticks; FP shares must total 100%; T&M rate card and generated monthly milestones; MSA required for a new customer; first attachment saves a draft; approved bookings are read-only; change booking prefilled as EE. Fixed: picking an existing customer without a billing company blanked the chosen contract company; a missing contract party was not flagged (now checked on screen and on the server); a reopened draft could show custom fields empty |
| 24.3 | → Review (approver on the booking screen) | `/sales/bookings/{id}` | Looks good | 2026-11-23 | Customer code shown only to the approver and saved; Go to approval opens the panel |
| 24.4 | Approvals | `/sales/approvals` | Looks good | 2026-11-23 | Approve refused without department, PM and DM; return needs a comment; set-up saves; approval created the customer (with code), project PRJ0001, billable milestones and the team; owner, approvers and PM notified. Fixed: misleading "Pick a technology stack first" when the picked stacks have no sub stacks |
| 24.5 | Form fields | `/sales/form-fields` | Looks good | 2026-11-23 | Required custom field enforced on submit; removing it hides it from the form and keeps saved values; restore offered |
| 24.6 | Currency rates | `/finance/currency-rates` | Looks good | 2026-11-23 | Monthly USD→INR rates; empty months carry the latest earlier rate |

## 25. Invoicing

Menu: **Invoicing** (its own menu, after Finance & Accounts). Moved out of Finance & Accounts › Project finance on 2026-11-28; the old `/projects/billing…` and `/projects/invoice…` addresses redirect here.

| # | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|
| 25.1 | Invoice Inbox | `/invoicing` | Not tested | | Every invoice, its status, received and outstanding, in its currency, USD and INR |
| 25.2 | Billing approvals | `/invoicing/approvals` | Not tested | | Approve for billing, return to PM, reject |
| 25.3 | Billing queue | `/invoicing/queue` | Not tested | | Create invoice opens the editor |
| 25.4 | Invoices | `/invoicing/invoices` | Not tested | | |
| 25.4a | → Invoice (send, payments, write-off, dispute) | `/invoicing/invoices/{id}` | Not tested | | |
| 25.4b | → Invoice editor | `/invoicing/invoices/{id}/edit` | Not tested | | Lines, number, PO, tax; Generate invoice makes it final |
| 25.5 | Monthly billing | `/invoicing/monthly` | Not tested | | Retainers, managed services, dedicated teams |

## 26. CRM

Menu: **CRM** (its own menu, before Sales), eight headings. Added on 2026-11-29. Users, roles, approvals and customers are the system's own: CRM permissions (`crm.*`) and their data scope are set on roles; estimate sign-off and discounts above the limit go to Approvals; a won deal opens Add booking filled in, and approving the booking creates the customer and project and links them to the deal.

| # | Screen | URL | Status | Tested on | Notes |
|---|---|---|---|---|---|
| 26.1 | Sales home | `/crm` | Not tested | | Open and weighted pipeline, won this quarter, win rate, my tasks, closing in 30 days, recent activity |
| 26.2 | Forecast | `/crm/forecast` | Not tested | | Won, commit (70%+), best case (50%+) by owner; targets editable with CRM settings |
| 26.3 | Scoreboard | `/crm/scoreboard` | Not tested | | This financial year |
| 26.4 | Prospect database / company | `/crm/companies`, `/crm/companies/{id}` | Not tested | | ERP customers listed and linked; duplicate website refused; contacts, deals, leads, tickets, health |
| 26.5 | Import prospects | `/crm/import` | Not tested | | CSV only; columns matched; check writes nothing; matched by website then name |
| 26.6 | Duplicates | `/crm/duplicates` | Not tested | | Merge moves contacts, leads, deals, activity and tickets |
| 26.7 | Inbound queue | `/crm/inbound` | Not tested | | Claim; assign needs `crm.lead.assign` |
| 26.8 | Leads / lead | `/crm/leads`, `/crm/leads/{id}` | Not tested | | Status path, score lines, signals, sequence, qualify into a deal, disqualify |
| 26.9 | Pipeline / deal | `/crm/pipeline`, `/crm/pipeline/{id}` | Not tested | | Drag between stages; drop on Won and Lost; Own scope sees only own deals; Record the booking |
| 26.10 | Deal feed | `/crm/feed` | Not tested | | |
| 26.11 | Presales requests | `/crm/presales`, `/crm/presales/{id}` | Not tested | | Status path; owner gets a task |
| 26.12 | Estimates | `/crm/estimates`, `/crm/estimates/{id}` | Not tested | | Live totals; submit goes to Approvals; locked once submitted |
| 26.13 | Proposals | `/crm/proposals`, `/crm/proposals/{id}` | Not tested | | Discount over the limit to Approvals; sent, accepted, declined; print or save as PDF |
| 26.14 | Handovers | `/crm/handovers`, `/crm/handovers/{id}` | Not tested | | Booking line ticks on booking approval; accept needs every item and the project |
| 26.15 | Campaigns | `/crm/campaigns`, `/crm/campaigns/{id}` | Not tested | | Funnel, cost per lead, return on spend |
| 26.16 | Audiences | `/crm/audiences` | Not tested | | Live count; suppressed left out |
| 26.17 | Sequences | `/crm/sequences` | Not tested | | Daily job turns due steps into tasks (01:15) |
| 26.18 | Suppression list | `/crm/suppression` | Not tested | | Stops sequences of leads it covers |
| 26.19 | Account health | `/crm/health` | Not tested | | |
| 26.20 | Customer tickets | `/crm/tickets` | Not tested | | SLA clocks; employee tickets stay in Helpdesk |
| 26.21 | Competitors | `/crm/competitors` | Not tested | | |
| 26.22 | Pipeline stages | `/crm/settings/stages` | Not tested | | Reorder, add, remove empty; currency, discount limit, financial year |
| 26.23 | Lead scoring | `/crm/settings/scoring` | Not tested | | |
| 26.24 | Territories | `/crm/settings/territories` | Not tested | | |
| 26.25 | SLA policies | `/crm/settings/sla` | Not tested | | Business hours Mon–Fri 9–18; holidays not taken out yet |
| 26.26 | Connections | `/crm/settings/connections` | Not tested | | Mailbox, telephony, WhatsApp, e-signature, website forms: later phase |
