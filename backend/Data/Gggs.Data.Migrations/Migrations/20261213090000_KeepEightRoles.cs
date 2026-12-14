using Gggs.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gggs.Data.Migrations.Migrations
{
    /// <summary>
    /// The organisation keeps eight roles: Tenant Admin, HR Head, Accounts Head, Project Manager, Employee,
    /// Consultant, Client Partner and Sales Head. Every other role - the older built-in ones and any made
    /// by hand - is removed together with its grants, and its holders' sessions pick up the change at once.
    /// Project Manager goes too so seeding builds it again with its new permissions; seeding then adds
    /// the six new roles (run the worker with --init). No role follows the org chart any more. Data only.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261213090000_KeepEightRoles")]
    public partial class KeepEightRoles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DECLARE @now datetime2 = SYSUTCDATETIME();
                DECLARE @gone TABLE ([Id] uniqueidentifier PRIMARY KEY);

                INSERT INTO @gone ([Id])
                SELECT [Id] FROM [iam].[Role]
                WHERE [IsDeleted] = 0 AND ([TemplateCode] IS NULL OR [TemplateCode] NOT IN (N'TENANT_ADMIN', N'EMPLOYEE'));

                UPDATE [u] SET [PermissionVersion] = [u].[PermissionVersion] + 1
                FROM [iam].[User] AS [u]
                WHERE EXISTS (SELECT 1 FROM [iam].[UserRole] AS [ur] JOIN @gone AS [g] ON [g].[Id] = [ur].[RoleId]
                              WHERE [ur].[UserId] = [u].[Id] AND [ur].[IsDeleted] = 0);

                UPDATE [ur] SET [IsDeleted] = 1, [DeletedDate] = @now
                FROM [iam].[UserRole] AS [ur] JOIN @gone AS [g] ON [g].[Id] = [ur].[RoleId]
                WHERE [ur].[IsDeleted] = 0;

                UPDATE [r] SET [IsDeleted] = 1, [DeletedDate] = @now
                FROM [iam].[Role] AS [r] JOIN @gone AS [g] ON [g].[Id] = [r].[Id];

                UPDATE [iam].[Role] SET [Name] = N'Tenant Admin', [NormalizedName] = N'TENANT ADMIN', [ModifiedDate] = @now
                WHERE [TemplateCode] = N'TENANT_ADMIN' AND [IsDeleted] = 0;

                UPDATE [iam].[Role] SET [AutoAssign] = 0 WHERE [IsDeleted] = 0 AND [AutoAssign] <> 0;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
