using System;
using Gggs.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gggs.Data.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class RemoveTimesheets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Timesheets are gone (check-ins track project work now). What other modules kept about them goes too:
            // approvals waiting on a timesheet, the approval flow and delegations for timesheets, automations
            // started by an approved timesheet, the reminder template and every timesheet permission.
            migrationBuilder.Sql("""
                UPDATE [wf].[WorkflowTask] SET [IsDeleted] = 1
                WHERE [InstanceId] IN (SELECT [Id] FROM [wf].[WorkflowInstance] WHERE [SubjectType] = N'timesheet.submission');

                UPDATE [wf].[WorkflowInstance] SET [IsDeleted] = 1 WHERE [SubjectType] = N'timesheet.submission';
                UPDATE [wf].[WorkflowDefinition] SET [IsDeleted] = 1 WHERE [SubjectType] = N'timesheet.submission';
                UPDATE [wf].[Delegation] SET [IsDeleted] = 1 WHERE [SubjectType] = N'timesheet.submission';
                UPDATE [stu].[Automation] SET [IsDeleted] = 1 WHERE [TriggerCode] = N'timesheets.approved';
                UPDATE [ntf].[NotificationTemplate] SET [IsDeleted] = 1 WHERE [Code] LIKE N'timesheet.%';

                UPDATE [role]
                SET [Permissions] = COALESCE(
                    (SELECT N'[' + STRING_AGG(CONVERT(nvarchar(max), [grant].[value]), N',') + N']'
                     FROM OPENJSON([role].[Permissions]) AS [grant]
                     WHERE JSON_VALUE([grant].[value], '$.PermissionCode') NOT IN
                        (N'self.timesheet.submit', N'timesheet.entry.view', N'timesheet.entry.approve', N'timesheet.settings.manage')),
                    N'[]')
                FROM [iam].[Role] AS [role]
                WHERE [role].[Permissions] LIKE N'%timesheet.%';
                """);

            migrationBuilder.DisableTenantRowLevelSecurity();

            migrationBuilder.DropTable(
                name: "ProjectBilledHours",
                schema: "pfin");

            migrationBuilder.DropTable(
                name: "TimesheetApproval",
                schema: "ts");

            migrationBuilder.DropTable(
                name: "TimesheetEntry",
                schema: "ts");

            migrationBuilder.DropTable(
                name: "TimesheetSettings",
                schema: "ts");

            migrationBuilder.DropTable(
                name: "Timesheet",
                schema: "ts");

            migrationBuilder.DropColumn(
                name: "Tracking",
                schema: "prj",
                table: "Project");

            migrationBuilder.DropColumn(
                name: "OvertimeFromTimesheets",
                schema: "pay",
                table: "PayrollSettings");

            migrationBuilder.DropColumn(
                name: "OvertimeMultiplier",
                schema: "pay",
                table: "PayrollSettings");

            migrationBuilder.DropColumn(
                name: "DefaultTracking",
                schema: "prj",
                table: "CheckInSettings");
            migrationBuilder.Sql("IF SCHEMA_ID(N'ts') IS NOT NULL EXEC(N'DROP SCHEMA [ts]');");
            migrationBuilder.SyncTenantRowLevelSecurity(TargetModel);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Brings the tables and columns back empty: the timesheets themselves, and the clean-up above, are not restored.
            migrationBuilder.DisableTenantRowLevelSecurity();

            migrationBuilder.EnsureSchema(
                name: "ts");

            migrationBuilder.AddColumn<byte>(
                name: "Tracking",
                schema: "prj",
                table: "Project",
                type: "tinyint",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "OvertimeFromTimesheets",
                schema: "pay",
                table: "PayrollSettings",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "OvertimeMultiplier",
                schema: "pay",
                table: "PayrollSettings",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<byte>(
                name: "DefaultTracking",
                schema: "prj",
                table: "CheckInSettings",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)0);

            migrationBuilder.CreateTable(
                name: "ProjectBilledHours",
                schema: "pfin",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    DeletedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DeletedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    InvoiceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    LineId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ModifiedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ModifiedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ProjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TimesheetEntryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectBilledHours", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                });

            migrationBuilder.CreateTable(
                name: "Timesheet",
                schema: "ts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BillableHours = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Comment = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CorrectionCount = table.Column<int>(type: "int", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    DecidedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    DeletedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DeletedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    IsLate = table.Column<bool>(type: "bit", nullable: false),
                    LastCorrectionReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ModifiedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ModifiedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    SubmittedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TotalHours = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    WeekStart = table.Column<DateOnly>(type: "date", nullable: false),
                    WorkflowInstanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Timesheet", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                });

            migrationBuilder.CreateTable(
                name: "TimesheetSettings",
                schema: "ts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AllowHolidayEntries = table.Column<bool>(type: "bit", nullable: false),
                    AllowWeekendEntries = table.Column<bool>(type: "bit", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    DeletedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DeletedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    EnforceWeeklyMinimum = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    LockedThrough = table.Column<DateOnly>(type: "date", nullable: true),
                    MaxHoursPerDay = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    MinHoursPerDay = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    MinWeeklyHours = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    ModifiedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ModifiedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    RequireFromEveryone = table.Column<bool>(type: "bit", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true),
                    StandardHoursPerDay = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    SubmissionDeadlineDays = table.Column<int>(type: "int", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TimesheetSettings", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                });

            migrationBuilder.CreateTable(
                name: "TimesheetApproval",
                schema: "ts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BillableHours = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    DecidedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    DeletedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DeletedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Hours = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    ModifiedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ModifiedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    OwnerEmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ProjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    SubmittedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TimesheetId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WeekStart = table.Column<DateOnly>(type: "date", nullable: false),
                    WorkflowInstanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TimesheetApproval", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.ForeignKey(
                        name: "FK_TimesheetApproval_Timesheet_TimesheetId",
                        column: x => x.TimesheetId,
                        principalSchema: "ts",
                        principalTable: "Timesheet",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TimesheetEntry",
                schema: "ts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Activity = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ApprovalId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Category = table.Column<byte>(type: "tinyint", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    DeletedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DeletedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    EmployeeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Hours = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    ModifiedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ModifiedDate = table.Column<DateTime>(type: "datetime2(3)", nullable: true),
                    ProjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true),
                    TaskId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TimesheetId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TimesheetEntry", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                    table.ForeignKey(
                        name: "FK_TimesheetEntry_Timesheet_TimesheetId",
                        column: x => x.TimesheetId,
                        principalSchema: "ts",
                        principalTable: "Timesheet",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectBilledHours_TenantId_Invoice",
                schema: "pfin",
                table: "ProjectBilledHours",
                columns: new[] { "TenantId", "InvoiceId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectBilledHours_TenantId_Project",
                schema: "pfin",
                table: "ProjectBilledHours",
                columns: new[] { "TenantId", "ProjectId" });

            migrationBuilder.CreateIndex(
                name: "UX_ProjectBilledHours_TenantId_Entry",
                schema: "pfin",
                table: "ProjectBilledHours",
                columns: new[] { "TenantId", "TimesheetEntryId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_ProjectBilledHours_TenantId_Id",
                schema: "pfin",
                table: "ProjectBilledHours",
                columns: new[] { "TenantId", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "IX_Timesheet_TenantId_Week_Status",
                schema: "ts",
                table: "Timesheet",
                columns: new[] { "TenantId", "WeekStart", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_Timesheet_TenantId_Employee_Week",
                schema: "ts",
                table: "Timesheet",
                columns: new[] { "TenantId", "EmployeeId", "WeekStart" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Timesheet_TenantId_Id",
                schema: "ts",
                table: "Timesheet",
                columns: new[] { "TenantId", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "IX_TimesheetApproval_TenantId_Owner_Status",
                schema: "ts",
                table: "TimesheetApproval",
                columns: new[] { "TenantId", "OwnerEmployeeId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_TimesheetApproval_TenantId_Project_Status",
                schema: "ts",
                table: "TimesheetApproval",
                columns: new[] { "TenantId", "ProjectId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_TimesheetApproval_TimesheetId",
                schema: "ts",
                table: "TimesheetApproval",
                column: "TimesheetId");

            migrationBuilder.CreateIndex(
                name: "UX_TimesheetApproval_TenantId_Id",
                schema: "ts",
                table: "TimesheetApproval",
                columns: new[] { "TenantId", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "UX_TimesheetApproval_TenantId_Timesheet_Project",
                schema: "ts",
                table: "TimesheetApproval",
                columns: new[] { "TenantId", "TimesheetId", "ProjectId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_TimesheetEntry_TenantId_Employee_Date",
                schema: "ts",
                table: "TimesheetEntry",
                columns: new[] { "TenantId", "EmployeeId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_TimesheetEntry_TenantId_Project_Date",
                schema: "ts",
                table: "TimesheetEntry",
                columns: new[] { "TenantId", "ProjectId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_TimesheetEntry_TenantId_Timesheet",
                schema: "ts",
                table: "TimesheetEntry",
                columns: new[] { "TenantId", "TimesheetId" });

            migrationBuilder.CreateIndex(
                name: "IX_TimesheetEntry_TimesheetId",
                schema: "ts",
                table: "TimesheetEntry",
                column: "TimesheetId");

            migrationBuilder.CreateIndex(
                name: "UX_TimesheetEntry_TenantId_Id",
                schema: "ts",
                table: "TimesheetEntry",
                columns: new[] { "TenantId", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.CreateIndex(
                name: "UX_TimesheetSettings_TenantId",
                schema: "ts",
                table: "TimesheetSettings",
                column: "TenantId",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_TimesheetSettings_TenantId_Id",
                schema: "ts",
                table: "TimesheetSettings",
                columns: new[] { "TenantId", "Id" },
                unique: true)
                .Annotation("SqlServer:Clustered", true);

            migrationBuilder.SyncTenantRowLevelSecurity(new ProjectCheckIns().TargetModel);
        }
    }
}
