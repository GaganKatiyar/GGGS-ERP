using System;
using Gggs.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gggs.Data.Migrations.Migrations
{
    /// <summary>
    /// Billing from the project plan: billing requests the project manager raises and the billing approver decides
    /// (pfin.BillingRequest), who an invoice was emailed to, and the two new permissions on existing roles:
    /// project.billing.raise wherever a role manages milestones (at the same reach), project.billing.approve for
    /// Tenant Administrators. New organisations get them from the role templates.
    /// </summary>
    public partial class ProjectBillingRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "SentOn",
                schema: "pfin",
                table: "ProjectInvoice",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SentTo",
                schema: "pfin",
                table: "ProjectInvoice",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "BillingRequest",
                schema: "pfin",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MilestoneId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    BillingType = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    PeriodFrom = table.Column<DateOnly>(type: "date", nullable: true),
                    PeriodTo = table.Column<DateOnly>(type: "date", nullable: true),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Hours = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    RaisedByEmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RaisedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    DecidedByEmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DecidedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    DecisionComment = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    InvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LinesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    DeletedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DeletedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    ModifiedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ModifiedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BillingRequest", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BillingRequest_TenantId_Invoice",
                schema: "pfin",
                table: "BillingRequest",
                columns: new[] { "TenantId", "InvoiceId" });

            migrationBuilder.CreateIndex(
                name: "IX_BillingRequest_TenantId_Project",
                schema: "pfin",
                table: "BillingRequest",
                columns: new[] { "TenantId", "ProjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_BillingRequest_TenantId_Status",
                schema: "pfin",
                table: "BillingRequest",
                columns: new[] { "TenantId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_BillingRequest_TenantId_Id",
                schema: "pfin",
                table: "BillingRequest",
                columns: new[] { "TenantId", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "UX_BillingRequest_TenantId_Milestone_Live",
                schema: "pfin",
                table: "BillingRequest",
                columns: new[] { "TenantId", "MilestoneId" },
                unique: true,
                filter: "[IsDeleted] = 0 AND [Status] <> 4");

            migrationBuilder.SyncTenantRowLevelSecurity(TargetModel);

            migrationBuilder.Sql("""
                UPDATE [role]
                SET [Permissions] = JSON_MODIFY([role].[Permissions], 'append $', JSON_QUERY(CONCAT(N'{"PermissionCode":"project.billing.raise","Scope":', [grant].[Scope], N'}')))
                FROM [iam].[Role] AS [role]
                CROSS APPLY (
                    SELECT TOP 1 JSON_VALUE([item].[value], '$.Scope') AS [Scope]
                    FROM OPENJSON([role].[Permissions]) AS [item]
                    WHERE JSON_VALUE([item].[value], '$.PermissionCode') = N'project.milestone.manage') AS [grant]
                WHERE [role].[Permissions] NOT LIKE N'%"project.billing.raise"%';

                UPDATE [iam].[Role]
                SET [Permissions] = JSON_MODIFY([Permissions], 'append $', JSON_QUERY(N'{"PermissionCode":"project.billing.approve","Scope":8}'))
                WHERE [TemplateCode] = N'TENANT_ADMIN' AND [Permissions] NOT LIKE N'%"project.billing.approve"%';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Take both permissions off every role again, keeping the rest of each role's list as it is.
            migrationBuilder.Sql("""
                UPDATE [role]
                SET [Permissions] = COALESCE(
                    (SELECT N'[' + STRING_AGG(CONVERT(nvarchar(max), [grant].[value]), N',') + N']'
                     FROM OPENJSON([role].[Permissions]) AS [grant]
                     WHERE JSON_VALUE([grant].[value], '$.PermissionCode') NOT IN (N'project.billing.raise', N'project.billing.approve')),
                    N'[]')
                FROM [iam].[Role] AS [role]
                WHERE [role].[Permissions] LIKE N'%"project.billing.%';
                """);

            migrationBuilder.DisableTenantRowLevelSecurity();

            migrationBuilder.DropTable(
                name: "BillingRequest",
                schema: "pfin");

            migrationBuilder.DropColumn(
                name: "SentOn",
                schema: "pfin",
                table: "ProjectInvoice");

            migrationBuilder.DropColumn(
                name: "SentTo",
                schema: "pfin",
                table: "ProjectInvoice");

            migrationBuilder.SyncTenantRowLevelSecurity(new SalesBookingDeletePermission().TargetModel);
        }
    }
}
