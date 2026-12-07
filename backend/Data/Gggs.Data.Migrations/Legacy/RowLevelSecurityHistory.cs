using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Gggs.Data.Migrations;

/// <summary>
/// Frozen copy of the row-level security helpers the migrations before <c>RemoveMultiTenancy</c>
/// call. An installation now serves one organisation, so nothing else uses them; they stay only so
/// those migrations still build and a new database is created by replaying the history unchanged.
/// <para>
/// The tables a policy covers are read from each migration's own target model, through the
/// <see cref="TenantOwnedAnnotation"/> the model carried at the time. Do not call these from a new
/// migration.
/// </para>
/// </summary>
public static class RowLevelSecurityHistory
{
    public const string SecuritySchema = "security";

    public const string PredicateFunctionName = "fn_TenantAccessPredicate";

    public const string PolicyName = "TenantIsolationPolicy";

    public const string BypassRole = "rls_bypass";

    /// <summary>The annotation that marked a tenant-owned entity type in the old models.</summary>
    public const string TenantOwnedAnnotation = "Gggs:TenantOwned";

    public static string CreateSecuritySchemaSql() =>
        $"""
        IF SCHEMA_ID(N'{SecuritySchema}') IS NULL EXEC(N'CREATE SCHEMA {SecuritySchema}');
        IF DATABASE_PRINCIPAL_ID(N'{BypassRole}') IS NULL CREATE ROLE [{BypassRole}];
        """;

    public static string CreatePredicateFunctionSql() =>
        $"""
        CREATE OR ALTER FUNCTION {SecuritySchema}.{PredicateFunctionName}(@TenantId uniqueidentifier)
        RETURNS TABLE
        WITH SCHEMABINDING
        AS
            RETURN
                SELECT 1 AS AccessResult
                WHERE @TenantId = CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier)
                   OR IS_ROLEMEMBER(N'{BypassRole}') = 1;
        """;

    public static string CreatePolicySql(IReadOnlyCollection<(string Schema, string Table)> tables)
    {
        ArgumentNullException.ThrowIfNull(tables);

        var sql = new StringBuilder();
        sql.AppendLine(DropPolicySql());
        sql.AppendLine($"CREATE SECURITY POLICY {SecuritySchema}.{PolicyName}");

        var clauses = new List<string>(tables.Count * 3);
        foreach ((string schema, string table) in tables)
        {
            string target = $"[{schema}].[{table}]";
            string predicate = $"{SecuritySchema}.{PredicateFunctionName}([TenantId])";

            clauses.Add($"    ADD FILTER PREDICATE {predicate} ON {target}");
            clauses.Add($"    ADD BLOCK PREDICATE {predicate} ON {target} AFTER INSERT");
            clauses.Add($"    ADD BLOCK PREDICATE {predicate} ON {target} AFTER UPDATE");
        }

        sql.AppendLine(string.Join($",{Environment.NewLine}", clauses));
        sql.AppendLine("WITH (STATE = ON, SCHEMABINDING = ON);");

        return sql.ToString();
    }

    public static string DropPolicySql() =>
        $"""
        IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'{PolicyName}' AND schema_id = SCHEMA_ID(N'{SecuritySchema}'))
            DROP SECURITY POLICY {SecuritySchema}.{PolicyName};
        """;

    /// <summary>Every tenant-owned table in an old migration's target model, in a stable order.</summary>
    public static IReadOnlyList<(string Schema, string Table)> TenantTablesOf(IModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        return
        [
            .. model.GetEntityTypes()
                .Where(entityType => !entityType.IsOwned() && entityType.GetTableName() is not null)
                .Where(entityType => entityType.FindAnnotation(TenantOwnedAnnotation)?.Value is true)
                .Select(entityType => (entityType.GetSchema() ?? "dbo", entityType.GetTableName()!))
                .Distinct()
                .OrderBy(table => table.Item1, StringComparer.Ordinal)
                .ThenBy(table => table.Item2, StringComparer.Ordinal),
        ];
    }
}

/// <summary>The calls the old migrations make. Frozen: see <see cref="RowLevelSecurityHistory"/>.</summary>
public static class RowLevelSecurityHistoryMigrationExtensions
{
    /// <summary>Replaced the policy with one covering every tenant-owned table of the target model.</summary>
    public static void SyncTenantRowLevelSecurity(this MigrationBuilder migrationBuilder, IModel targetModel)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        ArgumentNullException.ThrowIfNull(targetModel);

        IReadOnlyList<(string Schema, string Table)> tables = RowLevelSecurityHistory.TenantTablesOf(targetModel);

        // The existing policy goes first: it is schema-bound to the predicate function, and SQL
        // Server refuses to alter a function a policy still references.
        migrationBuilder.Sql(RowLevelSecurityHistory.DropPolicySql());
        migrationBuilder.Sql(RowLevelSecurityHistory.CreateSecuritySchemaSql());
        migrationBuilder.Sql(RowLevelSecurityHistory.CreatePredicateFunctionSql());
        if (tables.Count > 0)
        {
            migrationBuilder.Sql(RowLevelSecurityHistory.CreatePolicySql(tables));
        }
    }

    public static void DisableTenantRowLevelSecurity(this MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql(RowLevelSecurityHistory.DropPolicySql());
    }
}
