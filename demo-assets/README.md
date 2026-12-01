# Nuts and Bolts: live demo environment

A dedicated demonstration organisation inside the real application, filled with a believable Indian IT
services company. It runs on the same code, database and security as every customer organisation;
nothing here is a mock-up.

| | |
|---|---|
| Organisation | **Demo Technologies Pvt. Ltd.** (code `demo001`) |
| Industry | IT services and consulting (see "Why IT services" below) |
| Country, currency, time zone | India, INR (customers also bill in USD), Asia/Kolkata |
| Financial year | April to March (Indian payroll and statutory rules) |
| Plan | Enterprise (every module switched on) |
| People | 47 current employees in 5 offices (Bengaluru HQ, Pune, Hyderabad, Gurugram, remote) plus 5 leavers |
| Sales and marketing | 10 CRM deals across every stage, 8 leads, presales, an estimate and a proposal, 3 campaigns, 5 sales bookings |

Every screen of the demo organisation shows a **DEMO ENVIRONMENT** pill in the top bar and a note
above the page, and its own logo beside the organisation name.

## Contents

| File | What it holds |
|---|---|
| [DEMO-CREDENTIALS.md](DEMO-CREDENTIALS.md) | The persona accounts and what each is for (no passwords) |
| [DEMO-SCENARIOS.md](DEMO-SCENARIOS.md) | Guided walkthroughs, each step checked against the running app |
| [MODULE-INVENTORY.md](MODULE-INVENTORY.md) | Every module, its demo status, and what the product does not do |
| [SCREENSHOT-INVENTORY.md](SCREENSHOT-INVENTORY.md) | The screenshots in `screenshots/`, by module, with how each was taken |
| [SECURITY-VERIFICATION.md](SECURITY-VERIFICATION.md) | Tenant isolation and safety checks run against the demo, with results |

## Why IT services

The product is a CRM, HRMS, payroll, project delivery and billing platform. It has no inventory, purchasing,
manufacturing or general ledger (see MODULE-INVENTORY.md). The brief's "Demo Manufacturing" company
would have left those screens empty or required faking them, so the demo company is an IT services firm,
where every module the product has tells a natural story.

## Accessing the demo (this workstation)

The demo runs on the local development stack. Start it as in
[docs/runbooks/local-dev-login.md](../docs/runbooks/local-dev-login.md) (SQL Server, the API on :5100,
the worker, and `npx nx serve hrms-web` on :4200), then open:

```
http://localhost:4200/sign-in
Organisation code: demo001
```

Sign in with one of the personas in [DEMO-CREDENTIALS.md](DEMO-CREDENTIALS.md). The passwords are in the
operator's private file `.local/demo/credentials.json`. Use `localhost`, not `127.0.0.1`: the session
cookie is `Secure` and browsers allow it over plain HTTP only on `localhost`.

## Creating the demo organisation

The demo is built by the development seed tool, through the application's own services (provisioning,
hiring, payroll runs, billing, approvals), so its data obeys the same rules as data a customer enters.

```bash
# From the repository root. Build outside the repo folder if the pinned SDK in global.json is missing
# (see docs/runbooks/local-dev-login.md).
dotnet run --project tools/DevSeed -- --demo
```

- The first run creates `.local/demo/credentials.json` with random passwords (git-ignored).
- Besides the data it sets up approval workflows (leave, attendance corrections and travel to the
  reporting manager; expense claims to the manager and then finance), the persona accounts and roles,
  and the DEMO ENVIRONMENT banner and logo.
- Re-running is safe: each step checks what is already there and adds only what is missing.
- `--demo` refuses any organisation code that does not start with `demo`, and never touches `gggs`.
- The default development run (`dotnet run --project tools/DevSeed`, organisation `gggs`) is unchanged.

## Resetting the demo

After a demo session, put everything back to the starting state:

```bash
dotnet run --project tools/DevSeed -- --demo --reset
```

The reset:

1. Refuses unless the organisation code starts with `demo` **and** the organisation carries the
   operator-only demo flag (`platform/demo` setting). The settings API refuses that flag for every
   organisation, so no customer organisation can ever carry it.
2. Confirms the database connection is in the demo organisation's row-level-security context. The
   seed connects as the database owner login, which bypasses row-level security by design, so this
   check and the explicit tenant id in every statement are what keep the reset inside the demo.
3. Deletes that organisation's rows only: every statement names its tenant id, in whatever order the
   foreign keys allow. It then deletes its stored files from `.local/files`.
4. Builds the demo again from scratch, with the same passwords from the credentials file.

The organisation record itself, its plan and subscription stay in the platform database (organisation
codes are never reused). Ask anyone signed in to the demo to sign in again after a reset: their old
accounts no longer exist. Restart the API afterwards, or wait 30 minutes, so cached look-up lists are
reloaded.

To change a password, edit `.local/demo/credentials.json` and reset.

## Screenshots

```bash
cd frontend
node tools/demo/capture-screenshots.mjs                  # all modules, against http://localhost:4200
node tools/demo/capture-screenshots.mjs --only=sales     # one module
node tools/demo/capture-screenshots.mjs --base=http://localhost:4201
```

It signs in as the personas, captures each page at 1440x900 with 2x pixel density into
`demo-assets/screenshots/<module>/`, and writes `screenshots/manifest.json` with each page's console
errors, failed API calls and empty states.

## Safety

- **Separate data:** the demo is its own organisation. Row-level security, query filters and the
  tenant interceptor keep it apart from every other organisation (see SECURITY-VERIFICATION.md).
- **Fictional data only:** names are invented, every address is on the reserved `.example` domain, and
  PAN, UAN and bank numbers are sequential placeholders, stored encrypted like real ones.
- **No security switched off:** demo accounts use the normal password policy, lockout, sign-in rate
  limit (20 attempts a minute per address), session expiry (30 minutes idle, 12 hours absolute) and
  audit log.
- **Restricted administrator:** the customer-facing administrator cannot change users, roles, settings,
  single sign-on or integrations (DEMO-CREDENTIALS.md).
- **No secrets in the browser:** the web app never holds a token; passwords live only in the operator's
  git-ignored file.

## Known limitations

- **Local only for now.** The demo runs on this workstation. A hosted demo needs a deployment of the
  API, worker and web app; the seed and reset work the same way there (set `GGGS_APP_DB` and
  `GGGS_PLATFORM_DB`).
- **Not in the product:** vendors, products, warehouses and stock, purchase orders, product quotations and
  sales orders, chart of accounts, journals, payables, receivables ledgers, P&L and balance sheet. See
  MODULE-INVENTORY.md for the closest real features.
- **AI assistants** are listed but switched off unless an Anthropic API key is configured.
- **CRM demo data** comes from `tools/DevSeed/CrmDemo.cs`, which seeds one lead with a `gmail.com` address.
  In `demo001` that lead was changed to `sam@pixelstudio.example`; the original address stays on the
  suppression list (unsubscribes are permanent), so nothing is ever sent to it. Change it in the seed
  before the next reset.
- **Campaign email sending** was still being finished when these screens were captured; the demo email
  campaign is a draft.
- **Tenant management** lives in the separate platform console (repository GGGS-ERP-PLATFORM), not in
  this application; it is not part of the customer demo.
- **Emails** are written to the worker's console in local development, not sent.
- Some modules have light demo data (a handful of records): compensation cycles, benefits, learning
  paths and succession. Sales bookings are drafts and submissions only: approving one is not seeded.
- Dates in the demo are relative to when it was seeded, except some history fixed in 2026 (the leavers
  and the billing months). Reset the demo before a session so "this month" figures are current.
