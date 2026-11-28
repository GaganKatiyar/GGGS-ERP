using System;
using Gggs.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gggs.Data.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class ProjectCheckIns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte>(
                name: "CheckInCadence",
                schema: "prj",
                table: "Project",
                type: "tinyint",
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "Tracking",
                schema: "prj",
                table: "Project",
                type: "tinyint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CheckInSettings",
                schema: "prj",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DefaultTracking = table.Column<byte>(type: "tinyint", nullable: false),
                    DefaultCadence = table.Column<byte>(type: "tinyint", nullable: false),
                    WeeklyDueDay = table.Column<byte>(type: "tinyint", nullable: false),
                    DueTime = table.Column<TimeOnly>(type: "time", nullable: false),
                    ReminderHoursBefore = table.Column<int>(type: "int", nullable: false),
                    FlagAfterMissed = table.Column<int>(type: "int", nullable: false),
                    ProjectsCanOverride = table.Column<bool>(type: "bit", nullable: false),
                    Reviewer = table.Column<byte>(type: "tinyint", nullable: false),
                    ReviewWithinDays = table.Column<int>(type: "int", nullable: false),
                    RatingRule = table.Column<byte>(type: "tinyint", nullable: false),
                    AskFit = table.Column<bool>(type: "bit", nullable: false),
                    FeedbackVisible = table.Column<bool>(type: "bit", nullable: false),
                    PrivateNotes = table.Column<bool>(type: "bit", nullable: false),
                    AskNext = table.Column<bool>(type: "bit", nullable: false),
                    AskBlockers = table.Column<bool>(type: "bit", nullable: false),
                    AskMood = table.Column<bool>(type: "bit", nullable: false),
                    AskWorkload = table.Column<bool>(type: "bit", nullable: false),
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
                    table.PrimaryKey("PK_CheckInSettings", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                });

            migrationBuilder.CreateTable(
                name: "ProjectCheckIn",
                schema: "prj",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Cadence = table.Column<byte>(type: "tinyint", nullable: false),
                    PeriodStart = table.Column<DateOnly>(type: "date", nullable: false),
                    PeriodEnd = table.Column<DateOnly>(type: "date", nullable: false),
                    Done = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    Next = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    Blockers = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    NeedsHelp = table.Column<bool>(type: "bit", nullable: false),
                    Mood = table.Column<int>(type: "int", nullable: true),
                    Workload = table.Column<byte>(type: "tinyint", nullable: true),
                    SubmittedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    SubmittedLate = table.Column<bool>(type: "bit", nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    ReviewedByEmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    Rating = table.Column<int>(type: "int", nullable: true),
                    Delivery = table.Column<int>(type: "int", nullable: true),
                    Quality = table.Column<int>(type: "int", nullable: true),
                    Communication = table.Column<int>(type: "int", nullable: true),
                    Ownership = table.Column<int>(type: "int", nullable: true),
                    Fit = table.Column<byte>(type: "tinyint", nullable: true),
                    Feedback = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    PrivateNote = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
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
                    table.PrimaryKey("PK_ProjectCheckIn", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.ForeignKey(
                        name: "FK_ProjectCheckIn_Project_ProjectId",
                        column: x => x.ProjectId,
                        principalSchema: "prj",
                        principalTable: "Project",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "UX_CheckInSettings_TenantId",
                schema: "prj",
                table: "CheckInSettings",
                column: "TenantId",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_CheckInSettings_TenantId_Id",
                schema: "prj",
                table: "CheckInSettings",
                columns: new[] { "TenantId", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "IX_ProjectCheckIn_ProjectId",
                schema: "prj",
                table: "ProjectCheckIn",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectCheckIn_TenantId_Employee",
                schema: "prj",
                table: "ProjectCheckIn",
                columns: new[] { "TenantId", "EmployeeId", "PeriodStart" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectCheckIn_TenantId_Status",
                schema: "prj",
                table: "ProjectCheckIn",
                columns: new[] { "TenantId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_ProjectCheckIn_TenantId_Id",
                schema: "prj",
                table: "ProjectCheckIn",
                columns: new[] { "TenantId", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "UX_ProjectCheckIn_TenantId_Period",
                schema: "prj",
                table: "ProjectCheckIn",
                columns: new[] { "TenantId", "ProjectId", "EmployeeId", "Cadence", "PeriodStart" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.SyncTenantRowLevelSecurity(TargetModel);

            // Everyone sends their own check-ins (every role carries self-service, like timesheets);
            // whoever runs projects reviews them, at the reach they run projects with.
            migrationBuilder.Sql("""
                UPDATE [iam].[Role]
                SET [Permissions] = JSON_MODIFY([Permissions], 'append $', JSON_QUERY(N'{"PermissionCode":"self.checkin.submit","Scope":1}'))
                WHERE [Permissions] LIKE N'%"self.timesheet.submit"%' AND [Permissions] NOT LIKE N'%"self.checkin.submit"%';

                UPDATE [role]
                SET [Permissions] = JSON_MODIFY([role].[Permissions], 'append $', JSON_QUERY(CONCAT(N'{"PermissionCode":"project.checkin.review","Scope":', [grant].[Scope], N'}')))
                FROM [iam].[Role] AS [role]
                CROSS APPLY (
                    SELECT TOP 1 JSON_VALUE([item].[value], '$.Scope') AS [Scope]
                    FROM OPENJSON([role].[Permissions]) AS [item]
                    WHERE JSON_VALUE([item].[value], '$.PermissionCode') = N'project.project.manage') AS [grant]
                WHERE [role].[Permissions] NOT LIKE N'%"project.checkin.review"%';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE [role]
                SET [Permissions] = COALESCE(
                    (SELECT N'[' + STRING_AGG(CONVERT(nvarchar(max), [grant].[value]), N',') + N']'
                     FROM OPENJSON([role].[Permissions]) AS [grant]
                     WHERE JSON_VALUE([grant].[value], '$.PermissionCode') NOT IN (N'self.checkin.submit', N'project.checkin.review')),
                    N'[]')
                FROM [iam].[Role] AS [role]
                WHERE [role].[Permissions] LIKE N'%.checkin.%';
                """);

            migrationBuilder.DisableTenantRowLevelSecurity();

            migrationBuilder.DropTable(
                name: "CheckInSettings",
                schema: "prj");

            migrationBuilder.DropTable(
                name: "ProjectCheckIn",
                schema: "prj");

            migrationBuilder.DropColumn(
                name: "CheckInCadence",
                schema: "prj",
                table: "Project");

            migrationBuilder.DropColumn(
                name: "Tracking",
                schema: "prj",
                table: "Project");

            migrationBuilder.SyncTenantRowLevelSecurity(new InvoiceCollection().TargetModel);
        }
    }
}
