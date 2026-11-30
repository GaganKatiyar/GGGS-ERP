# Security verification: demo organisation

Checks run on 2026-11-28 against the demo organisation `demo001` on this workstation, using an API
built from this change. Every check below **passed**. Nothing in the application's security was
switched off or bypassed for the demo.

## What protects the demo organisation

The demo organisation uses the same isolation as every customer organisation. Each layer assumes the
others may fail:

| Layer | Mechanism |
|---|---|
| Credential | The organisation comes from the signed-in account, never from the request |
| Middleware | Resolves the organisation and checks its status on every request |
| Application | Query filters on every organisation-owned table; an interceptor stamps and checks the organisation on every write |
| Database | SQL Server row-level security filter and block predicates on 242 tables, driven by the connection's session context |
| Permissions | Every endpoint declares a permission; records outside a user's reach return 404, not 403 |

## Results

### Database row-level security (as the application's own login, `gggs_app`)

| Check | Result |
|---|---|
| In the `gggs` context: employees visible | 13, all from `gggs` |
| In the `gggs` context: rows of the demo organisation visible | 0 |
| In the `gggs` context: `demotech.example` addresses visible | 0 |
| In the demo context: employees visible | 52 (47 current, 5 leavers) |
| In the demo context: rows of `gggs` visible | 0 |
| With no organisation context: employees visible | 0 |

The seed tool connects as the owner login (`gggs_admin`), which bypasses row-level security by design so
it can provision organisations. That is why the demo reset names the demo's tenant id in every DELETE
statement and refuses non-demo organisations before it starts.

### API and session (as the demo personas)

| # | Check | Result |
|---|---|---|
| 1 | Demo administrator opens a `gggs` employee by id | 404 Not Found |
| 2 | Control: the same call for a demo employee | 200 OK |
| 3 | Demo credentials used with organisation code `gggs` | Refused (`INVALID_CREDENTIALS`) |
| 4 | Switch the session to the `gggs` organisation id | Refused (404); session stays on `demo001` |
| 5 | Send another organisation's id in a header and query string | Ignored: 47 rows returned, none from outside the demo |
| 6 | Demo administrator lists organisations (platform API) | 404: not exposed in this application |
| 7 | Operator account lists organisations | 404: not exposed in this application |
| 8 | Demo administrator changes a setting | 403 Forbidden |
| 9 | Demo administrator invites a user | 403 Forbidden |
| 10 | Demo administrator creates a role | 403 Forbidden |
| 11 | Any account (here, the operator) switches the demo banner off | Refused (422 `SETTING_RESERVED`) |
| 12 | Employee persona opens users, audit log, payroll runs | 403 Forbidden on each |
| 13 | Session carries the DEMO ENVIRONMENT banner | Yes |
| 14 | Session response contains an access or refresh token | No: the browser never holds a token |
| 15 | Writes in the demo are audited | Yes: the audit log shows entries (leave, billing, payments made during the checks) |
| 16 | Sign-in is rate limited per address | HTTP 429 after 17 attempts within the minute |

### Automated tests in the repository

- `tests/Gggs.Api.IntegrationTests/Platform/TenantPresentationTests.cs` (new): the settings API refuses
  the demo flag; the session carries the banner and logo only when set; unsafe logo URLs and colours
  never reach the browser; an ordinary organisation shows neither.
- `frontend/libs/core/tenant/src/lib/tenant.store.spec.ts` (new): name, logo and demo flag reach the
  shell; an unreadable brand colour is rejected; clearing removes the colour. Passing.
- The existing tenant-isolation suite (`tests/Gggs.TenantIsolation.Tests`) covers row-level security
  against a real SQL Server, including raw SQL without a tenant and the policy covering exactly the
  organisation-owned tables. This change adds no tables, so the policy is unchanged.

Test runs on 2026-11-28 (built from the last commit plus this change):

| Suite | Result |
|---|---|
| Tenant isolation (`Gggs.TenantIsolation.Tests`, real SQL Server) | 27 passed, 0 failed |
| Architecture rules (`Gggs.Architecture.Tests`: module boundaries, no tenant id in requests, deny-by-default endpoints) | 92 passed, 0 failed |
| API integration: `TenantPresentationTests` (new), `BffSessionTests`, `BffProxyTests` | 17 passed, 0 failed |
| Frontend: core-tenant, core-auth, core-layout, shared-models (test and lint) | All passed |

The full API integration suite was not run; only the classes touching the session and settings were.

## Session and account controls in force

| Control | Setting |
|---|---|
| Idle session timeout | 30 minutes |
| Absolute session lifetime | 12 hours |
| Session bound to browser | Yes (user agent), revalidated every 5 minutes |
| Password policy | At least 12 characters, history of 5 |
| Lockout | 5 failed attempts locks the account for 15 minutes |
| Sign-in rate limit | 20 attempts a minute per address |
| Step-up for sensitive actions | Enforced in production (off in local development) |

## Safeguards specific to the demo

- The banner and the reset both depend on the operator-only `platform/demo` flag, which the settings
  API refuses for every organisation.
- The reset refuses any organisation code not starting with `demo`, refuses an organisation without
  the flag, checks the connection's organisation context, and names the tenant id in every DELETE.
- The customer-facing Demo Administrator role cannot manage users, roles, settings, single sign-on,
  integrations or audit exports.
- Demo passwords live only in the operator's git-ignored `.local/demo/credentials.json`.
- All demo data is fictional; every address uses the reserved `.example` domain.

## Demo reset, tested

`dotnet run --project tools/DevSeed -- --demo --reset` was run on 2026-11-28. It deleted 32,165 rows
of `demo001` from 244 tables, purged its stored files, and rebuilt the demo; the personas signed in
again with their passwords from the credentials file. Afterwards `gggs` still had its 13 employees
(checked as the application login). An earlier attempt was interrupted part-way; re-running it
completed cleanly, so an interrupted reset can simply be run again.

## Not verified

- Session expiry was confirmed from configuration, not by waiting 30 minutes.
- A hosted (internet-facing) deployment has not been set up; these checks ran on the local workstation.
