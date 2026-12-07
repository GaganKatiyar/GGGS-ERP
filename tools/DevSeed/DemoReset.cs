using Gggs.BuildingBlocks.Files;
using Gggs.Data;
using Gggs.Modules.Platform.Application.Presentation;
using Gggs.Modules.Platform.Contracts;
using Gggs.Modules.Platform.Domain.Settings;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Gggs.DevSeed;

/// <summary>
/// Empties a demonstration installation so the seed can build it again from scratch (<c>--demo --reset</c>).
/// <para>
/// Guard rails, both of which must pass before a single row is touched: the customer code must start
/// with <c>demo</c>, and the database must carry the operator-only demo flag (<c>platform/demo</c>,
/// which the settings API refuses to set, so a customer's database can never have it).
/// </para>
/// <para>
/// The demo has a database of its own (ADR-0014), so every application table is emptied, in whatever
/// order the foreign keys allow. The migration history and the job store are kept, and so is the
/// customer in the platform register - codes are never reused - with its plan and subscription.
/// </para>
/// </summary>
internal static class DemoReset
{
    private const int ForeignKeyConflict = 547;

    public static async Task RunAsync(IServiceProvider scope, string customerCode)
    {
        if (!customerCode.StartsWith("demo", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Refusing to reset '{customerCode}': only organisations whose code starts with 'demo' can be reset.");
        }

        AppDbContext db = scope.GetRequiredService<AppDbContext>();
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));

        string? flag = await db.Set<OrganisationSetting>().AsNoTracking()
            .Where(setting => setting.Module == OrganisationPresentationKeys.Module && setting.Key == OrganisationPresentationKeys.Demo)
            .Select(setting => setting.ValueJson)
            .FirstOrDefaultAsync();
        if (!OrganisationPresentationReader.IsDemoEnabled(flag))
        {
            throw new InvalidOperationException($"Refusing to reset '{customerCode}': this database is not marked as a demo (platform/demo).");
        }

        List<string> tables = await db.Database.SqlQueryRaw<string>(
            """
            SELECT QUOTENAME(s.name) + '.' + QUOTENAME(t.name) AS [Value]
            FROM sys.tables t
            JOIN sys.schemas s ON s.schema_id = t.schema_id
            WHERE s.name NOT IN ('hangfire', 'HangFire') AND t.name <> '__EFMigrationsHistory'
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
                    // The table name comes from sys.tables through QUOTENAME, never from input.
#pragma warning disable EF1002
                    rows += await db.Database.ExecuteSqlRawAsync($"DELETE FROM {table}");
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

        Console.WriteLine($"Reset '{customerCode}': {rows} row(s) deleted from {tables.Count} table(s).");

        await scope.GetRequiredService<IFileStorage>().PurgeAllAsync();
        Console.WriteLine($"Reset '{customerCode}': stored files purged.");
    }
}
