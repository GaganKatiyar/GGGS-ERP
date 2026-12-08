# ADR-14: One installation per customer

- **Status:** Accepted (2026-12-06)
- **Context:** [Architecture §3, §6.2, §8 and §9](../architecture/architecture.md),
  [GGGSPlatform database contract v3](../gggs-database-contract.md)
- **Note (2026-12-07):** NaBPlatform, the register named below, has since been merged with the
  company website's data into one database per environment, the same tables; installations point
  `ConnectionStrings:PlatformDb` at it. On 2026-12-08 it was renamed from GGGS_Dev, GGGS_Stage and
  GGGS_Prod to **GGGSPlatform_Dev**, **GGGSPlatform_Stage** and **GGGSPlatform_Prod** (contract v3).
- **Supersedes:** [ADR-01](0001-tenancy-model.md) (pooled database, dedicated on demand)
- **Amends:** [ADR-11](0011-deployment-profiles.md) (each profile now deploys one installation per customer)

## Decision

Every customer gets its own **installation**: one IIS site running `Gggs.Api` (with the SPA), one
Windows service running `Gggs.Worker`, one SQL Server database and one file-storage root, on our
servers. The application no longer knows about tenants.

- **Data:** no `TenantId` column, no EF tenant query filter, no row-level security. Migration
  `RemoveMultiTenancy` dropped them from the one existing database (GGGS) after the other
  organisations' rows were deleted.
- **Who the installation is:** `Gggs:Installation:CustomerCode` in its settings. The customer's
  profile and licence (status, plan, modules, seat limit) are read from the platform console's register
  (NaBPlatform) by that code, cached for five minutes, and kept in `platform.LicenceCopy` so the site
  keeps running while the register cannot be reached (`IOrganisation`).
- **Sign-in:** email and password, or the organisation's single sign-on. No organisation code, no
  `tid` claim, no platform staff accounts and no impersonation: GGGS staff work in the platform console.
  A suspended licence ends sign-ins (`LicenceMiddleware`, `PrincipalRevalidator`).
- **Background work:** each worker runs its own Hangfire jobs once, with no per-tenant fan-out, and
  carries out only its own customer's console requests.
- **Setup:** `Gggs.Worker --init <administrator email>` runs every module's `IInstallationSeeder` and
  invites the first administrator. It replaces the `TenantProvisioned` event.
- **Caching and files:** cache keys are prefixed with the customer code (a Redis may be shared);
  files are stored under the installation's own root (or Blob container) without a tenant folder.

## Why

Customers asked for their data to be separate, and hosting each one on its own site and database
makes that true by construction rather than by four layers of filtering that every new table had to
get right. It also lets one customer be upgraded, restored, moved or sized on its own.

## Consequences

- Isolation no longer depends on code: there is nothing for a missing filter to leak. The tenant
  isolation test suite and the RLS policy were removed.
- More processes to run: two per customer (site and worker). Deployment is scripted
  (`infra/iis/New-CustomerSite.ps1`, `Update-CustomerSites.ps1`) and every installation runs the
  same migration bundle.
- The console becomes a customer and licence register; NaBPlatform keeps every customer, so its
  tables keep their customer column (still named `TenantId`).
- A person working for two customers has two accounts, one on each site.
- `DataScope.Tenant` keeps its name: it is the "whole organisation" reach of a permission, stored in
  role grants, not a tenancy concept.
