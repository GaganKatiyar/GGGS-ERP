using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gggs.Data.Migrations.Migrations
{
    /// <summary>
    /// Deleting a booking becomes a tenant administrator's permission (sales.booking.delete). Organisations
    /// set up earlier get it on their Tenant Administrator role here; new ones get it from the role template.
    /// </summary>
    public partial class SalesBookingDeletePermission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE [iam].[Role]
                SET [Permissions] = JSON_MODIFY([Permissions], 'append $', JSON_QUERY(N'{"PermissionCode":"sales.booking.delete","Scope":8}'))
                WHERE [TemplateCode] = N'TENANT_ADMIN' AND [Permissions] NOT LIKE N'%"sales.booking.delete"%';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Take the permission off every role again, keeping the rest of each role's list as it is.
            migrationBuilder.Sql("""
                UPDATE [role]
                SET [Permissions] = COALESCE(
                    (SELECT N'[' + STRING_AGG(CONVERT(nvarchar(max), [grant].[value]), N',') + N']'
                     FROM OPENJSON([role].[Permissions]) AS [grant]
                     WHERE JSON_VALUE([grant].[value], '$.PermissionCode') <> N'sales.booking.delete'),
                    N'[]')
                FROM [iam].[Role] AS [role]
                WHERE [role].[Permissions] LIKE N'%"sales.booking.delete"%';
                """);
        }
    }
}
