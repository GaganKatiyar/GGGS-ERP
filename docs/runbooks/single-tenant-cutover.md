# Cutover to one installation per customer (ADR-14)

> **Done on 2026-12-07** for GGGS on this machine, together with a fresh start of the data:
> after step 5, `infra/sql/clear-business-data.sql` deleted every employee and transaction, keeping
> users, roles, master data, the organisation structure and every module's setup; only the feature
> banner images were kept from the stored files. Backups taken first:
> `C:\Gagan\test\DataBase_Backup\peopleos-before-cutover-20261207.bak`,
> `NaBPlatform-before-cutover-20261207.bak`, and the files in `C:\PeopleOS-backups\20261207\files`.

The steps to move the existing GGGS database (`peopleos`) and the platform register (`NaBPlatform`)
from the multi-tenant release to the single-tenant one. Do them in this order, in one sitting; the
HR site is down from step 2 to step 8.

Already done (2026-12-06): every organisation other than GGGS was deleted from `peopleos`
(`infra/sql/keep-only-tenant.sql`), and backups were taken before and after
(`C:\Gagan\test\DataBase_Backup\peopleos-before-single-tenant-20261206.bak`,
`peopleos-gggs-only-20261206.bak`). `RemoveMultiTenancy` was rehearsed on a restored copy: about 40
seconds, every check passed.

1. **Release both repos together.** The HR application (branch `single-tenant`) needs NaBPlatform
   contract v2, and the console needs the HR worker that writes it.

2. **Stop everything** that uses `peopleos`: the HR API, the HR worker, and any DevSeed run.

3. **Back up** `peopleos` and `NaBPlatform` again (copy-only), and copy `.local/files`.

4. **NaBPlatform to contract v2:** in GGGS-ERP-PLATFORM run
   `dotnet tool run dotnet-ef database update --project backend/Src/Gggs.Platform --startup-project backend/Host/Gggs.PlatformApi`
   (migration `ContractV2JobHealthPerCustomer`: `hr.JobHealth` is keyed by the customer).

5. **`peopleos` to single-tenant:** in GGGS-ERP, with the owner login,
   `dotnet tool run dotnet-ef database update --project backend/Data/Gggs.Data.Migrations --startup-project backend/Data/Gggs.Data.Migrations --context AppDbContext`
   (migration `RemoveMultiTenancy`). It refuses to run if any table still holds two organisations.
   Then check:
   ```sql
   SELECT COUNT(*) FROM sys.columns WHERE name = 'TenantId';        -- 0
   SELECT COUNT(*) FROM sys.security_policies;                     -- 0
   SELECT COUNT(*) FROM sys.foreign_keys WHERE is_not_trusted = 1; -- 0
   ```

6. **Files:** move everything in `.local/files/t-765086a5fba713dd9c1d01a1168ba615/` up into
   `.local/files/`, then delete the empty `t-…` folder. The migration already took the `t-…/` prefix
   off the stored keys.

7. **Background jobs:** nothing to do by hand. The worker re-registers its recurring jobs when it
   starts and removes the retired ones (`RetiredRecurringJobs`, for example `timesheet-reminders`).
   Jobs queued before the cutover with the old signature fail once and show as "Unknown job" in
   failed jobs; delete them from the dashboard when convenient. (Rehearsed on copies of both
   databases on 2026-12-07: the worker reported health and usage under GGGS's id within a minute.)

8. **Settings, then start:** both hosts need `Gggs:Installation:CustomerCode = gggs` (already in the
   development settings) and NaBPlatform must have a customer with that code. Start the worker, then
   the API, and sign in with email and password only.

9. **Check the console:** System health lists GGGS's installation as Running within five minutes.

## Moving GGGS onto IIS later

When GGGS moves to its own IIS site with `infra/iis/New-CustomerSite.ps1`, its existing Data
Protection key ring must come with it, into the installation's `keys` folder, **before** the site
starts: encrypted employee fields and stored integration credentials were written with those keys,
and with a new key ring they cannot be read. In development the ring is in the user profile
(`%LOCALAPPDATA%\ASP.NET\DataProtection-Keys`) and is encrypted with that Windows account's DPAPI
key, so a plain copy is not enough: the keys have to be read as that account and written again
protected with the server's machine key (which is what the installation uses). Plan and test this
on a copy before the move.

## Going back

There is no down migration. Restore both backups from step 3, and the files.
