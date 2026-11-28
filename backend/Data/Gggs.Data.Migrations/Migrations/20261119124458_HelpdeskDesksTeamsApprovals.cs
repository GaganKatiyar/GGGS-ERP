using System;
using Gggs.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gggs.Data.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class HelpdeskDesksTeamsApprovals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte>(
                name: "Approval",
                schema: "hd",
                table: "Ticket",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)0);

            migrationBuilder.AddColumn<DateTime>(
                name: "ApprovalDecidedAt",
                schema: "hd",
                table: "Ticket",
                type: "datetime2(3)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ApprovalNote",
                schema: "hd",
                table: "Ticket",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ApproverEmployeeId",
                schema: "hd",
                table: "Ticket",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CcEmployeeIds",
                schema: "hd",
                table: "Ticket",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "FieldValuesJson",
                schema: "hd",
                table: "Ticket",
                type: "nvarchar(max)",
                maxLength: 8000,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PausedAt",
                schema: "hd",
                table: "Ticket",
                type: "datetime2(3)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PausedMinutes",
                schema: "hd",
                table: "Ticket",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "ProjectId",
                schema: "hd",
                table: "Ticket",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RaisedByEmployeeId",
                schema: "hd",
                table: "Ticket",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RequestTypeId",
                schema: "hd",
                table: "Ticket",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TeamId",
                schema: "hd",
                table: "Ticket",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Color",
                schema: "hd",
                table: "Category",
                type: "nvarchar(7)",
                maxLength: 7,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DefaultTeamId",
                schema: "hd",
                table: "Category",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Icon",
                schema: "hd",
                table: "Category",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Team",
                schema: "hd",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    LeadEmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Assignment = table.Column<byte>(type: "tinyint", nullable: false),
                    LastAssignedEmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    MemberEmployeeIds = table.Column<string>(type: "nvarchar(max)", nullable: false),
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
                    table.PrimaryKey("PK_Team", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                });

            migrationBuilder.CreateTable(
                name: "TicketAttachment",
                schema: "hd",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TicketId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UploadedByEmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    FileName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    StorageKey = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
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
                    table.PrimaryKey("PK_TicketAttachment", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.ForeignKey(
                        name: "FK_TicketAttachment_Ticket_TicketId",
                        column: x => x.TicketId,
                        principalSchema: "hd",
                        principalTable: "Ticket",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RequestType",
                schema: "hd",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    TeamId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Approval = table.Column<byte>(type: "tinyint", nullable: false),
                    ResponseHours = table.Column<int>(type: "int", nullable: true),
                    ResolutionHours = table.Column<int>(type: "int", nullable: true),
                    FieldsJson = table.Column<string>(type: "nvarchar(max)", maxLength: 8000, nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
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
                    table.PrimaryKey("PK_RequestType", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.ForeignKey(
                        name: "FK_RequestType_Category_CategoryId",
                        column: x => x.CategoryId,
                        principalSchema: "hd",
                        principalTable: "Category",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RequestType_Team_TeamId",
                        column: x => x.TeamId,
                        principalSchema: "hd",
                        principalTable: "Team",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Ticket_RequestTypeId",
                schema: "hd",
                table: "Ticket",
                column: "RequestTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_Ticket_TeamId",
                schema: "hd",
                table: "Ticket",
                column: "TeamId");

            migrationBuilder.CreateIndex(
                name: "IX_Ticket_TenantId_Approver",
                schema: "hd",
                table: "Ticket",
                columns: new[] { "TenantId", "ApproverEmployeeId" });

            migrationBuilder.CreateIndex(
                name: "IX_Category_DefaultTeamId",
                schema: "hd",
                table: "Category",
                column: "DefaultTeamId");

            migrationBuilder.CreateIndex(
                name: "IX_RequestType_CategoryId",
                schema: "hd",
                table: "RequestType",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_RequestType_TeamId",
                schema: "hd",
                table: "RequestType",
                column: "TeamId");

            migrationBuilder.CreateIndex(
                name: "UX_RequestType_TenantId_Category_Name",
                schema: "hd",
                table: "RequestType",
                columns: new[] { "TenantId", "CategoryId", "Name" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_RequestType_TenantId_Id",
                schema: "hd",
                table: "RequestType",
                columns: new[] { "TenantId", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "UX_Team_TenantId_Id",
                schema: "hd",
                table: "Team",
                columns: new[] { "TenantId", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "UX_Team_TenantId_Name",
                schema: "hd",
                table: "Team",
                columns: new[] { "TenantId", "Name" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_TicketAttachment_TenantId_Ticket",
                schema: "hd",
                table: "TicketAttachment",
                columns: new[] { "TenantId", "TicketId" });

            migrationBuilder.CreateIndex(
                name: "IX_TicketAttachment_TicketId",
                schema: "hd",
                table: "TicketAttachment",
                column: "TicketId");

            migrationBuilder.CreateIndex(
                name: "UX_TicketAttachment_TenantId_Id",
                schema: "hd",
                table: "TicketAttachment",
                columns: new[] { "TenantId", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.AddForeignKey(
                name: "FK_Category_Team_DefaultTeamId",
                schema: "hd",
                table: "Category",
                column: "DefaultTeamId",
                principalSchema: "hd",
                principalTable: "Team",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Ticket_RequestType_RequestTypeId",
                schema: "hd",
                table: "Ticket",
                column: "RequestTypeId",
                principalSchema: "hd",
                principalTable: "RequestType",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Ticket_Team_TeamId",
                schema: "hd",
                table: "Ticket",
                column: "TeamId",
                principalSchema: "hd",
                principalTable: "Team",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // Starter request types for the default desks of tenants that already exist (new tenants
            // get them from HelpdeskSeeder). Desks a tenant renamed or added keep none until set up.
            migrationBuilder.Sql("""
                INSERT INTO [hd].[RequestType] ([Id], [CategoryId], [Name], [Approval], [FieldsJson], [SortOrder], [TenantId], [IsActive], [IsDeleted], [CreatedBy], [CreatedDate])
                SELECT NEWID(), c.[Id], d.[Name], d.[Approval], d.[Fields], d.[SortOrder], c.[TenantId], 1, 0, '00000000-0000-0000-0000-000000000000', SYSUTCDATETIME()
                FROM [hd].[Category] c
                JOIN (VALUES
                    (N'IT', N'Laptop or hardware issue', 0, N'[{"label":"Asset tag","kind":"Text","required":false,"options":null}]', 1),
                    (N'IT', N'Software installation', 1, N'[{"label":"Software and version","kind":"Text","required":true,"options":null}]', 2),
                    (N'IT', N'Access to a system or repository', 2, N'[{"label":"System or repository","kind":"Text","required":true,"options":null},{"label":"Access level","kind":"Choice","required":true,"options":["Read","Write","Admin"]}]', 3),
                    (N'IT', N'VPN or remote access', 1, N'[]', 4),
                    (N'IT', N'Email and Office 365', 0, N'[]', 5),
                    (N'IT', N'Password reset', 0, N'[]', 6),
                    (N'IT', N'Other', 0, N'[]', 7),
                    (N'HR', N'Letter or certificate', 0, N'[{"label":"Letter type","kind":"Choice","required":true,"options":["Address proof","Employment","Salary","Visa"]},{"label":"Addressed to","kind":"Text","required":false,"options":null}]', 8),
                    (N'HR', N'Health insurance', 0, N'[]', 9),
                    (N'HR', N'Change of personal details', 0, N'[]', 10),
                    (N'HR', N'Other', 0, N'[]', 11),
                    (N'PAYROLL', N'Salary query', 0, N'[{"label":"Month","kind":"Month","required":true,"options":null}]', 12),
                    (N'PAYROLL', N'Income tax and declarations', 0, N'[]', 13),
                    (N'PAYROLL', N'Provident fund', 0, N'[]', 14),
                    (N'PAYROLL', N'Reimbursement', 1, N'[{"label":"Amount","kind":"Number","required":true,"options":null}]', 15),
                    (N'PAYROLL', N'Other', 0, N'[]', 16),
                    (N'ADMIN', N'Seating, furniture or electrical', 0, N'[{"label":"Floor and seat","kind":"Text","required":true,"options":null}]', 17),
                    (N'ADMIN', N'ID or access card', 0, N'[]', 18),
                    (N'ADMIN', N'Courier', 0, N'[]', 19),
                    (N'ADMIN', N'Travel booking', 1, N'[{"label":"From","kind":"Text","required":true,"options":null},{"label":"To","kind":"Text","required":true,"options":null},{"label":"Travel date","kind":"Date","required":true,"options":null}]', 20),
                    (N'ADMIN', N'Other', 0, N'[]', 21),
                    (N'GRIEVANCE', N'Workplace concern', 0, N'[]', 22)
                ) AS d([Code], [Name], [Approval], [Fields], [SortOrder]) ON d.[Code] = c.[Code]
                WHERE c.[IsDeleted] = 0
                  AND NOT EXISTS (SELECT 1 FROM [hd].[RequestType] t WHERE t.[CategoryId] = c.[Id]);
                """);

            migrationBuilder.SyncTenantRowLevelSecurity(TargetModel);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The policy names the new tables, so it goes first; it is restored below without them.
            migrationBuilder.DisableTenantRowLevelSecurity();

            migrationBuilder.DropForeignKey(
                name: "FK_Category_Team_DefaultTeamId",
                schema: "hd",
                table: "Category");

            migrationBuilder.DropForeignKey(
                name: "FK_Ticket_RequestType_RequestTypeId",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropForeignKey(
                name: "FK_Ticket_Team_TeamId",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropTable(
                name: "RequestType",
                schema: "hd");

            migrationBuilder.DropTable(
                name: "TicketAttachment",
                schema: "hd");

            migrationBuilder.DropTable(
                name: "Team",
                schema: "hd");

            migrationBuilder.DropIndex(
                name: "IX_Ticket_RequestTypeId",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropIndex(
                name: "IX_Ticket_TeamId",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropIndex(
                name: "IX_Ticket_TenantId_Approver",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropIndex(
                name: "IX_Category_DefaultTeamId",
                schema: "hd",
                table: "Category");

            migrationBuilder.DropColumn(
                name: "Approval",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropColumn(
                name: "ApprovalDecidedAt",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropColumn(
                name: "ApprovalNote",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropColumn(
                name: "ApproverEmployeeId",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropColumn(
                name: "CcEmployeeIds",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropColumn(
                name: "FieldValuesJson",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropColumn(
                name: "PausedAt",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropColumn(
                name: "PausedMinutes",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropColumn(
                name: "ProjectId",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropColumn(
                name: "RaisedByEmployeeId",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropColumn(
                name: "RequestTypeId",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropColumn(
                name: "TeamId",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropColumn(
                name: "Color",
                schema: "hd",
                table: "Category");

            migrationBuilder.DropColumn(
                name: "DefaultTeamId",
                schema: "hd",
                table: "Category");

            migrationBuilder.DropColumn(
                name: "Icon",
                schema: "hd",
                table: "Category");

            migrationBuilder.SyncTenantRowLevelSecurity(new ApplicationDropKindAndReason().TargetModel);
        }
    }
}
