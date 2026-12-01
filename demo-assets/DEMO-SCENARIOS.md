# Guided demo scenarios

Five walkthroughs adapted from the demo brief to what the product actually does. Each step names the
persona to sign in as (see DEMO-CREDENTIALS.md) and the screen to open. The **Checked** column says how
each step was verified against the running application:

- **Live**: performed through the application's API as that persona on the demo organisation, with
  the result checked (see "How the scenarios were checked" at the end).
- **Seeded**: the demo data was created by running this same step through the application's own
  service (for example, billing raised, approved, invoiced and paid by the billing service).
- **Screen**: the screen was opened as that persona and captured with demo data on it.

Steps from the brief that the product cannot do are listed at the end of each scenario and must not
be shown.

## Scenario 1: Sales to cash (the brief's "Sales management")

Story: a deal is won, delivered as a project, billed at a milestone and paid.

| # | Step | Persona | Where | Checked |
|---|---|---|---|---|
| 0a | Show where deals come from: campaigns and the leads they brought in | Sales Manager | Marketing > Campaigns | Seeded (CRM service), Screen |
| 0b | Work the pipeline: drag a deal between stages, open it, see presales, estimate and proposal | Sales Manager | CRM > Pipeline, open "Loan origination portal" | Seeded (CRM service), Screen |
| 1 | Review the customer and its contacts | Sales Manager | Customers > Customers, open Northwind Retail | Screen |
| 2 | Record a won deal as a sales booking (customer, engagement model, value, milestones or rate card) | Sales Manager | Sales > Add booking | Seeded (five bookings saved through the booking service) |
| 3 | See bookings waiting for approval | Billing approver (Finance Manager) or Demo Administrator | Sales > Approvals | Seeded (two submitted) |
| 4 | Follow the delivery project: team, milestones, health | Delivery & Project Manager | Projects > Project Dashboard, open a project | Screen |
| 5 | Raise billing for a milestone the customer accepted | Delivery & Project Manager | Projects > Project Milestones, or Invoicing > Billing queue | Live: raised on Brightwave "Core system integration" as Vikram Shah |
| 6 | Approve the billing | Finance Manager | Invoicing > Billing approvals | Live: approved as Kavita Sharma |
| 7 | Create the invoice (GST at 18%) and send it to the customer | Finance Manager | Invoicing > Billing queue, then the invoice | Live: invoice BRI/2611/0001, ₹18,00,000 + 18% GST = ₹21,24,000, sent |
| 8 | Record the customer's payment | Finance Manager | Invoicing > Invoices, open the invoice, Payments | Live: NEFT payment recorded; status Paid, outstanding ₹0 |
| 9 | See revenue, margin and overdue invoices | Finance Manager or Executive | Finance & Accounts > Financials; Projects > Portfolio; Invoicing > Invoice Inbox | Screen |

Not available, do not show: sales orders or a product price list. Service quotes are CRM estimates and
proposals; the booking is the won deal.

## Scenario 2: Spend and approvals (replaces "Purchase management")

The product has no vendors, purchase orders or goods receipts. The nearest real flow is employee
spend: expense claims and travel, approved and reimbursed through payroll.

| # | Step | Persona | Where | Checked |
|---|---|---|---|---|
| 1 | Show claims in every state: paid, approved, pending, draft | Finance Manager | Finance & Accounts > Expenses | Seeded, Screen |
| 2 | Show a trip with an advance paid | Finance Manager | Finance & Accounts > Expenses, Travel | Seeded |
| 3 | Show the approval route for claims: reporting manager, then finance | Demo Administrator | Studio > Workflows | Seeded (demo set-up) |
| 4 | Show reimbursement in payroll inputs | Finance Manager | Finance & Accounts > Inputs | Screen |

Not available, do not show: vendor master, purchase orders, goods receipt, purchase invoices, vendor
payments.

## Scenario 3: Company assets (replaces "Inventory management")

The "Inventory" menu is the company's own asset register (laptops, furniture, supplies), not trading
stock.

| # | Step | Persona | Where | Checked |
|---|---|---|---|---|
| 1 | View IT equipment: in stock, assigned, in repair | IT & Asset Administrator | Inventory > IT equipment | Seeded, Screen |
| 2 | Open an asset and its history | IT & Asset Administrator | Inventory > IT equipment, open an asset | Screen |
| 3 | Review a pending asset request | IT & Asset Administrator | Inventory > IT equipment, Requests | Seeded |
| 4 | See where assets are | IT & Asset Administrator | Inventory > Locations | Screen |

Not available, do not show: warehouses, stock transfers, stock adjustments, low-stock alerts,
inventory valuation.

## Scenario 4: HR management

| # | Step | Persona | Where | Checked |
|---|---|---|---|---|
| 1 | Browse the directory and org chart (47 people, 5 offices) | HR Manager | HR Portal > Directory, Org chart | Screen |
| 2 | Hire an employee into a department, with manager and location | HR Manager | HR Portal > Directory, Hire employee | Seeded (40 hires through the employee service) |
| 3 | Open Employee 360 | HR Manager | Directory, open a person | Screen |
| 4 | Review attendance for the last 30 days | HR Manager | HR Portal > Attendance | Seeded (punches judged by the attendance service), Screen |
| 5 | Apply for leave | Employee | My Time & Leave > My leave | Live: one day of earned leave applied as Meera Iyer; status Pending |
| 6 | Approve the leave | Delivery & Project Manager (the employee's manager) | Approvals | Live: the task reached Vikram Shah's approvals; approved; request Approved |
| 7 | HR reports | HR Manager or Demo Administrator | Analytics > People; Exits > Attrition | Screen |

Also worth showing: onboarding (HR Portal > Onboarding), payroll (Finance & Accounts > Payroll runs),
recruitment (Recruitment > Requirements and Candidates), and exits (Exits > Separations).

## Scenario 5: Finance and payroll (replaces "Finance & accounting")

The product does not keep a general ledger. Its finance story is payroll, project finance and
receivables on invoices, exported to the accounting system (Tally or CSV).

| # | Step | Persona | Where | Checked |
|---|---|---|---|---|
| 1 | Last month's payroll: calculated, approved, finalized, paid; payslips | Finance Manager | Finance & Accounts > Payroll runs | Seeded (run lifecycle through the payroll service) |
| 2 | This month's run, calculated and waiting | Finance Manager | Finance & Accounts > Payroll runs | Seeded |
| 3 | Statutory set-up: EPF, ESI, PT, TDS rules and the filing calendar | Finance Manager | Finance & Accounts > Compliance overview, Filing calendar | Screen |
| 4 | Receivables: invoices sent, overdue and paid | Finance Manager | Invoicing > Invoices | Seeded, Screen |
| 5 | Project profitability | Finance Manager | Finance & Accounts > Financials | Screen |
| 6 | Export to the accounting system | Demo Administrator | Settings > Integrations: Tally journal connection (view) | Seeded |

Not available, do not show: chart of accounts, journal entries, accounts payable, balance sheet, profit
and loss statement.

## How the scenarios were checked

On 2026-11-28, against the demo organisation and an API built from this change:

- **Live** steps were run through the application's API (the same calls the screens make), signed in
  as each persona with its own account. Every call was checked for success and the end state was read
  back: the leave request ended **Approved** after the manager's decision, and the invoice ended
  **Paid** with nothing outstanding.
- **Seeded** steps were performed by the demo seed through the module's own service (for example
   the billing service's raise, approve, invoice and send; the payroll run service's create, calculate,
  submit, finalize and mark paid; the employee service's hire). The service applies the same rules as
  the screens.
- **Screen** steps were opened in the browser as that persona and captured; each page loaded with no
  console errors and no failed API calls (screenshots/manifest.json).

The live checks left their results in the demo: one approved leave for Meera Iyer in December, and
invoice BRI/2611/0001 paid. Reset the demo before a customer session to start clean.

Leave approval needs an approval workflow. A new organisation has none, so leave is approved at once.
The demo seed sets up leave, attendance correction, travel and expense workflows, as an administrator
would under Studio > Workflows.
