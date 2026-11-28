using System;
using Gggs.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gggs.Data.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class CustomersPartnersProjectClassification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AlignmentCodes",
                schema: "prj",
                table: "Project",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OfferingCodes",
                schema: "prj",
                table: "Project",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "OnsiteManagerEmployeeId",
                schema: "prj",
                table: "Project",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ProgramManagerEmployeeId",
                schema: "prj",
                table: "Project",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ProjectLeadEmployeeId",
                schema: "prj",
                table: "Project",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ServiceTypeCode",
                schema: "prj",
                table: "Project",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SubTechStackCodes",
                schema: "prj",
                table: "Project",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TechStackCodes",
                schema: "prj",
                table: "Project",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LinkedIn",
                schema: "crm",
                table: "ClientContact",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RelationshipCode",
                schema: "crm",
                table: "ClientContact",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Salutation",
                schema: "crm",
                table: "ClientContact",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StakeholderRoleCode",
                schema: "crm",
                table: "ClientContact",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "Billing",
                schema: "crm",
                table: "Client",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)1);

            migrationBuilder.AddColumn<Guid>(
                name: "BillingCompanyId",
                schema: "crm",
                table: "Client",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Currency",
                schema: "crm",
                table: "Client",
                type: "nvarchar(3)",
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "CustomerSince",
                schema: "crm",
                table: "Client",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GeographyCode",
                schema: "crm",
                table: "Client",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LeadProcessingCode",
                schema: "crm",
                table: "Client",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LeadSourceCode",
                schema: "crm",
                table: "Client",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "NewsletterOptOut",
                schema: "crm",
                table: "Client",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "PartnerId",
                schema: "crm",
                table: "Client",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PaymentTermDays",
                schema: "crm",
                table: "Client",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SalesLead1EmployeeId",
                schema: "crm",
                table: "Client",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SalesLead2EmployeeId",
                schema: "crm",
                table: "Client",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SalesLead3EmployeeId",
                schema: "crm",
                table: "Client",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SubDomainCode",
                schema: "crm",
                table: "Client",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SuccessManagerEmployeeId",
                schema: "crm",
                table: "Client",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Partner",
                schema: "crm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    BillingCompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    PaymentTermDays = table.Column<int>(type: "int", nullable: false),
                    Address = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    City = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    State = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Country = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ContactName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ContactEmail = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    ContactPhone = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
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
                    table.PrimaryKey("PK_Partner", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Client_PartnerId",
                schema: "crm",
                table: "Client",
                column: "PartnerId");

            migrationBuilder.CreateIndex(
                name: "IX_Client_TenantId_Partner",
                schema: "crm",
                table: "Client",
                columns: new[] { "TenantId", "PartnerId" });

            migrationBuilder.CreateIndex(
                name: "UX_Partner_TenantId_Code",
                schema: "crm",
                table: "Partner",
                columns: new[] { "TenantId", "Code" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Partner_TenantId_Id",
                schema: "crm",
                table: "Partner",
                columns: new[] { "TenantId", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.AddForeignKey(
                name: "FK_Client_Partner_PartnerId",
                schema: "crm",
                table: "Client",
                column: "PartnerId",
                principalSchema: "crm",
                principalTable: "Partner",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // A customer's domain now comes from the company's customer-domain list; move the old
            // industry codes across to the nearest domain.
            migrationBuilder.Sql("""
                UPDATE [crm].[Client] SET [IndustryCode] = CASE [IndustryCode]
                    WHEN 'BFSI' THEN 'FINANCIAL_SERVICES'
                    WHEN 'RETAIL' THEN 'RETAIL_AND_CONSUMER_PRODUCTS'
                    WHEN 'HEALTHCARE' THEN 'HEALTH_AND_SOCIAL_CARE'
                    WHEN 'EDUCATION' THEN 'EDUCATION'
                    WHEN 'MANUFACTURING' THEN 'MANUFACTURING'
                    WHEN 'LOGISTICS' THEN 'TRANSPORTATION_AND_LOGISTICS'
                    WHEN 'IT_SERVICES' THEN 'HI_TECH'
                    WHEN 'SOFTWARE' THEN 'HI_TECH'
                    WHEN 'PROFESSIONAL_SERVICES' THEN 'BUSINESS_CONSULTING_SERVICES'
                    WHEN 'CONSTRUCTION' THEN 'REAL_ESTATE_AND_BUILDING_MANAGEMENT'
                    ELSE 'OTHERS' END
                WHERE [IndustryCode] IS NOT NULL;
                """);

            migrationBuilder.SyncTenantRowLevelSecurity(TargetModel);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The policy names the new table, so it goes first; it is restored below without it.
            migrationBuilder.DisableTenantRowLevelSecurity();

            migrationBuilder.DropForeignKey(
                name: "FK_Client_Partner_PartnerId",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropTable(
                name: "Partner",
                schema: "crm");

            migrationBuilder.DropIndex(
                name: "IX_Client_PartnerId",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropIndex(
                name: "IX_Client_TenantId_Partner",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "AlignmentCodes",
                schema: "prj",
                table: "Project");

            migrationBuilder.DropColumn(
                name: "OfferingCodes",
                schema: "prj",
                table: "Project");

            migrationBuilder.DropColumn(
                name: "OnsiteManagerEmployeeId",
                schema: "prj",
                table: "Project");

            migrationBuilder.DropColumn(
                name: "ProgramManagerEmployeeId",
                schema: "prj",
                table: "Project");

            migrationBuilder.DropColumn(
                name: "ProjectLeadEmployeeId",
                schema: "prj",
                table: "Project");

            migrationBuilder.DropColumn(
                name: "ServiceTypeCode",
                schema: "prj",
                table: "Project");

            migrationBuilder.DropColumn(
                name: "SubTechStackCodes",
                schema: "prj",
                table: "Project");

            migrationBuilder.DropColumn(
                name: "TechStackCodes",
                schema: "prj",
                table: "Project");

            migrationBuilder.DropColumn(
                name: "LinkedIn",
                schema: "crm",
                table: "ClientContact");

            migrationBuilder.DropColumn(
                name: "RelationshipCode",
                schema: "crm",
                table: "ClientContact");

            migrationBuilder.DropColumn(
                name: "Salutation",
                schema: "crm",
                table: "ClientContact");

            migrationBuilder.DropColumn(
                name: "StakeholderRoleCode",
                schema: "crm",
                table: "ClientContact");

            migrationBuilder.DropColumn(
                name: "Billing",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "BillingCompanyId",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "Currency",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "CustomerSince",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "GeographyCode",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "LeadProcessingCode",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "LeadSourceCode",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "NewsletterOptOut",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "PartnerId",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "PaymentTermDays",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "SalesLead1EmployeeId",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "SalesLead2EmployeeId",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "SalesLead3EmployeeId",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "SubDomainCode",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "SuccessManagerEmployeeId",
                schema: "crm",
                table: "Client");

            migrationBuilder.SyncTenantRowLevelSecurity(new InventorySplitPlacesStock().TargetModel);
        }
    }
}
