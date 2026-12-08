# GGGSPlatform database contract, v3 (shared by GGGS-ERP-PLATFORM and GGGS-ERP)

The GGGSPlatform database is the platform console's database: the **register** of customers and their licences.
Each customer has its own HR installation (ADR-0014): one IIS site, one worker service, one HR
database. Every installation reads the GGGSPlatform database directly with its own connection string
(`ConnectionStrings:PlatformDb`) and knows which customer it is from its settings
(`Gggs:Installation:CustomerCode`). The platform app never connects to an HR database.

The same database also holds the company website's content and enquiries (`web` schema), written by
the console and by the platform API's public website routes (login `gggs_website`). They are not
part of this contract: the HR application has no grants on them.

A change to anything below needs a matching change in **both** repos, released together. The same
file is kept in both repos; edit both.

The GGGSPlatform database keeps many customers, so its tables keep their customer column. For history it is still
named `TenantId`; in the HR code it is mapped to `CustomerId`.

## What changed from v2

- The database is named **GGGSPlatform** (`GGGSPlatform_Dev`, `GGGSPlatform_Stage`, `GGGSPlatform_Prod`;
  it was `GGGS_Dev`, ...). Every installation's `ConnectionStrings:PlatformDb` names it; change them when
  the database is renamed (`scripts/rename-gggs-database.sql`, GGGS-ERP-PLATFORM). Tables, columns and
  grants are unchanged by the rename.
- `hr.TenantSeedState` is dropped (platform migration `DropTenantSeedState`). Nothing had written or read
  it since v2.

## What changed from v1

- One installation per customer: an installation reads and writes only its own customer's rows.
- `hr.JobHealth` has one row **per customer**, keyed by `TenantId` (v1: a single row with `Id = 1`),
  and carries the installation's `Version`.
- The HR worker only takes `ProvisioningRequest` rows whose `TenantId` is its own customer.
- `SeedOrganisation` (kind 4) is no longer carried out: an installation is set up on the server with
  `Gggs.Worker --init <administrator email>`. A request of that kind is marked `Failed`.
- `hr.TenantSeedState` is no longer written.
- Sign-in no longer looks customers up by code: a site serves one customer.

## Who writes what

| Table | Written by | Read by |
|---|---|---|
| `platform.Tenant` (the customer) | Platform | HR (profile, licence status) |
| `platform.Plan` | Platform (catalogue sync at start) | HR (modules) |
| `platform.Subscription` (incl. `FeatureOverrides` JSON) | Platform | HR (modules, seat limit) |
| `platform.ProvisioningRequest` | Platform inserts; **HR updates** `Status`, `Result`, `CompletedDate` | both |
| `hr.TenantUsage` | HR (hourly, one row per customer) | Platform |
| `hr.TenantAdministrator` | HR (hourly and after an invitation) | Platform |
| `hr.JobHealth` (one row per customer, key `TenantId`) | HR (every 5 minutes) | Platform |
| `platform.PlatformStaff`, `PlatformRole`, `PlatformRoleAssignment`, `PlatformAuditEntry`, `DedicatedDatabase` | Platform | Platform only |

## SQL logins

| Login | Database | Can do | Used by |
|---|---|---|---|
| `gggs_admin` | the GGGSPlatform database and the HR databases | owner (`db_owner`) | platform console server, migrations, DevSeed, support |
| `gggs_tenant` | the GGGSPlatform database only | `SELECT` on `platform.Tenant`, `Plan`, `Subscription`, `ProvisioningRequest`; `UPDATE (Status, Result, CompletedDate)` on `platform.ProvisioningRequest`; `SELECT, INSERT, UPDATE, DELETE` on schema `hr` | HR API and worker of every installation (`ConnectionStrings:PlatformDb`) |
| `gggs_app` (or `{code}_app`) | one HR database only | `db_datareader`, `db_datawriter`; never owner | that installation's HR API and worker (`ConnectionStrings:AppDb`) |

`gggs_tenant` is granted table by table, so a new platform table stays invisible to the HR app until it
is added to this contract and to `scripts/gggs-logins.sql` (GGGS-ERP-PLATFORM). An HR
database's logins are created by `infra/sql/peopleos-logins.sql` (GGGS-ERP). Both scripts are safe to
re-run and never change an existing password.

## Columns the HR app relies on

- `platform.Tenant`: `Id`, `Code`, `Name`, `Status` (tinyint: 1 Provisioning, 2 Active, 3 Suspended,
  4 Offboarding, 5 Archived, 6 Purged; the site works while 2 or 4), `CountryCode`,
  `DefaultTimeZone`, `DefaultCurrency`, `DefaultLocale`.
- `platform.Plan`: `Id`, `Code`, `Edition`, `MaxEmployees`, `FeatureCodes` (JSON array of feature
  codes, e.g. `["CoreHr","Time"]`).
- `platform.Subscription`: `Id`, `TenantId`, `PlanId`, `Status` (tinyint: 1 Trial, 2 Active, 3 PastDue,
  4 Cancelled, 5 Expired — 1–3 are live), `StartDate`, `TrialEndsOn`, `EndDate`, `SeatLimit`,
  `FeatureOverrides` (JSON array of `{ FeatureCode, IsEnabled, ExpiresOn, Reason }`).
- `platform.ProvisioningRequest`: `Id`, `TenantId` (required for every kind the HR worker acts on),
  `Kind` (tinyint: 1 AddAdministrator, 2 ResendAdministratorInvitation, 3 RetryJob, 4 SeedOrganisation —
  no longer carried out), `Email`, `DisplayName`, `JobId`, `Status` (1 Pending, 2 Done, 3 Failed),
  `Result`, `RequestedDate`, `CompletedDate`.
- `hr.JobHealth`: `TenantId` (primary key), `MeasuredDate`, `Version` (the release the installation
  runs), `ServersJson`, `RecurringJson`, `FailedJson`.
- `platform.Tenant.SiteUrl`: the customer's site address, a record the console keeps; installations do
  not read it.

## What an installation's worker does (job `platform-sync`, every ~30 seconds)

1. For each `Pending` request **for its own customer**, oldest first:
   - **AddAdministrator** / **ResendAdministratorInvitation**: invite or re-invite through
     `AdministratorBootstrapService`, mark `Done` (or `Failed` with the reason), refresh
     `hr.TenantAdministrator`.
   - **RetryJob**: requeue the Hangfire job, mark `Done` / `Failed`.
   - **SeedOrganisation**: mark `Failed` ("set up on the server with `Gggs.Worker --init`").
2. Every 5 minutes: write its row of `hr.JobHealth`. Hourly: `hr.TenantUsage` and
   `hr.TenantAdministrator`.

## The licence

An installation reads its customer, the live subscription and the plan by its customer code, and
caches the result for five minutes, so a suspension or a module switched on or off in the console takes
effect within that time without any message. Each successful read is kept in the installation's own
database (`platform.LicenceCopy`); while the GGGSPlatform database cannot be reached, the site runs on that copy.
A customer with no live subscription has no modules enabled.
