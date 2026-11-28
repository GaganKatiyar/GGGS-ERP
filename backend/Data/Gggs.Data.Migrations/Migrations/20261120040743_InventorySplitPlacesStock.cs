using System;
using Gggs.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gggs.Data.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class InventorySplitPlacesStock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AssignableTo",
                schema: "ast",
                table: "Category",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "CollectAtExit",
                schema: "ast",
                table: "Category",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<byte>(
                name: "Module",
                schema: "ast",
                table: "Category",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)0);

            migrationBuilder.AddColumn<string>(
                name: "TagPrefix",
                schema: "ast",
                table: "Category",
                type: "nvarchar(12)",
                maxLength: 12,
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "Tracking",
                schema: "ast",
                table: "Category",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)0);

            migrationBuilder.AddColumn<string>(
                name: "Accessories",
                schema: "ast",
                table: "Asset",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "AcknowledgedOn",
                schema: "ast",
                table: "Asset",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ClientId",
                schema: "ast",
                table: "Asset",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClientSite",
                schema: "ast",
                table: "Asset",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ExpectedReturnOn",
                schema: "ast",
                table: "Asset",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "HolderKind",
                schema: "ast",
                table: "Asset",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)0);

            migrationBuilder.AddColumn<Guid>(
                name: "PlaceId",
                schema: "ast",
                table: "Asset",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ProjectId",
                schema: "ast",
                table: "Asset",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "RepairDueOn",
                schema: "ast",
                table: "Asset",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RepairVendor",
                schema: "ast",
                table: "Asset",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "StorePlaceId",
                schema: "ast",
                table: "Asset",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Place",
                schema: "ast",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ParentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Kind = table.Column<byte>(type: "tinyint", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Capacity = table.Column<int>(type: "int", nullable: true),
                    OccupantEmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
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
                    table.PrimaryKey("PK_Place", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.ForeignKey(
                        name: "FK_Place_Place_ParentId",
                        column: x => x.ParentId,
                        principalSchema: "ast",
                        principalTable: "Place",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StockItem",
                schema: "ast",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Unit = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    StorePlaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    ReorderLevel = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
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
                    table.PrimaryKey("PK_StockItem", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.ForeignKey(
                        name: "FK_StockItem_Category_CategoryId",
                        column: x => x.CategoryId,
                        principalSchema: "ast",
                        principalTable: "Category",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockItem_Place_StorePlaceId",
                        column: x => x.StorePlaceId,
                        principalSchema: "ast",
                        principalTable: "Place",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StockMovement",
                schema: "ast",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StockItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<byte>(type: "tinyint", nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    On = table.Column<DateOnly>(type: "date", nullable: false),
                    Target = table.Column<byte>(type: "tinyint", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PlaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DepartmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Purpose = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    UnitCost = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Vendor = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    InvoiceNumber = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ByEmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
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
                    table.PrimaryKey("PK_StockMovement", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.ForeignKey(
                        name: "FK_StockMovement_StockItem_StockItemId",
                        column: x => x.StockItemId,
                        principalSchema: "ast",
                        principalTable: "StockItem",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Asset_PlaceId",
                schema: "ast",
                table: "Asset",
                column: "PlaceId");

            migrationBuilder.CreateIndex(
                name: "IX_Asset_StorePlaceId",
                schema: "ast",
                table: "Asset",
                column: "StorePlaceId");

            migrationBuilder.CreateIndex(
                name: "IX_Asset_TenantId_Client",
                schema: "ast",
                table: "Asset",
                columns: new[] { "TenantId", "ClientId" });

            migrationBuilder.CreateIndex(
                name: "IX_Asset_TenantId_Place",
                schema: "ast",
                table: "Asset",
                columns: new[] { "TenantId", "PlaceId" });

            migrationBuilder.CreateIndex(
                name: "IX_Place_ParentId",
                schema: "ast",
                table: "Place",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "IX_Place_TenantId_Parent",
                schema: "ast",
                table: "Place",
                columns: new[] { "TenantId", "ParentId" });

            migrationBuilder.CreateIndex(
                name: "UX_Place_TenantId_Id",
                schema: "ast",
                table: "Place",
                columns: new[] { "TenantId", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "IX_StockItem_CategoryId",
                schema: "ast",
                table: "StockItem",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_StockItem_StorePlaceId",
                schema: "ast",
                table: "StockItem",
                column: "StorePlaceId");

            migrationBuilder.CreateIndex(
                name: "UX_StockItem_TenantId_Id",
                schema: "ast",
                table: "StockItem",
                columns: new[] { "TenantId", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "UX_StockItem_TenantId_Store_Name",
                schema: "ast",
                table: "StockItem",
                columns: new[] { "TenantId", "StorePlaceId", "Name" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovement_StockItemId",
                schema: "ast",
                table: "StockMovement",
                column: "StockItemId");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovement_TenantId_Item",
                schema: "ast",
                table: "StockMovement",
                columns: new[] { "TenantId", "StockItemId" });

            migrationBuilder.CreateIndex(
                name: "UX_StockMovement_TenantId_Id",
                schema: "ast",
                table: "StockMovement",
                columns: new[] { "TenantId", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.AddForeignKey(
                name: "FK_Asset_Place_PlaceId",
                schema: "ast",
                table: "Asset",
                column: "PlaceId",
                principalSchema: "ast",
                principalTable: "Place",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Asset_Place_StorePlaceId",
                schema: "ast",
                table: "Asset",
                column: "StorePlaceId",
                principalSchema: "ast",
                principalTable: "Place",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // Existing categories: access cards and furniture belong to Admin, the rest to IT; all
            // are tracked one by one and may go to an employee, desk, room or client (1|2|4|16).
            // Existing tags keep their AST- prefix, so numbering carries on.
            migrationBuilder.Sql("""
                UPDATE [ast].[Category]
                SET [Module] = CASE WHEN [Code] IN (N'ACCESS_CARD', N'FURNITURE') THEN 2 ELSE 1 END,
                    [Tracking] = 1,
                    [AssignableTo] = CASE WHEN [Code] IN (N'ACCESS_CARD', N'PHONE') THEN 1 ELSE 23 END,
                    [CollectAtExit] = 1;
                """);

            // Assets already handed out are held by an employee.
            migrationBuilder.Sql("UPDATE [ast].[Asset] SET [HolderKind] = 1 WHERE [AssignedEmployeeId] IS NOT NULL;");

            // Stock categories for tenants that already exist (new tenants get them from AssetSeeder).
            migrationBuilder.Sql("""
                INSERT INTO [ast].[Category] ([Id], [Code], [Name], [DepreciationYears], [RequiresSerial], [Module], [Tracking], [AssignableTo], [CollectAtExit], [TenantId], [IsActive], [IsDeleted], [CreatedBy], [CreatedDate])
                SELECT NEWID(), d.[Code], d.[Name], 0, 0, 2, 2, d.[AssignableTo], 0, t.[TenantId], 1, 0, '00000000-0000-0000-0000-000000000000', SYSUTCDATETIME()
                FROM (SELECT DISTINCT [TenantId] FROM [ast].[Category]) t
                CROSS JOIN (VALUES (N'STATIONERY', N'Stationery', 13), (N'PANTRY', N'Pantry supplies', 12)) AS d([Code], [Name], [AssignableTo])
                WHERE NOT EXISTS (SELECT 1 FROM [ast].[Category] c WHERE c.[TenantId] = t.[TenantId] AND c.[Code] = d.[Code]);
                """);

            migrationBuilder.SyncTenantRowLevelSecurity(TargetModel);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The policy names the new tables, so it goes first; it is restored below without them.
            migrationBuilder.DisableTenantRowLevelSecurity();

            migrationBuilder.DropForeignKey(
                name: "FK_Asset_Place_PlaceId",
                schema: "ast",
                table: "Asset");

            migrationBuilder.DropForeignKey(
                name: "FK_Asset_Place_StorePlaceId",
                schema: "ast",
                table: "Asset");

            migrationBuilder.DropTable(
                name: "StockMovement",
                schema: "ast");

            migrationBuilder.DropTable(
                name: "StockItem",
                schema: "ast");

            migrationBuilder.DropTable(
                name: "Place",
                schema: "ast");

            migrationBuilder.DropIndex(
                name: "IX_Asset_PlaceId",
                schema: "ast",
                table: "Asset");

            migrationBuilder.DropIndex(
                name: "IX_Asset_StorePlaceId",
                schema: "ast",
                table: "Asset");

            migrationBuilder.DropIndex(
                name: "IX_Asset_TenantId_Client",
                schema: "ast",
                table: "Asset");

            migrationBuilder.DropIndex(
                name: "IX_Asset_TenantId_Place",
                schema: "ast",
                table: "Asset");

            migrationBuilder.DropColumn(
                name: "AssignableTo",
                schema: "ast",
                table: "Category");

            migrationBuilder.DropColumn(
                name: "CollectAtExit",
                schema: "ast",
                table: "Category");

            migrationBuilder.DropColumn(
                name: "Module",
                schema: "ast",
                table: "Category");

            migrationBuilder.DropColumn(
                name: "TagPrefix",
                schema: "ast",
                table: "Category");

            migrationBuilder.DropColumn(
                name: "Tracking",
                schema: "ast",
                table: "Category");

            migrationBuilder.DropColumn(
                name: "Accessories",
                schema: "ast",
                table: "Asset");

            migrationBuilder.DropColumn(
                name: "AcknowledgedOn",
                schema: "ast",
                table: "Asset");

            migrationBuilder.DropColumn(
                name: "ClientId",
                schema: "ast",
                table: "Asset");

            migrationBuilder.DropColumn(
                name: "ClientSite",
                schema: "ast",
                table: "Asset");

            migrationBuilder.DropColumn(
                name: "ExpectedReturnOn",
                schema: "ast",
                table: "Asset");

            migrationBuilder.DropColumn(
                name: "HolderKind",
                schema: "ast",
                table: "Asset");

            migrationBuilder.DropColumn(
                name: "PlaceId",
                schema: "ast",
                table: "Asset");

            migrationBuilder.DropColumn(
                name: "ProjectId",
                schema: "ast",
                table: "Asset");

            migrationBuilder.DropColumn(
                name: "RepairDueOn",
                schema: "ast",
                table: "Asset");

            migrationBuilder.DropColumn(
                name: "RepairVendor",
                schema: "ast",
                table: "Asset");

            migrationBuilder.DropColumn(
                name: "StorePlaceId",
                schema: "ast",
                table: "Asset");

            migrationBuilder.SyncTenantRowLevelSecurity(new HelpdeskDesksTeamsApprovals().TargetModel);
        }
    }
}
