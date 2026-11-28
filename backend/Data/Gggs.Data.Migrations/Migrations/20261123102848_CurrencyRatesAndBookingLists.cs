using System;
using Gggs.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gggs.Data.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class CurrencyRatesAndBookingLists : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CurrencyRate",
                schema: "mdm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Month = table.Column<DateOnly>(type: "date", nullable: false),
                    FromCurrency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    ToCurrency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    Rate = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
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
                    table.PrimaryKey("PK_CurrencyRate", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                });

            migrationBuilder.CreateIndex(
                name: "UX_CurrencyRate_TenantId_Id",
                schema: "mdm",
                table: "CurrencyRate",
                columns: new[] { "TenantId", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "UX_CurrencyRate_TenantId_Pair_Month",
                schema: "mdm",
                table: "CurrencyRate",
                columns: new[] { "TenantId", "FromCurrency", "ToCurrency", "Month" },
                unique: true,
                filter: "[IsDeleted] = 0");

            // Lists are seeded only when an organisation is set up, so existing ones get the sales lists here.
            migrationBuilder.Sql("""
                INSERT INTO [mdm].[LookupValue] ([Id], [ListCode], [Code], [Label], [ParentCode], [SortOrder], [IsSystem], [TenantId], [IsActive], [IsDeleted], [CreatedBy], [CreatedDate])
                SELECT NEWID(), d.[ListCode], d.[Code], d.[Label], NULL, d.[SortOrder], 1, t.[TenantId], 1, 0, '00000000-0000-0000-0000-000000000000', SYSUTCDATETIME()
                FROM (SELECT DISTINCT [TenantId] FROM [mdm].[LookupValue]) t
                CROSS JOIN (VALUES
                    (N'booking-type', N'NEW_ORDER', N'New order', 10),
                    (N'booking-type', N'ADDITIONAL_RESOURCES', N'Additional resources', 20),
                    (N'booking-type', N'ADDITIONAL_SCOPE_OR_MODULE', N'Additional scope or module', 30),
                    (N'booking-type', N'CONTRACT_EXTENSION', N'Contract extension', 40),
                    (N'booking-type', N'CHANGE_REQUEST', N'Change request', 50),
                    (N'booking-type', N'LICENCE_REVENUE', N'Licence revenue', 60),
                    (N'booking-type', N'EXPENSE_REIMBURSEMENT', N'Expense reimbursement', 70),
                    (N'booking-type', N'COMMISSION', N'Commission', 80),
                    (N'delivery-location', N'OFFSHORE', N'Offshore', 10),
                    (N'delivery-location', N'ONSITE', N'Onsite', 20),
                    (N'delivery-location', N'HYBRID', N'Hybrid', 30),
                    (N'booking-document-type', N'MSA', N'MSA', 10),
                    (N'booking-document-type', N'SOW', N'SOW', 20),
                    (N'booking-document-type', N'PROPOSAL', N'Proposal', 30),
                    (N'booking-document-type', N'EMAIL_APPROVAL', N'Email approval', 40),
                    (N'booking-document-type', N'PURCHASE_ORDER', N'Purchase order', 50),
                    (N'booking-document-type', N'CHANGE_REQUEST', N'Change request', 60),
                    (N'booking-document-type', N'OTHER', N'Other', 70)
                ) AS d([ListCode], [Code], [Label], [SortOrder])
                WHERE NOT EXISTS (
                    SELECT 1 FROM [mdm].[LookupValue] v
                    WHERE v.[TenantId] = t.[TenantId] AND v.[ListCode] = d.[ListCode] AND v.[Code] = d.[Code]);
                """);

            migrationBuilder.SyncTenantRowLevelSecurity(TargetModel);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The policy names the new table, so it goes first; it is restored below without it.
            migrationBuilder.DisableTenantRowLevelSecurity();

            migrationBuilder.Sql("DELETE FROM [mdm].[LookupValue] WHERE [IsSystem] = 1 AND [ListCode] IN (N'booking-type', N'delivery-location', N'booking-document-type');");

            migrationBuilder.DropTable(
                name: "CurrencyRate",
                schema: "mdm");

            migrationBuilder.SyncTenantRowLevelSecurity(new RemoveCustomerSalesLeads().TargetModel);
        }
    }
}
