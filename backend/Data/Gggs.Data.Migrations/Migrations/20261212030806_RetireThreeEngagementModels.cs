using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gggs.Data.Migrations.Migrations
{
    /// <summary>
    /// Retires three engagement models: Milestone (3), Dedicated team (6) and Outcome based (8). It drops what
    /// only they used (accepted outcome units, the outcome terms on a finance profile, a team member's monthly
    /// seat rate) and their project templates. It stops rather than leave a project, contract, billing request
    /// or invoice line on a model the code no longer knows.
    /// </summary>
    public partial class RetireThreeEngagementModels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [prj].[Project] WHERE [BillingType] IN (3, 6, 8))
                    OR EXISTS (SELECT 1 FROM [ctr].[Contract] WHERE [BillingModel] IN (3, 6, 8))
                    OR EXISTS (SELECT 1 FROM [pfin].[BillingRequest] WHERE [BillingType] IN (N'Milestone', N'DedicatedTeam', N'OutcomeBased'))
                    OR EXISTS (SELECT 1 FROM [pfin].[ProjectInvoiceLine] WHERE [Kind] IN (5, 8))
                    THROW 50001, 'A project, contract, billing request or invoice line still uses the Milestone, Dedicated team or Outcome based model. Move it to another model first.', 1;
                """);

            migrationBuilder.Sql("DELETE FROM [prj].[ProjectTemplate] WHERE [BillingType] IN (3, 6, 8);");

            migrationBuilder.DropTable(
                name: "ProjectOutcomeUnits",
                schema: "pfin");

            migrationBuilder.DropColumn(
                name: "MonthlyRate",
                schema: "prj",
                table: "ProjectTeamMember");

            migrationBuilder.DropColumn(
                name: "TargetUnits",
                schema: "pfin",
                table: "ProjectFinanceProfile");

            migrationBuilder.DropColumn(
                name: "UnitName",
                schema: "pfin",
                table: "ProjectFinanceProfile");

            migrationBuilder.DropColumn(
                name: "UnitPrice",
                schema: "pfin",
                table: "ProjectFinanceProfile");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "MonthlyRate",
                schema: "prj",
                table: "ProjectTeamMember",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TargetUnits",
                schema: "pfin",
                table: "ProjectFinanceProfile",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UnitName",
                schema: "pfin",
                table: "ProjectFinanceProfile",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitPrice",
                schema: "pfin",
                table: "ProjectFinanceProfile",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ProjectOutcomeUnits",
                schema: "pfin",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AcceptedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    AcceptedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    DeletedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DeletedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    Evidence = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    ModifiedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ModifiedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ProjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true),
                    UnitPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectOutcomeUnits", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectOutcomeUnits_Project_Date",
                schema: "pfin",
                table: "ProjectOutcomeUnits",
                columns: new[] { "ProjectId", "AcceptedOn" });
        }
    }
}
