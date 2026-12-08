# Running Nuts and Bolts locally and signing in

A working stack end to end: SQL Server, the API host, the worker host and the Angular dev server,
for one installation (one customer, [ADR-14](../adr/0014-single-tenant-installations.md)) with a real
administrator account. No RabbitMQ, no Redis and no Docker
are needed (ADR-12: one process serves the API, one runs background work, one database holds
everything).

## What you can use today (M1)

The foundation milestone ships the platform itself, not the business modules:

- signing in and out, and the application shell with the Nuts and Bolts navigation;
- Administration: users (invite, complete the invitation from the link it returns,
  enable/disable/unlock, manage roles), roles (create, grant and revoke permissions), organisation
  settings (a raw module/key/JSON editor), and the audit log (`/admin/audit`, with the old/new
  value diff);
- the OIDC token endpoint (`/connect/token`) for non-browser clients.

Everything else in the navigation is marked planned and stays hidden until its milestone ships
(see [docs/roadmap.md](../roadmap.md)). Core HR (organization, employees) arrives in M2.

## One-time setup

1. A local SQL Server reachable at `Server=localhost` with SQL logins enabled (mixed mode). The test
   suite connects with Windows sign-in (`Integrated Security=True`), because it creates and drops its
   own databases; the apps use SQL logins:

   | Login | Used by | Access |
   |---|---|---|
   | `gggs_admin` | migrations, DevSeed, the platform console server | owner of `peopleos` and `GGGSPlatform_Dev` |
   | `gggs_app` | HR API and worker (`AppDb`) | read/write `peopleos`; row-level security stays on |
   | `gggs_tenant` | HR API and worker (`PlatformDb`) | only the GGGSPlatform database tables in [the contract](../gggs-database-contract.md) |

   Create them once the databases exist, as a sysadmin (passwords as in the `appsettings.Development.json`
   files and `AppDbContextFactory`):

   ```powershell
   sqlcmd -S localhost -E -I -i infra/sql/peopleos-logins.sql -v Database=peopleos AdminPassword="..." AppPassword="..."
   # and, in GGGS-ERP-PLATFORM:
   sqlcmd -S localhost -E -I -i scripts/gggs-logins.sql -v Database=GGGSPlatform_Dev AdminPassword="..." TenantPassword="..." WebsitePassword="..."
   ```
2. `npm ci` inside `frontend/`.
3. `dotnet tool restore` inside `backend/` (for `dotnet ef`).

## Every time: one seed command, three terminals

```bash
# 1. Create/upgrade the database, set the installation up and give it a working administrator.
#    Safe to re-run: it applies pending migrations and leaves an existing user alone. The
#    customer code (default gggs) must match Gggs:Installation:CustomerCode in the hosts' settings;
#    DevSeed adds it to the GGGSPlatform database if it is missing.
dotnet run --project tools/DevSeed -- admin@gggs.example "Passw0rd!2026"

# 2. The API (terminal 1) - http://localhost:5100
dotnet run --project backend/Host/Gggs.Api

# 3. The worker (terminal 2) - delivers outbox events (audit entries, emails) and runs the jobs
DOTNET_ENVIRONMENT=Development dotnet run --project backend/Host/Gggs.Worker

# 4. Angular (terminal 3) - http://localhost:4200, proxying /api and /bff to :5100
cd frontend
npx nx serve hrms-web
```

(PowerShell: `$env:DOTNET_ENVIRONMENT='Development'; dotnet run --project backend/Host/Gggs.Worker`.)

Open **http://localhost:4200/sign-in** and sign in with:

| Field | Value |
|---|---|
| Work email | `admin@gggs.example` |
| Password | `Passw0rd!2026` |

Change either by passing different arguments to DevSeed (email, then password). A different
customer is `--customer <code>`, with a database of its own (`GGGS_APP_DB`) and the same code in the
hosts' `Gggs:Installation:CustomerCode`.

### If port 5100 is taken

The API listens on 5100 because `frontend/apps/hrms-web/proxy.conf.json` proxies there. If
another application already holds the port, run the API elsewhere with
`ASPNETCORE_URLS=http://localhost:5199 dotnet run --project backend/Host/Gggs.Api --no-launch-profile`
and point the two proxy entries at the same port (do not commit that change).

## The platform console and the GGGSPlatform database

Customers, plans and subscriptions - the licence register - live in **the GGGSPlatform database** (GGGSPlatform_Dev, GGGSPlatform_Stage, GGGSPlatform_Prod), the platform
console's own database. The console is a separate application in its own repository, **GGGS-ERP-PLATFORM**
(`C:\Gagan\GGGS-ERP-PLATFORM`); see its README to run it (server on :5200, console on
http://127.0.0.1:4300). This application reads the GGGSPlatform database directly through
`ConnectionStrings:PlatformDb` (development: `Server=localhost;Database=GGGSPlatform_Dev`), finding its own
customer by `Gggs:Installation:CustomerCode`, and the worker's `platform-sync` job carries out the
console's requests for that customer: it invites or re-invites administrators and retries failed
jobs. A new installation is set up on the server with `Gggs.Worker --init <administrator email>`. Hourly it reports usage and administrators, and every five
minutes job health, back into the GGGSPlatform database. The contract between the two is
[docs/gggs-database-contract.md](../gggs-database-contract.md).

- The GGGSPlatform database must exist before the API starts: run the platform repo's `dotnet ef database update`
  once (its README), or start its server.
- Status, plan and module changes made in the console reach this application within five minutes
  (the licence is cached that long, and kept in `platform.LicenceCopy` for when the GGGSPlatform database is down).
- GGGS staff no longer sign in to this application at all; they use the console.
- `dotnet ef` commands here need `--context AppDbContext`, since the GGGSPlatform database is read through a second context.
## What the worker is for

Every write stages its audit entry (and any integration event) into `messaging.OutboxMessage` in
the same transaction. The worker delivers those to their consumers in-process. With the worker
stopped the application still works; the audit log simply stays empty until the worker runs, at
which point it catches up. On start-up the worker also synchronises the plan catalog and the
platform staff roles.

Since M3 the worker also:

- delivers notifications: in-app rows appear at once, and emails are queued and sent by the
  worker. Locally `Gggs:Notifications:EmailProvider` is `Log`, so emails - invitation links
  included - are written to the worker's console instead of being sent. Set it to `Smtp` (with
  `Gggs:Notifications:Smtp:*`) to send for real.
- runs the workflow SLA sweep every ten minutes (Hangfire, schema `hangfire`), escalating overdue
  approval tasks.
- completes approval-gated actions, such as publishing a policy once its approval comes through.

Since M4 it also:

- closes attendance every hour, storing the evaluated day for the last three days so late punches
  and approved corrections are picked up.
- runs leave accrual daily at 01:30 (crediting each month once) and lapses balances above the
  carry-forward limit in January. DevSeed seeds the leave catalog and credits the current month;
  **Leave > Leave policies > Run accrual** runs any month by hand.
- applies approved leave, regularizations and shift swaps.

Since M5 it also:

- sweeps contracts daily at 02:00: expires those past their end date (or rolls auto-renewing ones
  on) and reminds the owner 30 days before a renewal is due.
- records every open project's health at 02:45, so the dashboard shows a trend.
- applies approved contract activations and change requests, and takes leavers off project teams.

DevSeed adds a demo client (Northwind Retail) with an MSA, a SOW and the project NWCOM: five people
on the team, a board with a sprint running, milestones, a risk, an issue and a change request.

Since M6 it also:

- applies approved project transfers.
- runs project check-ins hourly at :10 (`project-check-ins`): reminds people whose check-in is due
  within the reminder window, tells the delivery manager (or project manager) once someone has missed
  the set number in a row, and at 09:00 reminds reviewers of check-ins waiting too long. Days on leave
  and holidays are skipped. Timesheets were removed on 2026-11-28; check-ins replace them.

DevSeed's `resourcing` step rates fourteen employee skills, sets up seven resource profiles with
rates, raises an open resource request on NWCOM, so Resources, Utilization (worked out from planned
allocations) and the bench have data. Every installation gets the standard skill catalogue
when it is provisioned.

Since M7 it also:

- runs the compliance sweep daily at 03:15 (`compliance-sweep`): generates the next 60 days' filings
  and reminds obligation owners a week before a filing is due and once it is overdue, and registration
  owners as expiry approaches.
- records every live project's financials at 03:00 (`project-financials`) and alerts the project
  manager when actual cost passes 90% and 100% of the budget.
- applies approved payroll runs, salary revisions, variable pay and benefit enrollments, and marks
  variable pay paid when the payroll that paid it is finalized.

Every installation is seeded with India's statutory rules, the usual filing obligations, payroll components
and a standard structure, and four benefit plans. DevSeed's `money` step adds statutory and bank
details and salaries for the demo people, benefit enrollments, salary bands, last month's payroll
finalized with payslips, this month's run calculated, two registrations and NWCOM's budget, costs
and an invoice. It also gives the administrator the Payroll Administrator role - payroll's sensitive
permissions are not part of the Tenant Administrator role.

Since M8 it also:

- opens a requisition for every approved manpower request and fulfils the request when the
  requisition is filled; applies approved workforce plans, manpower requests and offers.
- starts onboarding for every hire, from the best-fitting checklist.
- runs the onboarding pass daily at 02:00 (`onboarding-daily`): moves pre-boarding joiners on at
  joining and reminds task owners of overdue tasks (again every three days).
- pays referral bonuses that have come due daily at 02:30 (`referral-bonuses`), as a payroll input,
  while both the referrer and the hire are still employed.

Every installation gets a default onboarding checklist. DevSeed's `hiring` step approves this year's
workforce plan, raises two manpower requests (one approved into a requisition), opens a second
requisition, publishes a posting, adds an agency and six candidates across the pipeline with two
interviews, a scorecard and an offer out, and starts onboarding for Rohan Das with Priya Menon
(the administrator) as HR, IT and admin owner, so My onboarding tasks has work in it. It tops up the organisation's roles with the M8 permissions.

Since M9 it also:

- reminds employees and managers of reviews due within three days, daily at 03:15
  (`performance-reminders`).
- runs the learning pass daily at 02:45 (`learning-daily`): weekly reminders for overdue learning, a
  reminder 30 days before a certificate expires, and on expiry the certificate lapses and a mandatory
  course is assigned again.
- applies approved promotions whose date has come, daily at 00:05 (`career-promotions`), and applies
  approved promotions straight away when they are already effective.
- assigns joiners the mandatory courses set for joiners.

Every installation gets four compliance courses. DevSeed's `talent` step adds a company goal, a department
goal and six aligned individual goals with check-ins; last half-year's review cycle released with
ratings and this half-year's open (two self-reviews in, and 360 feedback asked of the administrator);
learning assigned to everyone with a third completed and a security path; two career paths, two
succession plans, potential assessments for the 9-box and a promotion nomination waiting to be
submitted.

Since M10 it also:

- checks helpdesk SLAs every 30 minutes (`helpdesk-sla-sweep`): missed response and resolution
  targets are flagged and the assignee (or category owner) told; resolved tickets close themselves
  after seven days.
- opens scheduled surveys, closes those past their window and reminds people two days before a
  survey closes, daily at 01:15 (`engagement-survey-sweep`).
- awards work-anniversary points, lapses expired points and warns 30 days ahead, daily at 00:30
  (`rewards-sweep`); review and course points are awarded as those events arrive.
- exits people the day after their last working day and adds them to the alumni network, daily at
  01:00 (`separation-exit-sweep`). The exit also disables the leaver's sign-in and ends their
  sessions.
- reminds owners of overdue offboarding tasks every three days, daily at 03:30
  (`separation-offboarding-reminders`).
- looks for unexplained absence (the separation policy's number of working days in a row, after a
  day worked) and raises absconding alerts for HR and the manager, daily at 02:00
  (`separation-absence-detection`).
- proposes a separation for retirements (the last day of the month the retirement age is reached)
  and fixed-term contract ends within the policy's lead time, for HR to confirm, daily at 02:30
  (`separation-exit-proposals`). A declined proposal is not raised again for the same date.
- reports full and final settlements past their deadline (by default two working days after the
  last day; Sundays and the employee's holidays are not working days) to the HRBP, once each, daily
  at 04:00 (`separation-settlement-deadlines`).

Every installation gets default asset, expense, helpdesk categories, five knowledge articles, recognition
types, reward rules and a catalogue. DevSeed's `experience` step registers twelve assets (eight
assigned, one in repair, a request waiting); four expense claims (paid, approved, pending, draft)
and two trips, one with an advance; five helpdesk tickets including a confidential grievance, with IT
routed to EMP00004; a closed pulse survey with seven anonymous responses and an open one for
everyone; six recognitions, a company budget and a redemption to fulfil; and Sara Khan (EMP00005) serving notice
with clearance open, plus two alumni. It tops up every template role with the M10 permissions.
Separation v2 seeds Sara's offboarding too: Rohan Das (EMP00006) named as successor, the standard
checklist and the handover found across modules. The separation policy (Exits > Policy) starts with Indian defaults: 60 days' notice (15 on probation), settlement within two
working days and gratuity within 30 days. Offboarding checklists are under Exits > Checklists and the steps waiting on you under Exits > Offboarding.
For involuntary exits it adds a show-cause notice waiting for Meera Iyer's (EMP00003) reply under
Exits > Disciplinary, an absence alert for Arjun Nair (EMP00004) under Exits > Absconding,
and Rohan Das's (EMP00006) fixed-term contract ending in 45 days, proposed on Exits > Separations
for HR to confirm. Retrenchment is under Exits > Retrenchment; a contract end date is set from
an employee's Employment tab.

Full and final settlements go through payroll once approved: approving one opens an off-cycle
payroll run ("full and final" in Payroll > Payroll runs) for the leaver, already calculated -
salary up to the last working day with PF, ESI, PT and TDS, plus leave encashment, gratuity,
retrenchment compensation and notice pay as inputs (split at their tax-free limits from the
`IN-TERMINAL-EXEMPT` rule) and every recovery. Submit, finalize and mark it paid as usual; the
settlement is marked paid with the run's payment reference. Reopening the settlement cancels the
run unless it is finalized. A leaver without a payroll salary, or one who has died (paid to the
nominee), is still marked paid by reference on the case. The statutory bonus comes from the
`IN-BONUS` rule; both rules are in Compliance > Statutory rules.

Leavers answer the exit survey from My resignation once their separation is approved; HR edits
the questions under Exits > Exit survey and sees answers on the case (a manager does not, if
the leaver hid them). Exits > Attrition shows the analytics for 3 to 24 months. Alumni keep the
personal email and mobile they had on leaving, and a candidate with either is flagged as a former
employee on the Recruitment candidate pages. The HR command centre can explain attrition and draft
an exit summary that is added to the case once approved; "My assistant" answers questions about
one's own separation.

DevSeed's `exits` step adds five people who left in August to October 2026, each through the real
flows, so Exits > Attrition, the alumni list and Payroll runs have data: Neha Joshi (regretted
resignation, gratuity, paid through payroll), Karan Mehta (resignation over pay, no payroll salary,
paid by bank reference), Divya Rao (terminated after a show-cause she answered, 15 days' notice
pay), Imran Shaikh (retrenched with compensation, paid through payroll) and Pooja Nair (left after
five months - early attrition - with a pro-rata bonus). Divya's and Pooja's full and final runs
are waiting in Payroll > Payroll runs to be approved, finalized and paid. Neha has applied again
(candidate CAN-900001, flagged as a former employee), and Arjun Nair (EMP00004) has an open
absconding alert after a day at work 16 days ago. The step runs once; DevSeed now also writes
generated letters to `.local/files` (override with `GGGS_FILES_ROOT`).

Since M11 it also sends report digests daily at 06:00 (`insight-report-digests`): weekly
subscriptions go out on Mondays and monthly ones on the 1st, only to people whose report access is
company-wide (or who hold executive access) when the digest is sent.

DevSeed's `insight` step adds a bank-transfer connection and a Tally journal connection (run them
from Administration > Integrations against a month with a finalized payroll) and a weekly executive
digest for the administrator. Analytics, search and the calendar read every other module, so they
fill up from the earlier demo steps. The search box in the header takes `/` as a shortcut.

### AI assistants (M12)

The assistants call the Anthropic Messages API. Without a key they are listed but switched off, and
the page says so. To switch them on for local development, set either:

- `Gggs:Ai:ApiKey` in user secrets for `backend/Host/Gggs.Api`
  (`dotnet user-secrets set "Gggs:Ai:ApiKey" "sk-ant-..." --project backend/Host/Gggs.Api`), or
- the `ANTHROPIC_API_KEY` environment variable before starting the API.

The model is `claude-opus-5-5` (`Gggs:Ai:Model`) with adaptive thinking. Server-side fallback is on:
if the model is overloaded, the API retries the same request on `claude-opus-4-8`
(`Gggs:Ai:FallbackModel`) without a second round trip. Each turn may run up to eight tool rounds
(`Gggs:Ai:MaxToolRounds`). Anything that would change data - applying for leave, raising a ticket,
giving recognition - comes back as a proposal with Approve and Reject buttons, and runs as the
person only when approved. Conversations are deleted after 30 days by the
`ai-conversation-retention` job at 02:40 (`Gggs:Ai:RetentionDays`). Assistant turns are limited to 12
a minute per person (`Gggs:RateLimiting:AssistantPerMinute`).

### Sign-in security

- **Password only.** Two-step sign-in with an authenticator app was removed on 2026-10-29
  ([ADR-13](../adr/0013-remove-two-step-sign-in.md)); signing in takes an email and password, or
  the organisation's single sign-on.
- **Step-up:** sensitive actions need an authentication in the last 15 minutes in production
  (`Gggs:Security:EnforceStepUp`, off in development). When it has lapsed, a "Confirm it's you"
  dialog asks for the password again and the action then goes ahead.
- **Single sign-on:** Administration > Single sign-on adds an OpenID Connect provider (Entra ID, Okta,
  Google Workspace, Keycloak). Register `https://<your host>/bff/sso/callback` as its redirect URI; set
  `Gggs:Sso:PublicOrigin` when the API is reached through a proxy under another address. The sign-in
  page shows a "Sign in with ..." button for each enabled provider. People are matched to
  existing accounts by verified email (invite them first); the provider never creates accounts.
  DevSeed adds an example Entra ID provider, switched off, with placeholder IDs.
- **Rate limits:** sign-in, the second step, step-up, the token endpoint, invitation completion and
  single sign-on allow 20 attempts a minute per address (`Gggs:RateLimiting:SignInPerMinute`), on
  top of the per-account lockout.

Uploaded documents are stored under `.local/files`, configured by
`Gggs:Storage:FileSystem:RootPath` in both hosts' development settings.

DevSeed links the administrator to the demo employee Priya Menon (HR), so My profile, My
documents, My policies and the approvals inbox have someone to act as. An approver cannot approve
their own request, so to try an approval workflow, sign in a second user linked to another
employee, or make Priya the approver of someone else's request.

## Why no broker or cache is needed

- Module events are delivered in-process by the worker (ADR-12). The RabbitMQ and Service Bus
  adapters remain in the code for future external integrations but are not registered.
- Redis is optional: the cache falls back to in-memory, and so do browser sessions - which is why
  restarting the API signs everyone out locally. The API logs a warning saying so.
- `Secure` cookies (including `__Host-gggs-session`) work over plain HTTP specifically on
  `localhost`, which browsers treat as a secure context. Use `localhost`, not `127.0.0.1`, for the
  HR app (the platform console deliberately uses `127.0.0.1`).

## Calling the API without the browser

```bash
# A session cookie, as the SPA gets one (the X-CSRF header is required on /bff and on any
# state-changing request that carries the cookie)
curl -c jar.txt -X POST -H "X-CSRF: 1" -H "Content-Type: application/json" \
  -d '{"email":"admin@gggs.example","password":"Passw0rd!2026"}' \
  http://localhost:5100/bff/login
curl -b jar.txt http://localhost:5100/bff/user

# Or a bearer token, as an integration would
curl -X POST http://localhost:5100/connect/token \
  -d "grant_type=password&username=admin@gggs.example&password=Passw0rd!2026" \
  -d "client_id=peopleos-api&client_secret=development-only-gateway-secret&scope=gggs.api"
```

The OpenAPI document is at `http://localhost:5100/openapi/v1.json` in Development.
