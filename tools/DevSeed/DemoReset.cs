using Gggs.BuildingBlocks.Files;
using Gggs.Data;
using Gggs.Modules.Platform.Application.Presentation;
using Gggs.Modules.Platform.Contracts;
using Gggs.Modules.Platform.Domain.Tenants;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Gggs.DevSeed;

/// <summary>
/// Empties a demonstration organisation so the seed can build it again from scratch (<c>--demo --reset</c>).
/// <para>
/// Guard rails, all of which must pass before a single row is touched:
/// the code must start with <c>demo</c>; the organisation must carry the operator-only demo flag
/// (<c>platform/demo</c>, which the settings API refuses to set, so a customer organisation can never
/// have it); and the connection's row-level-security context must be that organisation.
/// </para>
/// <para>
/// Every table with a <c>TenantId</c> column is emptied for that organisation only (each statement names
/// the tenant id), in whatever order the foreign keys allow. The organisation itself stays in the platform
/// database - codes are never reused - and so do its plan and subscription.
/// </para>
/// </summary>
internal static class DemoReset
{
    private const int ForeignKeyConflict = 547;

    public static async Task RunAsync(IServiceProvider scope, Guid tenantId, string tenantCode)
    {
        if (!tenantCode.StartsWith("demo", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Refusing to reset '{tenantCode}': only organisations whose code starts with 'demo' can be reset.");
        }

        AppDbContext db = scope.GetRequiredService<AppDbContext>();
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));

        string? flag = await db.Set<TenantSetting>().AsNoTracking()
            .Where(setting => setting.Module == TenantPresentationKeys.Module && setting.Key == TenantPresentationKeys.Demo)
            .Select(setting => setting.ValueJson)
            .FirstOrDefaultAsync();
        if (!TenantPresentationReader.IsDemoEnabled(flag))
        {
            throw new InvalidOperationException($"Refusing to reset '{tenantCode}': it is not marked as a demo organisation (platform/demo).");
        }

        await db.Database.OpenConnectionAsync();
        try
        {
            Guid? context = await db.Database
                .SqlQueryRaw<Guid?>("SELECT TRY_CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier) AS [Value]")
                .SingleAsync();
            if (context != tenantId)
            {
                throw new InvalidOperationException($"Refusing to reset '{tenantCode}': the connection is not in that organisation's context.");
            }

            List<string> tables = await db.Database.SqlQueryRaw<string>(
                """
                SELECT QUOTENAME(s.name) + '.' + QUOTENAME(t.name) AS [Value]
                FROM sys.tables t
                JOIN sys.schemas s ON s.schema_id = t.schema_id
                JOIN sys.columns c ON c.object_id = t.object_id AND c.name = 'TenantId'
                WHERE s.name <> 'hangfire' AND t.name <> '__EFMigrationsHistory'
                """).ToListAsync();

            int rows = 0;
            var remaining = new List<string>(tables);
            for (int pass = 1; remaining.Count > 0; pass++)
            {
                var blocked = new List<string>();
                foreach (string table in remaining)
                {
                    try
                    {
                        // The table name comes from sys.tables through QUOTENAME, never from input; the tenant is a parameter.
#pragma warning disable EF1002
                        rows += await db.Database.ExecuteSqlRawAsync($"DELETE FROM {table} WHERE [TenantId] = @tenant", new SqlParameter("@tenant", tenantId));
#pragma warning restore EF1002
                    }
                    catch (SqlException exception) when (exception.Number == ForeignKeyConflict)
                    {
                        blocked.Add(table); // something still points at these rows; try again after the others
                    }
                }

                if (blocked.Count == remaining.Count)
                {
                    throw new InvalidOperationException($"Reset stopped after {pass} pass(es): rows in {string.Join(", ", blocked)} are still referenced.");
                }

                remaining = blocked;
            }

            Console.WriteLine($"Reset '{tenantCode}': {rows} row(s) deleted from {tables.Count} table(s).");
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }

        await scope.GetRequiredService<IFileStorage>().PurgeTenantAsync(tenantId);
        Console.WriteLine($"Reset '{tenantCode}': stored files purged.");
    }
}
