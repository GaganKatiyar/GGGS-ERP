using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gggs.Data.Migrations.Migrations
{
    /// <summary>
    /// One installation, one customer: drops row-level security and every TenantId column (ADR-0014).
    /// <para>
    /// Refuses to run while any table still holds more than one organisation's rows: run
    /// infra/sql/keep-only-tenant.sql first. The foreign keys that point at a rebuilt primary key are
    /// set aside and put back, platform.TenantSetting becomes platform.OrganisationSetting with its rows,
    /// and stored file keys lose their "t-{tenant}/" folder (move the files to match). There is no Down:
    /// restore the backup taken before running it.
    /// </para>
    /// </summary>
    public partial class RemoveMultiTenancy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Stop unless every table holds one organisation's rows at most.
            migrationBuilder.Sql("""
                DECLARE @sql nvarchar(max) = N'';
                SELECT @sql = @sql + N'IF (SELECT COUNT(DISTINCT TenantId) FROM ' + QUOTENAME(SCHEMA_NAME(t.schema_id)) + N'.' + QUOTENAME(t.name)
                    + N') > 1 THROW 50001, N''' + SCHEMA_NAME(t.schema_id) + N'.' + t.name + N' holds more than one organisation; run infra/sql/keep-only-tenant.sql first.'', 1;' + CHAR(10)
                FROM sys.tables t JOIN sys.columns c ON c.object_id = t.object_id AND c.name = N'TenantId';
                EXEC sys.sp_executesql @sql;
                """);

            // Row-level security goes first: its policy refers to the columns about to be dropped.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'TenantIsolationPolicy')
                    DROP SECURITY POLICY security.TenantIsolationPolicy;
                IF OBJECT_ID(N'security.fn_TenantAccessPredicate') IS NOT NULL
                    DROP FUNCTION security.fn_TenantAccessPredicate;
                """);
            migrationBuilder.Sql("""
                IF SCHEMA_ID(N'security') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.objects WHERE schema_id = SCHEMA_ID(N'security'))
                    DROP SCHEMA security;
                """);
            migrationBuilder.Sql("""
                IF DATABASE_PRINCIPAL_ID(N'rls_bypass') IS NOT NULL
                BEGIN
                    DECLARE @members nvarchar(max) = N'';
                    SELECT @members = @members + N'ALTER ROLE rls_bypass DROP MEMBER ' + QUOTENAME(USER_NAME(member_principal_id)) + N';'
                    FROM sys.database_role_members WHERE role_principal_id = DATABASE_PRINCIPAL_ID(N'rls_bypass');
                    EXEC sys.sp_executesql @members;
                    DROP ROLE rls_bypass;
                END
                """);

            // A primary key cannot be rebuilt while foreign keys point at it: keep their definitions
            // in a work table, drop them, and put them back once the keys are rebuilt.
            migrationBuilder.Sql("""
                CREATE TABLE dbo.__GggsForeignKeyRebuild (Name sysname NOT NULL, DropSql nvarchar(max) NOT NULL, CreateSql nvarchar(max) NOT NULL);
                """);
            migrationBuilder.Sql("""
                INSERT INTO dbo.__GggsForeignKeyRebuild (Name, DropSql, CreateSql)
                SELECT fk.name,
                    N'ALTER TABLE ' + QUOTENAME(SCHEMA_NAME(child.schema_id)) + N'.' + QUOTENAME(child.name) + N' DROP CONSTRAINT ' + QUOTENAME(fk.name) + N';',
                    N'ALTER TABLE ' + QUOTENAME(SCHEMA_NAME(child.schema_id)) + N'.' + QUOTENAME(child.name)
                        + N' WITH CHECK ADD CONSTRAINT ' + QUOTENAME(fk.name) + N' FOREIGN KEY ('
                        + (SELECT STRING_AGG(QUOTENAME(c.name), N', ') WITHIN GROUP (ORDER BY fkc.constraint_column_id)
                           FROM sys.foreign_key_columns fkc JOIN sys.columns c ON c.object_id = fkc.parent_object_id AND c.column_id = fkc.parent_column_id
                           WHERE fkc.constraint_object_id = fk.object_id)
                        + N') REFERENCES ' + QUOTENAME(SCHEMA_NAME(parent.schema_id)) + N'.' + QUOTENAME(parent.name) + N' ('
                        + (SELECT STRING_AGG(QUOTENAME(c.name), N', ') WITHIN GROUP (ORDER BY fkc.constraint_column_id)
                           FROM sys.foreign_key_columns fkc JOIN sys.columns c ON c.object_id = fkc.referenced_object_id AND c.column_id = fkc.referenced_column_id
                           WHERE fkc.constraint_object_id = fk.object_id)
                        + N') ON DELETE ' + REPLACE(fk.delete_referential_action_desc, N'_', N' ')
                        + N' ON UPDATE ' + REPLACE(fk.update_referential_action_desc, N'_', N' ') + N';'
                FROM sys.foreign_keys fk
                JOIN sys.tables child ON child.object_id = fk.parent_object_id
                JOIN sys.tables parent ON parent.object_id = fk.referenced_object_id
                WHERE EXISTS (SELECT 1 FROM sys.columns c WHERE c.object_id = parent.object_id AND c.name = N'TenantId');
                """);
            migrationBuilder.Sql("""
                DECLARE @drop nvarchar(max) = N'';
                SELECT @drop = @drop + DropSql + CHAR(10) FROM dbo.__GggsForeignKeyRebuild;
                EXEC sys.sp_executesql @drop;
                """);

            // The organisation's settings keep their rows: renamed rather than dropped and created.
            migrationBuilder.DropIndex(name: "UX_TenantSetting_TenantId_Module_Key", schema: "platform", table: "TenantSetting");
            migrationBuilder.DropIndex(name: "UX_TenantSetting_TenantId_Id", schema: "platform", table: "TenantSetting");
            migrationBuilder.DropPrimaryKey(name: "PK_TenantSetting", schema: "platform", table: "TenantSetting");
            migrationBuilder.DropColumn(name: "TenantId", schema: "platform", table: "TenantSetting");
            migrationBuilder.RenameTable(name: "TenantSetting", schema: "platform", newName: "OrganisationSetting", newSchema: "platform");
            migrationBuilder.AddPrimaryKey(name: "PK_OrganisationSetting", schema: "platform", table: "OrganisationSetting", column: "Id");

            migrationBuilder.DropPrimaryKey(
                name: "PK_WorkforcePlanLine",
                schema: "wfp",
                table: "WorkforcePlanLine");

            migrationBuilder.DropIndex(
                name: "IX_WorkforcePlanLine_TenantId_Plan",
                schema: "wfp",
                table: "WorkforcePlanLine");

            migrationBuilder.DropIndex(
                name: "UX_WorkforcePlanLine_TenantId_Id",
                schema: "wfp",
                table: "WorkforcePlanLine");

            migrationBuilder.DropPrimaryKey(
                name: "PK_WorkforcePlan",
                schema: "wfp",
                table: "WorkforcePlan");

            migrationBuilder.DropIndex(
                name: "IX_WorkforcePlan_TenantId_Year",
                schema: "wfp",
                table: "WorkforcePlan");

            migrationBuilder.DropIndex(
                name: "UX_WorkforcePlan_TenantId_Id",
                schema: "wfp",
                table: "WorkforcePlan");

            migrationBuilder.DropPrimaryKey(
                name: "PK_WorkflowTask",
                schema: "wf",
                table: "WorkflowTask");

            migrationBuilder.DropIndex(
                name: "IX_WorkflowTask_TenantId_Assignee_Status",
                schema: "wf",
                table: "WorkflowTask");

            migrationBuilder.DropIndex(
                name: "IX_WorkflowTask_TenantId_InstanceId",
                schema: "wf",
                table: "WorkflowTask");

            migrationBuilder.DropIndex(
                name: "IX_WorkflowTask_TenantId_Status_DueDate",
                schema: "wf",
                table: "WorkflowTask");

            migrationBuilder.DropIndex(
                name: "UX_WorkflowTask_TenantId_Id",
                schema: "wf",
                table: "WorkflowTask");

            migrationBuilder.DropPrimaryKey(
                name: "PK_WorkflowInstance",
                schema: "wf",
                table: "WorkflowInstance");

            migrationBuilder.DropIndex(
                name: "IX_WorkflowInstance_TenantId_Requester",
                schema: "wf",
                table: "WorkflowInstance");

            migrationBuilder.DropIndex(
                name: "IX_WorkflowInstance_TenantId_Status",
                schema: "wf",
                table: "WorkflowInstance");

            migrationBuilder.DropIndex(
                name: "UX_WorkflowInstance_TenantId_Id",
                schema: "wf",
                table: "WorkflowInstance");

            migrationBuilder.DropIndex(
                name: "UX_WorkflowInstance_TenantId_Subject_Open",
                schema: "wf",
                table: "WorkflowInstance");

            migrationBuilder.DropPrimaryKey(
                name: "PK_WorkflowDefinition",
                schema: "wf",
                table: "WorkflowDefinition");

            migrationBuilder.DropIndex(
                name: "UX_WorkflowDefinition_TenantId_Code",
                schema: "wf",
                table: "WorkflowDefinition");

            migrationBuilder.DropIndex(
                name: "UX_WorkflowDefinition_TenantId_Id",
                schema: "wf",
                table: "WorkflowDefinition");

            migrationBuilder.DropIndex(
                name: "UX_WorkflowDefinition_TenantId_SubjectType_Active",
                schema: "wf",
                table: "WorkflowDefinition");

            migrationBuilder.DropPrimaryKey(
                name: "PK_WorkflowAction",
                schema: "wf",
                table: "WorkflowAction");

            migrationBuilder.DropIndex(
                name: "IX_WorkflowAction_InstanceId",
                schema: "wf",
                table: "WorkflowAction");

            migrationBuilder.DropIndex(
                name: "IX_WorkflowAction_TenantId_InstanceId",
                schema: "wf",
                table: "WorkflowAction");

            migrationBuilder.DropIndex(
                name: "UX_WorkflowAction_TenantId_Id",
                schema: "wf",
                table: "WorkflowAction");

            migrationBuilder.DropPrimaryKey(
                name: "PK_VariablePayAward",
                schema: "comp",
                table: "VariablePayAward");

            migrationBuilder.DropIndex(
                name: "IX_VariablePayAward_TenantId_Employee_Month",
                schema: "comp",
                table: "VariablePayAward");

            migrationBuilder.DropIndex(
                name: "UX_VariablePayAward_TenantId_Id",
                schema: "comp",
                table: "VariablePayAward");

            migrationBuilder.DropPrimaryKey(
                name: "PK_UserRole",
                schema: "iam",
                table: "UserRole");

            migrationBuilder.DropIndex(
                name: "IX_UserRole_TenantId_RoleId",
                schema: "iam",
                table: "UserRole");

            migrationBuilder.DropIndex(
                name: "IX_UserRole_TenantId_UserId",
                schema: "iam",
                table: "UserRole");

            migrationBuilder.DropIndex(
                name: "UX_UserRole_Assignment",
                schema: "iam",
                table: "UserRole");

            migrationBuilder.DropIndex(
                name: "UX_UserRole_TenantId_Id",
                schema: "iam",
                table: "UserRole");

            migrationBuilder.DropPrimaryKey(
                name: "PK_User",
                schema: "iam",
                table: "User");

            migrationBuilder.DropIndex(
                name: "UX_User_TenantId_EmployeeId",
                schema: "iam",
                table: "User");

            migrationBuilder.DropIndex(
                name: "UX_User_TenantId_Id",
                schema: "iam",
                table: "User");

            migrationBuilder.DropIndex(
                name: "UX_User_TenantId_NormalizedEmail",
                schema: "iam",
                table: "User");

            migrationBuilder.DropPrimaryKey(
                name: "PK_TravelRequest",
                schema: "exp",
                table: "TravelRequest");

            migrationBuilder.DropIndex(
                name: "IX_TravelRequest_TenantId_Employee",
                schema: "exp",
                table: "TravelRequest");

            migrationBuilder.DropIndex(
                name: "UX_TravelRequest_TenantId_Id",
                schema: "exp",
                table: "TravelRequest");

            migrationBuilder.DropIndex(
                name: "UX_TravelRequest_TenantId_Number",
                schema: "exp",
                table: "TravelRequest");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ToolCall",
                schema: "ai",
                table: "ToolCall");

            migrationBuilder.DropIndex(
                name: "IX_ToolCall_TenantId_Conversation",
                schema: "ai",
                table: "ToolCall");

            migrationBuilder.DropIndex(
                name: "UX_ToolCall_TenantId_Id",
                schema: "ai",
                table: "ToolCall");

            migrationBuilder.DropPrimaryKey(
                name: "PK_TicketSla",
                schema: "prj",
                table: "TicketSla");

            migrationBuilder.DropIndex(
                name: "IX_TicketSla_TenantId_Project",
                schema: "prj",
                table: "TicketSla");

            migrationBuilder.DropIndex(
                name: "IX_TicketSla_TenantId_Sweep",
                schema: "prj",
                table: "TicketSla");

            migrationBuilder.DropIndex(
                name: "UX_TicketSla_TenantId_Id",
                schema: "prj",
                table: "TicketSla");

            migrationBuilder.DropIndex(
                name: "UX_TicketSla_TenantId_Task",
                schema: "prj",
                table: "TicketSla");

            migrationBuilder.DropPrimaryKey(
                name: "PK_TicketComment",
                schema: "hd",
                table: "TicketComment");

            migrationBuilder.DropIndex(
                name: "IX_TicketComment_TenantId_Ticket",
                schema: "hd",
                table: "TicketComment");

            migrationBuilder.DropIndex(
                name: "UX_TicketComment_TenantId_Id",
                schema: "hd",
                table: "TicketComment");

            migrationBuilder.DropPrimaryKey(
                name: "PK_TicketAttachment",
                schema: "hd",
                table: "TicketAttachment");

            migrationBuilder.DropIndex(
                name: "IX_TicketAttachment_TenantId_Ticket",
                schema: "hd",
                table: "TicketAttachment");

            migrationBuilder.DropIndex(
                name: "UX_TicketAttachment_TenantId_Id",
                schema: "hd",
                table: "TicketAttachment");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Ticket",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropIndex(
                name: "IX_Ticket_TenantId_Approver",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropIndex(
                name: "IX_Ticket_TenantId_Assignee",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropIndex(
                name: "IX_Ticket_TenantId_Requester",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropIndex(
                name: "IX_Ticket_TenantId_Status",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropIndex(
                name: "UX_Ticket_TenantId_Id",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropIndex(
                name: "UX_Ticket_TenantId_Number",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Template",
                schema: "onb",
                table: "Template");

            migrationBuilder.DropIndex(
                name: "UX_Template_TenantId_Id",
                schema: "onb",
                table: "Template");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Team",
                schema: "hd",
                table: "Team");

            migrationBuilder.DropIndex(
                name: "UX_Team_TenantId_Id",
                schema: "hd",
                table: "Team");

            migrationBuilder.DropIndex(
                name: "UX_Team_TenantId_Name",
                schema: "hd",
                table: "Team");

            migrationBuilder.DropPrimaryKey(
                name: "PK_TaxDeclaration",
                schema: "pay",
                table: "TaxDeclaration");

            migrationBuilder.DropIndex(
                name: "UX_TaxDeclaration_TenantId_Employee_Year",
                schema: "pay",
                table: "TaxDeclaration");

            migrationBuilder.DropIndex(
                name: "UX_TaxDeclaration_TenantId_Id",
                schema: "pay",
                table: "TaxDeclaration");

            migrationBuilder.DropPrimaryKey(
                name: "PK_TaskWatcher",
                schema: "prj",
                table: "TaskWatcher");

            migrationBuilder.DropIndex(
                name: "UX_TaskWatcher_TenantId_Id",
                schema: "prj",
                table: "TaskWatcher");

            migrationBuilder.DropIndex(
                name: "UX_TaskWatcher_TenantId_Task_Employee",
                schema: "prj",
                table: "TaskWatcher");

            migrationBuilder.DropPrimaryKey(
                name: "PK_TaskSavedView",
                schema: "prj",
                table: "TaskSavedView");

            migrationBuilder.DropIndex(
                name: "IX_TaskSavedView_TenantId_Project_Owner",
                schema: "prj",
                table: "TaskSavedView");

            migrationBuilder.DropIndex(
                name: "UX_TaskSavedView_TenantId_Id",
                schema: "prj",
                table: "TaskSavedView");

            migrationBuilder.DropPrimaryKey(
                name: "PK_TaskDependency",
                schema: "prj",
                table: "TaskDependency");

            migrationBuilder.DropIndex(
                name: "IX_TaskDependency_PredecessorTaskId",
                schema: "prj",
                table: "TaskDependency");

            migrationBuilder.DropIndex(
                name: "UX_TaskDependency_TenantId_Id",
                schema: "prj",
                table: "TaskDependency");

            migrationBuilder.DropIndex(
                name: "UX_TaskDependency_TenantId_Pair",
                schema: "prj",
                table: "TaskDependency");

            migrationBuilder.DropPrimaryKey(
                name: "PK_TaskComment",
                schema: "prj",
                table: "TaskComment");

            migrationBuilder.DropIndex(
                name: "IX_TaskComment_TenantId_Task",
                schema: "prj",
                table: "TaskComment");

            migrationBuilder.DropIndex(
                name: "UX_TaskComment_TenantId_Id",
                schema: "prj",
                table: "TaskComment");

            migrationBuilder.DropPrimaryKey(
                name: "PK_TaskCodeLink",
                schema: "prj",
                table: "TaskCodeLink");

            migrationBuilder.DropIndex(
                name: "UX_TaskCodeLink_TenantId_Id",
                schema: "prj",
                table: "TaskCodeLink");

            migrationBuilder.DropIndex(
                name: "UX_TaskCodeLink_TenantId_Task_External",
                schema: "prj",
                table: "TaskCodeLink");

            migrationBuilder.DropPrimaryKey(
                name: "PK_TaskActivity",
                schema: "prj",
                table: "TaskActivity");

            migrationBuilder.DropIndex(
                name: "IX_TaskActivity_TenantId_Task_At",
                schema: "prj",
                table: "TaskActivity");

            migrationBuilder.DropIndex(
                name: "UX_TaskActivity_TenantId_Id",
                schema: "prj",
                table: "TaskActivity");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Task",
                schema: "onb",
                table: "Task");

            migrationBuilder.DropIndex(
                name: "IX_Task_TenantId_Assignee_Status",
                schema: "onb",
                table: "Task");

            migrationBuilder.DropIndex(
                name: "IX_Task_TenantId_Case",
                schema: "onb",
                table: "Task");

            migrationBuilder.DropIndex(
                name: "UX_Task_TenantId_Id",
                schema: "onb",
                table: "Task");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Target",
                schema: "crm",
                table: "Target");

            migrationBuilder.DropIndex(
                name: "UX_Target_TenantId_Id",
                schema: "crm",
                table: "Target");

            migrationBuilder.DropIndex(
                name: "UX_Target_TenantId_Quarter_Owner",
                schema: "crm",
                table: "Target");

            migrationBuilder.DropPrimaryKey(
                name: "PK_TalentAssessment",
                schema: "car",
                table: "TalentAssessment");

            migrationBuilder.DropIndex(
                name: "IX_TalentAssessment_TenantId_Employee_On",
                schema: "car",
                table: "TalentAssessment");

            migrationBuilder.DropIndex(
                name: "UX_TalentAssessment_TenantId_Id",
                schema: "car",
                table: "TalentAssessment");

            migrationBuilder.DropPrimaryKey(
                name: "PK_SurveyResponse",
                schema: "eng",
                table: "SurveyResponse");

            migrationBuilder.DropIndex(
                name: "IX_SurveyResponse_TenantId_Survey",
                schema: "eng",
                table: "SurveyResponse");

            migrationBuilder.DropIndex(
                name: "UX_SurveyResponse_TenantId_Id",
                schema: "eng",
                table: "SurveyResponse");

            migrationBuilder.DropPrimaryKey(
                name: "PK_SurveyInvitation",
                schema: "eng",
                table: "SurveyInvitation");

            migrationBuilder.DropIndex(
                name: "IX_SurveyInvitation_SurveyId",
                schema: "eng",
                table: "SurveyInvitation");

            migrationBuilder.DropIndex(
                name: "IX_SurveyInvitation_TenantId_Employee",
                schema: "eng",
                table: "SurveyInvitation");

            migrationBuilder.DropIndex(
                name: "UX_SurveyInvitation_TenantId_Id",
                schema: "eng",
                table: "SurveyInvitation");

            migrationBuilder.DropIndex(
                name: "UX_SurveyInvitation_TenantId_Survey_Employee",
                schema: "eng",
                table: "SurveyInvitation");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Survey",
                schema: "eng",
                table: "Survey");

            migrationBuilder.DropIndex(
                name: "IX_Survey_TenantId_Status",
                schema: "eng",
                table: "Survey");

            migrationBuilder.DropIndex(
                name: "UX_Survey_TenantId_Id",
                schema: "eng",
                table: "Survey");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Suppression",
                schema: "crm",
                table: "Suppression");

            migrationBuilder.DropIndex(
                name: "UX_Suppression_TenantId_Id",
                schema: "crm",
                table: "Suppression");

            migrationBuilder.DropIndex(
                name: "UX_Suppression_TenantId_Value",
                schema: "crm",
                table: "Suppression");

            migrationBuilder.DropPrimaryKey(
                name: "PK_SuccessionPlan",
                schema: "car",
                table: "SuccessionPlan");

            migrationBuilder.DropIndex(
                name: "UX_SuccessionPlan_TenantId_Id",
                schema: "car",
                table: "SuccessionPlan");

            migrationBuilder.DropPrimaryKey(
                name: "PK_StockMovement",
                schema: "ast",
                table: "StockMovement");

            migrationBuilder.DropIndex(
                name: "IX_StockMovement_TenantId_Item",
                schema: "ast",
                table: "StockMovement");

            migrationBuilder.DropIndex(
                name: "UX_StockMovement_TenantId_Id",
                schema: "ast",
                table: "StockMovement");

            migrationBuilder.DropPrimaryKey(
                name: "PK_StockItem",
                schema: "ast",
                table: "StockItem");

            migrationBuilder.DropIndex(
                name: "IX_StockItem_StorePlaceId",
                schema: "ast",
                table: "StockItem");

            migrationBuilder.DropIndex(
                name: "UX_StockItem_TenantId_Id",
                schema: "ast",
                table: "StockItem");

            migrationBuilder.DropIndex(
                name: "UX_StockItem_TenantId_Store_Name",
                schema: "ast",
                table: "StockItem");

            migrationBuilder.DropPrimaryKey(
                name: "PK_StatutoryRule",
                schema: "cmp",
                table: "StatutoryRule");

            migrationBuilder.DropIndex(
                name: "IX_StatutoryRule_TenantId_Type_State",
                schema: "cmp",
                table: "StatutoryRule");

            migrationBuilder.DropIndex(
                name: "UX_StatutoryRule_TenantId_Code_Version",
                schema: "cmp",
                table: "StatutoryRule");

            migrationBuilder.DropIndex(
                name: "UX_StatutoryRule_TenantId_Id",
                schema: "cmp",
                table: "StatutoryRule");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Stage",
                schema: "crm",
                table: "Stage");

            migrationBuilder.DropIndex(
                name: "IX_Stage_TenantId_SortOrder",
                schema: "crm",
                table: "Stage");

            migrationBuilder.DropIndex(
                name: "UX_Stage_TenantId_Id",
                schema: "crm",
                table: "Stage");

            migrationBuilder.DropPrimaryKey(
                name: "PK_SsoProvider",
                schema: "iam",
                table: "SsoProvider");

            migrationBuilder.DropIndex(
                name: "UX_SsoProvider_Key",
                schema: "iam",
                table: "SsoProvider");

            migrationBuilder.DropIndex(
                name: "UX_SsoProvider_TenantId_Id",
                schema: "iam",
                table: "SsoProvider");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Sprint",
                schema: "prj",
                table: "Sprint");

            migrationBuilder.DropIndex(
                name: "UX_Sprint_TenantId_Id",
                schema: "prj",
                table: "Sprint");

            migrationBuilder.DropIndex(
                name: "UX_Sprint_TenantId_Project_Active",
                schema: "prj",
                table: "Sprint");

            migrationBuilder.DropPrimaryKey(
                name: "PK_SmsMessage",
                schema: "ntf",
                table: "SmsMessage");

            migrationBuilder.DropIndex(
                name: "IX_SmsMessage_TenantId_Created",
                schema: "ntf",
                table: "SmsMessage");

            migrationBuilder.DropIndex(
                name: "UX_SmsMessage_TenantId_Id",
                schema: "ntf",
                table: "SmsMessage");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Skill",
                schema: "skl",
                table: "Skill");

            migrationBuilder.DropIndex(
                name: "UX_Skill_TenantId_Code",
                schema: "skl",
                table: "Skill");

            migrationBuilder.DropIndex(
                name: "UX_Skill_TenantId_Id",
                schema: "skl",
                table: "Skill");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ShowCause",
                schema: "sep",
                table: "ShowCause");

            migrationBuilder.DropIndex(
                name: "IX_ShowCause_TenantId_Employee",
                schema: "sep",
                table: "ShowCause");

            migrationBuilder.DropIndex(
                name: "IX_ShowCause_TenantId_Status",
                schema: "sep",
                table: "ShowCause");

            migrationBuilder.DropIndex(
                name: "UX_ShowCause_TenantId_Id",
                schema: "sep",
                table: "ShowCause");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ShiftSwapRequest",
                schema: "shf",
                table: "ShiftSwapRequest");

            migrationBuilder.DropIndex(
                name: "IX_ShiftSwapRequest_TenantId_Requester",
                schema: "shf",
                table: "ShiftSwapRequest");

            migrationBuilder.DropIndex(
                name: "UX_ShiftSwapRequest_TenantId_Id",
                schema: "shf",
                table: "ShiftSwapRequest");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ShiftAssignment",
                schema: "shf",
                table: "ShiftAssignment");

            migrationBuilder.DropIndex(
                name: "IX_ShiftAssignment_TenantId_Employee",
                schema: "shf",
                table: "ShiftAssignment");

            migrationBuilder.DropIndex(
                name: "UX_ShiftAssignment_TenantId_Id",
                schema: "shf",
                table: "ShiftAssignment");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Shift",
                schema: "shf",
                table: "Shift");

            migrationBuilder.DropIndex(
                name: "UX_Shift_TenantId_Code",
                schema: "shf",
                table: "Shift");

            migrationBuilder.DropIndex(
                name: "UX_Shift_TenantId_Default",
                schema: "shf",
                table: "Shift");

            migrationBuilder.DropIndex(
                name: "UX_Shift_TenantId_Id",
                schema: "shf",
                table: "Shift");

            migrationBuilder.DropPrimaryKey(
                name: "PK_SettlementLine",
                schema: "sep",
                table: "SettlementLine");

            migrationBuilder.DropIndex(
                name: "IX_SettlementLine_TenantId_Settlement",
                schema: "sep",
                table: "SettlementLine");

            migrationBuilder.DropIndex(
                name: "UX_SettlementLine_TenantId_Id",
                schema: "sep",
                table: "SettlementLine");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Settlement",
                schema: "sep",
                table: "Settlement");

            migrationBuilder.DropIndex(
                name: "IX_Settlement_CaseId",
                schema: "sep",
                table: "Settlement");

            migrationBuilder.DropIndex(
                name: "UX_Settlement_TenantId_Case",
                schema: "sep",
                table: "Settlement");

            migrationBuilder.DropIndex(
                name: "UX_Settlement_TenantId_Id",
                schema: "sep",
                table: "Settlement");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Settings",
                schema: "rwd",
                table: "Settings");

            migrationBuilder.DropIndex(
                name: "UX_Settings_TenantId",
                schema: "rwd",
                table: "Settings");

            migrationBuilder.DropIndex(
                name: "UX_Settings_TenantId_Id",
                schema: "rwd",
                table: "Settings");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Settings",
                schema: "onb",
                table: "Settings");

            migrationBuilder.DropIndex(
                name: "UX_Settings_TenantId",
                schema: "onb",
                table: "Settings");

            migrationBuilder.DropIndex(
                name: "UX_Settings_TenantId_Id",
                schema: "onb",
                table: "Settings");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Settings",
                schema: "crm",
                table: "Settings");

            migrationBuilder.DropIndex(
                name: "UX_CrmSettings_TenantId",
                schema: "crm",
                table: "Settings");

            migrationBuilder.DropIndex(
                name: "UX_Settings_TenantId_Id",
                schema: "crm",
                table: "Settings");

            migrationBuilder.DropPrimaryKey(
                name: "PK_SequenceEnrollment",
                schema: "crm",
                table: "SequenceEnrollment");

            migrationBuilder.DropIndex(
                name: "IX_SequenceEnrollment_TenantId_Lead",
                schema: "crm",
                table: "SequenceEnrollment");

            migrationBuilder.DropIndex(
                name: "IX_SequenceEnrollment_TenantId_Status",
                schema: "crm",
                table: "SequenceEnrollment");

            migrationBuilder.DropIndex(
                name: "UX_SequenceEnrollment_TenantId_Id",
                schema: "crm",
                table: "SequenceEnrollment");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Sequence",
                schema: "crm",
                table: "Sequence");

            migrationBuilder.DropIndex(
                name: "UX_Sequence_TenantId_Id",
                schema: "crm",
                table: "Sequence");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ScoringRule",
                schema: "crm",
                table: "ScoringRule");

            migrationBuilder.DropIndex(
                name: "IX_ScoringRule_TenantId_SortOrder",
                schema: "crm",
                table: "ScoringRule");

            migrationBuilder.DropIndex(
                name: "UX_ScoringRule_TenantId_Id",
                schema: "crm",
                table: "ScoringRule");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Scorecard",
                schema: "rec",
                table: "Scorecard");

            migrationBuilder.DropIndex(
                name: "IX_Scorecard_InterviewId",
                schema: "rec",
                table: "Scorecard");

            migrationBuilder.DropIndex(
                name: "IX_Scorecard_TenantId_Application",
                schema: "rec",
                table: "Scorecard");

            migrationBuilder.DropIndex(
                name: "UX_Scorecard_TenantId_Id",
                schema: "rec",
                table: "Scorecard");

            migrationBuilder.DropIndex(
                name: "UX_Scorecard_TenantId_Interview_Interviewer",
                schema: "rec",
                table: "Scorecard");

            migrationBuilder.DropPrimaryKey(
                name: "PK_SalaryStructure",
                schema: "pay",
                table: "SalaryStructure");

            migrationBuilder.DropIndex(
                name: "UX_SalaryStructure_TenantId_Code",
                schema: "pay",
                table: "SalaryStructure");

            migrationBuilder.DropIndex(
                name: "UX_SalaryStructure_TenantId_Id",
                schema: "pay",
                table: "SalaryStructure");

            migrationBuilder.DropPrimaryKey(
                name: "PK_SalaryComponent",
                schema: "pay",
                table: "SalaryComponent");

            migrationBuilder.DropIndex(
                name: "UX_SalaryComponent_TenantId_Code",
                schema: "pay",
                table: "SalaryComponent");

            migrationBuilder.DropIndex(
                name: "UX_SalaryComponent_TenantId_Id",
                schema: "pay",
                table: "SalaryComponent");

            migrationBuilder.DropPrimaryKey(
                name: "PK_SalaryBand",
                schema: "comp",
                table: "SalaryBand");

            migrationBuilder.DropIndex(
                name: "UX_SalaryBand_TenantId_Id",
                schema: "comp",
                table: "SalaryBand");

            migrationBuilder.DropIndex(
                name: "UX_SalaryBand_TenantId_Level_Currency_From",
                schema: "comp",
                table: "SalaryBand");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Rule",
                schema: "rwd",
                table: "Rule");

            migrationBuilder.DropIndex(
                name: "UX_Rule_TenantId_Id",
                schema: "rwd",
                table: "Rule");

            migrationBuilder.DropPrimaryKey(
                name: "PK_RosterOverride",
                schema: "shf",
                table: "RosterOverride");

            migrationBuilder.DropIndex(
                name: "UX_RosterOverride_TenantId_Employee_Date",
                schema: "shf",
                table: "RosterOverride");

            migrationBuilder.DropIndex(
                name: "UX_RosterOverride_TenantId_Id",
                schema: "shf",
                table: "RosterOverride");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Role",
                schema: "org",
                table: "Role");

            migrationBuilder.DropIndex(
                name: "UX_Role_TenantId_Code",
                schema: "org",
                table: "Role");

            migrationBuilder.DropIndex(
                name: "UX_Role_TenantId_Id",
                schema: "org",
                table: "Role");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Role",
                schema: "iam",
                table: "Role");

            migrationBuilder.DropIndex(
                name: "UX_Role_TenantId_Id",
                schema: "iam",
                table: "Role");

            migrationBuilder.DropIndex(
                name: "UX_Role_TenantId_NormalizedName",
                schema: "iam",
                table: "Role");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Review",
                schema: "perf",
                table: "Review");

            migrationBuilder.DropIndex(
                name: "IX_Review_CycleId",
                schema: "perf",
                table: "Review");

            migrationBuilder.DropIndex(
                name: "IX_Review_TenantId_Employee",
                schema: "perf",
                table: "Review");

            migrationBuilder.DropIndex(
                name: "IX_Review_TenantId_Manager",
                schema: "perf",
                table: "Review");

            migrationBuilder.DropIndex(
                name: "UX_Review_TenantId_Cycle_Employee",
                schema: "perf",
                table: "Review");

            migrationBuilder.DropIndex(
                name: "UX_Review_TenantId_Id",
                schema: "perf",
                table: "Review");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ResourceTransfer",
                schema: "res",
                table: "ResourceTransfer");

            migrationBuilder.DropIndex(
                name: "IX_ResourceTransfer_TenantId_Employee",
                schema: "res",
                table: "ResourceTransfer");

            migrationBuilder.DropIndex(
                name: "UX_ResourceTransfer_TenantId_FromMember_Pending",
                schema: "res",
                table: "ResourceTransfer");

            migrationBuilder.DropIndex(
                name: "UX_ResourceTransfer_TenantId_Id",
                schema: "res",
                table: "ResourceTransfer");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ResourceRequest",
                schema: "res",
                table: "ResourceRequest");

            migrationBuilder.DropIndex(
                name: "IX_ResourceRequest_TenantId_Project",
                schema: "res",
                table: "ResourceRequest");

            migrationBuilder.DropIndex(
                name: "IX_ResourceRequest_TenantId_Status",
                schema: "res",
                table: "ResourceRequest");

            migrationBuilder.DropIndex(
                name: "UX_ResourceRequest_TenantId_Id",
                schema: "res",
                table: "ResourceRequest");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ResourceProfile",
                schema: "res",
                table: "ResourceProfile");

            migrationBuilder.DropIndex(
                name: "UX_ResourceProfile_TenantId_Employee",
                schema: "res",
                table: "ResourceProfile");

            migrationBuilder.DropIndex(
                name: "UX_ResourceProfile_TenantId_Id",
                schema: "res",
                table: "ResourceProfile");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ResourceCandidate",
                schema: "res",
                table: "ResourceCandidate");

            migrationBuilder.DropIndex(
                name: "IX_ResourceCandidate_RequestId",
                schema: "res",
                table: "ResourceCandidate");

            migrationBuilder.DropIndex(
                name: "UX_ResourceCandidate_TenantId_Id",
                schema: "res",
                table: "ResourceCandidate");

            migrationBuilder.DropIndex(
                name: "UX_ResourceCandidate_TenantId_Request_Employee",
                schema: "res",
                table: "ResourceCandidate");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Requisition",
                schema: "rec",
                table: "Requisition");

            migrationBuilder.DropIndex(
                name: "IX_Requisition_TenantId_ManpowerRequest",
                schema: "rec",
                table: "Requisition");

            migrationBuilder.DropIndex(
                name: "IX_Requisition_TenantId_Status",
                schema: "rec",
                table: "Requisition");

            migrationBuilder.DropIndex(
                name: "UX_Requisition_TenantId_Id",
                schema: "rec",
                table: "Requisition");

            migrationBuilder.DropIndex(
                name: "UX_Requisition_TenantId_Number",
                schema: "rec",
                table: "Requisition");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Requirement",
                schema: "prj",
                table: "Requirement");

            migrationBuilder.DropIndex(
                name: "UX_Requirement_TenantId_Id",
                schema: "prj",
                table: "Requirement");

            migrationBuilder.DropPrimaryKey(
                name: "PK_RequestType",
                schema: "hd",
                table: "RequestType");

            migrationBuilder.DropIndex(
                name: "IX_RequestType_CategoryId",
                schema: "hd",
                table: "RequestType");

            migrationBuilder.DropIndex(
                name: "UX_RequestType_TenantId_Category_Name",
                schema: "hd",
                table: "RequestType");

            migrationBuilder.DropIndex(
                name: "UX_RequestType_TenantId_Id",
                schema: "hd",
                table: "RequestType");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Request",
                schema: "ast",
                table: "Request");

            migrationBuilder.DropIndex(
                name: "IX_Request_TenantId_Employee",
                schema: "ast",
                table: "Request");

            migrationBuilder.DropIndex(
                name: "UX_Request_TenantId_Id",
                schema: "ast",
                table: "Request");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ReportSubscription",
                schema: "ins",
                table: "ReportSubscription");

            migrationBuilder.DropIndex(
                name: "UX_ReportSubscription_TenantId_Id",
                schema: "ins",
                table: "ReportSubscription");

            migrationBuilder.DropIndex(
                name: "UX_ReportSubscription_TenantId_User_Area",
                schema: "ins",
                table: "ReportSubscription");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Repayment",
                schema: "loan",
                table: "Repayment");

            migrationBuilder.DropIndex(
                name: "IX_Repayment_TenantId_Loan",
                schema: "loan",
                table: "Repayment");

            migrationBuilder.DropIndex(
                name: "UX_Repayment_TenantId_Id",
                schema: "loan",
                table: "Repayment");

            migrationBuilder.DropPrimaryKey(
                name: "PK_RegularizationRequest",
                schema: "att",
                table: "RegularizationRequest");

            migrationBuilder.DropIndex(
                name: "IX_RegularizationRequest_TenantId_Employee_Date",
                schema: "att",
                table: "RegularizationRequest");

            migrationBuilder.DropIndex(
                name: "IX_RegularizationRequest_TenantId_Status",
                schema: "att",
                table: "RegularizationRequest");

            migrationBuilder.DropIndex(
                name: "UX_RegularizationRequest_TenantId_Id",
                schema: "att",
                table: "RegularizationRequest");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Referral",
                schema: "rec",
                table: "Referral");

            migrationBuilder.DropIndex(
                name: "IX_Referral_TenantId_Candidate",
                schema: "rec",
                table: "Referral");

            migrationBuilder.DropIndex(
                name: "IX_Referral_TenantId_Referrer",
                schema: "rec",
                table: "Referral");

            migrationBuilder.DropIndex(
                name: "UX_Referral_TenantId_Id",
                schema: "rec",
                table: "Referral");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Redemption",
                schema: "rwd",
                table: "Redemption");

            migrationBuilder.DropIndex(
                name: "IX_Redemption_TenantId_Employee",
                schema: "rwd",
                table: "Redemption");

            migrationBuilder.DropIndex(
                name: "IX_Redemption_TenantId_Status",
                schema: "rwd",
                table: "Redemption");

            migrationBuilder.DropIndex(
                name: "UX_Redemption_TenantId_Id",
                schema: "rwd",
                table: "Redemption");

            migrationBuilder.DropPrimaryKey(
                name: "PK_RecruitmentSettings",
                schema: "rec",
                table: "RecruitmentSettings");

            migrationBuilder.DropIndex(
                name: "UX_RecruitmentSettings_TenantId",
                schema: "rec",
                table: "RecruitmentSettings");

            migrationBuilder.DropIndex(
                name: "UX_RecruitmentSettings_TenantId_Id",
                schema: "rec",
                table: "RecruitmentSettings");

            migrationBuilder.DropPrimaryKey(
                name: "PK_RecognitionType",
                schema: "rwd",
                table: "RecognitionType");

            migrationBuilder.DropIndex(
                name: "UX_RecognitionType_TenantId_Code",
                schema: "rwd",
                table: "RecognitionType");

            migrationBuilder.DropIndex(
                name: "UX_RecognitionType_TenantId_Id",
                schema: "rwd",
                table: "RecognitionType");

            migrationBuilder.DropPrimaryKey(
                name: "PK_RecognitionCheer",
                schema: "rwd",
                table: "RecognitionCheer");

            migrationBuilder.DropIndex(
                name: "IX_RecognitionCheer_RecognitionId",
                schema: "rwd",
                table: "RecognitionCheer");

            migrationBuilder.DropIndex(
                name: "UX_RecognitionCheer_TenantId_Id",
                schema: "rwd",
                table: "RecognitionCheer");

            migrationBuilder.DropIndex(
                name: "UX_RecognitionCheer_TenantId_Recognition_Employee",
                schema: "rwd",
                table: "RecognitionCheer");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Recognition",
                schema: "rwd",
                table: "Recognition");

            migrationBuilder.DropIndex(
                name: "IX_Recognition_RuleId",
                schema: "rwd",
                table: "Recognition");

            migrationBuilder.DropIndex(
                name: "IX_Recognition_TenantId_Giver_GivenOn",
                schema: "rwd",
                table: "Recognition");

            migrationBuilder.DropIndex(
                name: "IX_Recognition_TenantId_Recipient",
                schema: "rwd",
                table: "Recognition");

            migrationBuilder.DropIndex(
                name: "IX_Recognition_TenantId_Recipient_Sealed",
                schema: "rwd",
                table: "Recognition");

            migrationBuilder.DropIndex(
                name: "IX_Recognition_TenantId_Status_GivenOn",
                schema: "rwd",
                table: "Recognition");

            migrationBuilder.DropIndex(
                name: "UX_Recognition_TenantId_Id",
                schema: "rwd",
                table: "Recognition");

            migrationBuilder.DropIndex(
                name: "UX_Recognition_TenantId_Rule_Recipient_Source",
                schema: "rwd",
                table: "Recognition");

            migrationBuilder.DropPrimaryKey(
                name: "PK_RecentPage",
                schema: "iam",
                table: "RecentPage");

            migrationBuilder.DropIndex(
                name: "UX_RecentPage_TenantId_Id",
                schema: "iam",
                table: "RecentPage");

            migrationBuilder.DropIndex(
                name: "UX_RecentPage_TenantId_UserId_Route",
                schema: "iam",
                table: "RecentPage");

            migrationBuilder.DropPrimaryKey(
                name: "PK_RaidItem",
                schema: "prj",
                table: "RaidItem");

            migrationBuilder.DropIndex(
                name: "IX_RaidItem_TenantId_Kind_Status",
                schema: "prj",
                table: "RaidItem");

            migrationBuilder.DropIndex(
                name: "UX_RaidItem_TenantId_Id",
                schema: "prj",
                table: "RaidItem");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProvisioningSetting",
                schema: "stu",
                table: "ProvisioningSetting");

            migrationBuilder.DropIndex(
                name: "UX_ProvisioningSetting_TenantId_Connection",
                schema: "stu",
                table: "ProvisioningSetting");

            migrationBuilder.DropIndex(
                name: "UX_ProvisioningSetting_TenantId_Id",
                schema: "stu",
                table: "ProvisioningSetting");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProvisionedAccount",
                schema: "stu",
                table: "ProvisionedAccount");

            migrationBuilder.DropIndex(
                name: "IX_ProvisionedAccount_TenantId_Status_Next",
                schema: "stu",
                table: "ProvisionedAccount");

            migrationBuilder.DropIndex(
                name: "UX_ProvisionedAccount_TenantId_Employee_Connection",
                schema: "stu",
                table: "ProvisionedAccount");

            migrationBuilder.DropIndex(
                name: "UX_ProvisionedAccount_TenantId_Id",
                schema: "stu",
                table: "ProvisionedAccount");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Proposal",
                schema: "crm",
                table: "Proposal");

            migrationBuilder.DropIndex(
                name: "UX_Proposal_TenantId_Deal_Version",
                schema: "crm",
                table: "Proposal");

            migrationBuilder.DropIndex(
                name: "UX_Proposal_TenantId_Id",
                schema: "crm",
                table: "Proposal");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Promotion",
                schema: "car",
                table: "Promotion");

            migrationBuilder.DropIndex(
                name: "IX_Promotion_TenantId_Employee",
                schema: "car",
                table: "Promotion");

            migrationBuilder.DropIndex(
                name: "IX_Promotion_TenantId_Status",
                schema: "car",
                table: "Promotion");

            migrationBuilder.DropIndex(
                name: "UX_Promotion_TenantId_Id",
                schema: "car",
                table: "Promotion");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProjectTemplate",
                schema: "prj",
                table: "ProjectTemplate");

            migrationBuilder.DropIndex(
                name: "UX_ProjectTemplate_TenantId_Code",
                schema: "prj",
                table: "ProjectTemplate");

            migrationBuilder.DropIndex(
                name: "UX_ProjectTemplate_TenantId_Id",
                schema: "prj",
                table: "ProjectTemplate");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProjectTeamMember",
                schema: "prj",
                table: "ProjectTeamMember");

            migrationBuilder.DropIndex(
                name: "IX_ProjectTeamMember_TenantId_Employee",
                schema: "prj",
                table: "ProjectTeamMember");

            migrationBuilder.DropIndex(
                name: "UX_ProjectTeamMember_TenantId_Id",
                schema: "prj",
                table: "ProjectTeamMember");

            migrationBuilder.DropIndex(
                name: "UX_ProjectTeamMember_TenantId_Project_Employee_Role",
                schema: "prj",
                table: "ProjectTeamMember");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProjectTask",
                schema: "prj",
                table: "ProjectTask");

            migrationBuilder.DropIndex(
                name: "IX_ProjectTask_ProjectId",
                schema: "prj",
                table: "ProjectTask");

            migrationBuilder.DropIndex(
                name: "IX_ProjectTask_TenantId_Assignee",
                schema: "prj",
                table: "ProjectTask");

            migrationBuilder.DropIndex(
                name: "IX_ProjectTask_TenantId_Board",
                schema: "prj",
                table: "ProjectTask");

            migrationBuilder.DropIndex(
                name: "IX_ProjectTask_TenantId_Sprint",
                schema: "prj",
                table: "ProjectTask");

            migrationBuilder.DropIndex(
                name: "UX_ProjectTask_TenantId_Id",
                schema: "prj",
                table: "ProjectTask");

            migrationBuilder.DropIndex(
                name: "UX_ProjectTask_TenantId_Project_ExternalKey",
                schema: "prj",
                table: "ProjectTask");

            migrationBuilder.DropIndex(
                name: "UX_ProjectTask_TenantId_Project_Number",
                schema: "prj",
                table: "ProjectTask");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProjectStatusHistory",
                schema: "prj",
                table: "ProjectStatusHistory");

            migrationBuilder.DropIndex(
                name: "UX_ProjectStatusHistory_TenantId_Id",
                schema: "prj",
                table: "ProjectStatusHistory");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProjectSlaPolicy",
                schema: "prj",
                table: "ProjectSlaPolicy");

            migrationBuilder.DropIndex(
                name: "UX_ProjectSlaPolicy_TenantId_Id",
                schema: "prj",
                table: "ProjectSlaPolicy");

            migrationBuilder.DropIndex(
                name: "UX_ProjectSlaPolicy_TenantId_Project",
                schema: "prj",
                table: "ProjectSlaPolicy");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProjectRole",
                schema: "prj",
                table: "ProjectRole");

            migrationBuilder.DropIndex(
                name: "UX_ProjectRole_TenantId_Code",
                schema: "prj",
                table: "ProjectRole");

            migrationBuilder.DropIndex(
                name: "UX_ProjectRole_TenantId_Id",
                schema: "prj",
                table: "ProjectRole");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProjectRate",
                schema: "pfin",
                table: "ProjectRate");

            migrationBuilder.DropIndex(
                name: "IX_ProjectRate_TenantId_Project",
                schema: "pfin",
                table: "ProjectRate");

            migrationBuilder.DropIndex(
                name: "UX_ProjectRate_TenantId_Id",
                schema: "pfin",
                table: "ProjectRate");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProjectPhase",
                schema: "prj",
                table: "ProjectPhase");

            migrationBuilder.DropIndex(
                name: "UX_ProjectPhase_TenantId_Id",
                schema: "prj",
                table: "ProjectPhase");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProjectOutcomeUnits",
                schema: "pfin",
                table: "ProjectOutcomeUnits");

            migrationBuilder.DropIndex(
                name: "IX_ProjectOutcomeUnits_TenantId_Project_Date",
                schema: "pfin",
                table: "ProjectOutcomeUnits");

            migrationBuilder.DropIndex(
                name: "UX_ProjectOutcomeUnits_TenantId_Id",
                schema: "pfin",
                table: "ProjectOutcomeUnits");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProjectMilestone",
                schema: "prj",
                table: "ProjectMilestone");

            migrationBuilder.DropIndex(
                name: "IX_ProjectMilestone_TenantId_Status_Date",
                schema: "prj",
                table: "ProjectMilestone");

            migrationBuilder.DropIndex(
                name: "UX_ProjectMilestone_TenantId_Id",
                schema: "prj",
                table: "ProjectMilestone");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProjectMeeting",
                schema: "prj",
                table: "ProjectMeeting");

            migrationBuilder.DropIndex(
                name: "UX_ProjectMeeting_TenantId_Id",
                schema: "prj",
                table: "ProjectMeeting");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProjectInvoiceLine",
                schema: "pfin",
                table: "ProjectInvoiceLine");

            migrationBuilder.DropIndex(
                name: "IX_ProjectInvoiceLine_TenantId_Project_Kind_Month",
                schema: "pfin",
                table: "ProjectInvoiceLine");

            migrationBuilder.DropIndex(
                name: "UX_ProjectInvoiceLine_TenantId_Id",
                schema: "pfin",
                table: "ProjectInvoiceLine");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProjectInvoice",
                schema: "pfin",
                table: "ProjectInvoice");

            migrationBuilder.DropIndex(
                name: "IX_ProjectInvoice_TenantId_Project",
                schema: "pfin",
                table: "ProjectInvoice");

            migrationBuilder.DropIndex(
                name: "UX_ProjectInvoice_TenantId_Id",
                schema: "pfin",
                table: "ProjectInvoice");

            migrationBuilder.DropIndex(
                name: "UX_ProjectInvoice_TenantId_Number",
                schema: "pfin",
                table: "ProjectInvoice");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProjectHealthSnapshot",
                schema: "prj",
                table: "ProjectHealthSnapshot");

            migrationBuilder.DropIndex(
                name: "IX_ProjectHealthSnapshot_ProjectId",
                schema: "prj",
                table: "ProjectHealthSnapshot");

            migrationBuilder.DropIndex(
                name: "UX_ProjectHealthSnapshot_TenantId_Id",
                schema: "prj",
                table: "ProjectHealthSnapshot");

            migrationBuilder.DropIndex(
                name: "UX_ProjectHealthSnapshot_TenantId_Project_Date",
                schema: "prj",
                table: "ProjectHealthSnapshot");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProjectHealthSettings",
                schema: "prj",
                table: "ProjectHealthSettings");

            migrationBuilder.DropIndex(
                name: "UX_ProjectHealthSettings_TenantId",
                schema: "prj",
                table: "ProjectHealthSettings");

            migrationBuilder.DropIndex(
                name: "UX_ProjectHealthSettings_TenantId_Id",
                schema: "prj",
                table: "ProjectHealthSettings");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProjectFinancialSnapshot",
                schema: "pfin",
                table: "ProjectFinancialSnapshot");

            migrationBuilder.DropIndex(
                name: "UX_ProjectFinancialSnapshot_TenantId_Id",
                schema: "pfin",
                table: "ProjectFinancialSnapshot");

            migrationBuilder.DropIndex(
                name: "UX_ProjectFinancialSnapshot_TenantId_Project_Month",
                schema: "pfin",
                table: "ProjectFinancialSnapshot");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProjectFinanceProfile",
                schema: "pfin",
                table: "ProjectFinanceProfile");

            migrationBuilder.DropIndex(
                name: "UX_ProjectFinanceProfile_TenantId_Id",
                schema: "pfin",
                table: "ProjectFinanceProfile");

            migrationBuilder.DropIndex(
                name: "UX_ProjectFinanceProfile_TenantId_Project",
                schema: "pfin",
                table: "ProjectFinanceProfile");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProjectCreditNote",
                schema: "pfin",
                table: "ProjectCreditNote");

            migrationBuilder.DropIndex(
                name: "UX_ProjectCreditNote_TenantId_Id",
                schema: "pfin",
                table: "ProjectCreditNote");

            migrationBuilder.DropIndex(
                name: "UX_ProjectCreditNote_TenantId_Number",
                schema: "pfin",
                table: "ProjectCreditNote");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProjectCost",
                schema: "pfin",
                table: "ProjectCost");

            migrationBuilder.DropIndex(
                name: "IX_ProjectCost_TenantId_Project_Date",
                schema: "pfin",
                table: "ProjectCost");

            migrationBuilder.DropIndex(
                name: "UX_ProjectCost_TenantId_Id",
                schema: "pfin",
                table: "ProjectCost");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProjectCheckIn",
                schema: "prj",
                table: "ProjectCheckIn");

            migrationBuilder.DropIndex(
                name: "IX_ProjectCheckIn_TenantId_Employee",
                schema: "prj",
                table: "ProjectCheckIn");

            migrationBuilder.DropIndex(
                name: "IX_ProjectCheckIn_TenantId_Status",
                schema: "prj",
                table: "ProjectCheckIn");

            migrationBuilder.DropIndex(
                name: "UX_ProjectCheckIn_TenantId_Id",
                schema: "prj",
                table: "ProjectCheckIn");

            migrationBuilder.DropIndex(
                name: "UX_ProjectCheckIn_TenantId_Period",
                schema: "prj",
                table: "ProjectCheckIn");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProjectBudgetLine",
                schema: "pfin",
                table: "ProjectBudgetLine");

            migrationBuilder.DropIndex(
                name: "UX_ProjectBudgetLine_TenantId_Id",
                schema: "pfin",
                table: "ProjectBudgetLine");

            migrationBuilder.DropIndex(
                name: "UX_ProjectBudgetLine_TenantId_Project_Category",
                schema: "pfin",
                table: "ProjectBudgetLine");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Project",
                schema: "prj",
                table: "Project");

            migrationBuilder.DropIndex(
                name: "IX_Project_TenantId_Client",
                schema: "prj",
                table: "Project");

            migrationBuilder.DropIndex(
                name: "IX_Project_TenantId_Manager",
                schema: "prj",
                table: "Project");

            migrationBuilder.DropIndex(
                name: "IX_Project_TenantId_Status",
                schema: "prj",
                table: "Project");

            migrationBuilder.DropIndex(
                name: "UX_Project_TenantId_Code",
                schema: "prj",
                table: "Project");

            migrationBuilder.DropIndex(
                name: "UX_Project_TenantId_DefaultDepartment",
                schema: "prj",
                table: "Project");

            migrationBuilder.DropIndex(
                name: "UX_Project_TenantId_Id",
                schema: "prj",
                table: "Project");

            migrationBuilder.DropPrimaryKey(
                name: "PK_PresalesRequest",
                schema: "crm",
                table: "PresalesRequest");

            migrationBuilder.DropIndex(
                name: "IX_PresalesRequest_TenantId_Deal",
                schema: "crm",
                table: "PresalesRequest");

            migrationBuilder.DropIndex(
                name: "UX_PresalesRequest_TenantId_Id",
                schema: "crm",
                table: "PresalesRequest");

            migrationBuilder.DropPrimaryKey(
                name: "PK_PolicyVersion",
                schema: "pol",
                table: "PolicyVersion");

            migrationBuilder.DropIndex(
                name: "IX_PolicyVersion_PolicyId",
                schema: "pol",
                table: "PolicyVersion");

            migrationBuilder.DropIndex(
                name: "IX_PolicyVersion_TenantId_Status",
                schema: "pol",
                table: "PolicyVersion");

            migrationBuilder.DropIndex(
                name: "UX_PolicyVersion_TenantId_Id",
                schema: "pol",
                table: "PolicyVersion");

            migrationBuilder.DropIndex(
                name: "UX_PolicyVersion_TenantId_Policy_Number",
                schema: "pol",
                table: "PolicyVersion");

            migrationBuilder.DropIndex(
                name: "UX_PolicyVersion_TenantId_Policy_Open",
                schema: "pol",
                table: "PolicyVersion");

            migrationBuilder.DropPrimaryKey(
                name: "PK_PolicyAcknowledgement",
                schema: "pol",
                table: "PolicyAcknowledgement");

            migrationBuilder.DropIndex(
                name: "IX_PolicyAcknowledgement_PolicyVersionId",
                schema: "pol",
                table: "PolicyAcknowledgement");

            migrationBuilder.DropIndex(
                name: "IX_PolicyAcknowledgement_TenantId_Employee",
                schema: "pol",
                table: "PolicyAcknowledgement");

            migrationBuilder.DropIndex(
                name: "UX_PolicyAcknowledgement_TenantId_Id",
                schema: "pol",
                table: "PolicyAcknowledgement");

            migrationBuilder.DropIndex(
                name: "UX_PolicyAcknowledgement_TenantId_Version_Employee",
                schema: "pol",
                table: "PolicyAcknowledgement");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Policy",
                schema: "sep",
                table: "Policy");

            migrationBuilder.DropIndex(
                name: "UX_Policy_TenantId",
                schema: "sep",
                table: "Policy");

            migrationBuilder.DropIndex(
                name: "UX_Policy_TenantId_Id",
                schema: "sep",
                table: "Policy");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Policy",
                schema: "pol",
                table: "Policy");

            migrationBuilder.DropIndex(
                name: "UX_Policy_TenantId_Code",
                schema: "pol",
                table: "Policy");

            migrationBuilder.DropIndex(
                name: "UX_Policy_TenantId_Id",
                schema: "pol",
                table: "Policy");

            migrationBuilder.DropPrimaryKey(
                name: "PK_PointEntry",
                schema: "rwd",
                table: "PointEntry");

            migrationBuilder.DropIndex(
                name: "IX_PointEntry_TenantId_Employee_OccurredOn",
                schema: "rwd",
                table: "PointEntry");

            migrationBuilder.DropIndex(
                name: "IX_PointEntry_TenantId_ExpiresOn",
                schema: "rwd",
                table: "PointEntry");

            migrationBuilder.DropIndex(
                name: "UX_PointEntry_TenantId_Id",
                schema: "rwd",
                table: "PointEntry");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Place",
                schema: "ast",
                table: "Place");

            migrationBuilder.DropIndex(
                name: "IX_Place_TenantId_Parent",
                schema: "ast",
                table: "Place");

            migrationBuilder.DropIndex(
                name: "UX_Place_TenantId_Id",
                schema: "ast",
                table: "Place");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Perquisite",
                schema: "loan",
                table: "Perquisite");

            migrationBuilder.DropIndex(
                name: "UX_Perquisite_TenantId_Employee_Month",
                schema: "loan",
                table: "Perquisite");

            migrationBuilder.DropIndex(
                name: "UX_Perquisite_TenantId_Id",
                schema: "loan",
                table: "Perquisite");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Payslip",
                schema: "pay",
                table: "Payslip");

            migrationBuilder.DropIndex(
                name: "IX_Payslip_TenantId_Employee_Period",
                schema: "pay",
                table: "Payslip");

            migrationBuilder.DropIndex(
                name: "IX_Payslip_TenantId_Run",
                schema: "pay",
                table: "Payslip");

            migrationBuilder.DropIndex(
                name: "UX_Payslip_TenantId_Id",
                schema: "pay",
                table: "Payslip");

            migrationBuilder.DropPrimaryKey(
                name: "PK_PayrollSettings",
                schema: "pay",
                table: "PayrollSettings");

            migrationBuilder.DropIndex(
                name: "UX_PayrollSettings_TenantId",
                schema: "pay",
                table: "PayrollSettings");

            migrationBuilder.DropIndex(
                name: "UX_PayrollSettings_TenantId_Id",
                schema: "pay",
                table: "PayrollSettings");

            migrationBuilder.DropPrimaryKey(
                name: "PK_PayrollRunItem",
                schema: "pay",
                table: "PayrollRunItem");

            migrationBuilder.DropIndex(
                name: "IX_PayrollRunItem_RunId",
                schema: "pay",
                table: "PayrollRunItem");

            migrationBuilder.DropIndex(
                name: "IX_PayrollRunItem_TenantId_Employee",
                schema: "pay",
                table: "PayrollRunItem");

            migrationBuilder.DropIndex(
                name: "IX_PayrollRunItem_TenantId_Run_Employee",
                schema: "pay",
                table: "PayrollRunItem");

            migrationBuilder.DropIndex(
                name: "UX_PayrollRunItem_TenantId_Id",
                schema: "pay",
                table: "PayrollRunItem");

            migrationBuilder.DropPrimaryKey(
                name: "PK_PayrollRun",
                schema: "pay",
                table: "PayrollRun");

            migrationBuilder.DropIndex(
                name: "IX_PayrollRun_TenantId_Period",
                schema: "pay",
                table: "PayrollRun");

            migrationBuilder.DropIndex(
                name: "IX_PayrollRun_TenantId_Source",
                schema: "pay",
                table: "PayrollRun");

            migrationBuilder.DropIndex(
                name: "UX_PayrollRun_TenantId_Id",
                schema: "pay",
                table: "PayrollRun");

            migrationBuilder.DropPrimaryKey(
                name: "PK_PayrollInput",
                schema: "pay",
                table: "PayrollInput");

            migrationBuilder.DropIndex(
                name: "IX_PayrollInput_TenantId_Period_Employee",
                schema: "pay",
                table: "PayrollInput");

            migrationBuilder.DropIndex(
                name: "IX_PayrollInput_TenantId_Source",
                schema: "pay",
                table: "PayrollInput");

            migrationBuilder.DropIndex(
                name: "UX_PayrollInput_TenantId_Id",
                schema: "pay",
                table: "PayrollInput");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Path",
                schema: "lms",
                table: "Path");

            migrationBuilder.DropIndex(
                name: "UX_Path_TenantId_Code",
                schema: "lms",
                table: "Path");

            migrationBuilder.DropIndex(
                name: "UX_Path_TenantId_Id",
                schema: "lms",
                table: "Path");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Path",
                schema: "car",
                table: "Path");

            migrationBuilder.DropIndex(
                name: "UX_Path_TenantId_Id",
                schema: "car",
                table: "Path");

            migrationBuilder.DropPrimaryKey(
                name: "PK_PasswordPolicy",
                schema: "iam",
                table: "PasswordPolicy");

            migrationBuilder.DropIndex(
                name: "UX_PasswordPolicy_TenantId",
                schema: "iam",
                table: "PasswordPolicy");

            migrationBuilder.DropIndex(
                name: "UX_PasswordPolicy_TenantId_Id",
                schema: "iam",
                table: "PasswordPolicy");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Partner",
                schema: "crm",
                table: "Partner");

            migrationBuilder.DropIndex(
                name: "UX_Partner_TenantId_Code",
                schema: "crm",
                table: "Partner");

            migrationBuilder.DropIndex(
                name: "UX_Partner_TenantId_Id",
                schema: "crm",
                table: "Partner");

            migrationBuilder.DropIndex(
                name: "IX_OutboxMessage_TenantId_PublishedDate",
                schema: "messaging",
                table: "OutboxMessage");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Offer",
                schema: "rec",
                table: "Offer");

            migrationBuilder.DropIndex(
                name: "IX_Offer_TenantId_Application",
                schema: "rec",
                table: "Offer");

            migrationBuilder.DropIndex(
                name: "UX_Offer_TenantId_Id",
                schema: "rec",
                table: "Offer");

            migrationBuilder.DropIndex(
                name: "UX_Offer_TenantId_Number",
                schema: "rec",
                table: "Offer");

            migrationBuilder.DropPrimaryKey(
                name: "PK_OffboardingTemplate",
                schema: "sep",
                table: "OffboardingTemplate");

            migrationBuilder.DropIndex(
                name: "IX_OffboardingTemplate_TenantId",
                schema: "sep",
                table: "OffboardingTemplate");

            migrationBuilder.DropIndex(
                name: "UX_OffboardingTemplate_TenantId_Id",
                schema: "sep",
                table: "OffboardingTemplate");

            migrationBuilder.DropPrimaryKey(
                name: "PK_OffboardingTask",
                schema: "sep",
                table: "OffboardingTask");

            migrationBuilder.DropIndex(
                name: "IX_OffboardingTask_TenantId_Assignee_Status",
                schema: "sep",
                table: "OffboardingTask");

            migrationBuilder.DropIndex(
                name: "IX_OffboardingTask_TenantId_Case",
                schema: "sep",
                table: "OffboardingTask");

            migrationBuilder.DropIndex(
                name: "UX_OffboardingTask_TenantId_Id",
                schema: "sep",
                table: "OffboardingTask");

            migrationBuilder.DropPrimaryKey(
                name: "PK_NotificationTemplate",
                schema: "ntf",
                table: "NotificationTemplate");

            migrationBuilder.DropIndex(
                name: "UX_NotificationTemplate_TenantId_Code",
                schema: "ntf",
                table: "NotificationTemplate");

            migrationBuilder.DropIndex(
                name: "UX_NotificationTemplate_TenantId_Id",
                schema: "ntf",
                table: "NotificationTemplate");

            migrationBuilder.DropPrimaryKey(
                name: "PK_NotificationPreference",
                schema: "ntf",
                table: "NotificationPreference");

            migrationBuilder.DropIndex(
                name: "IX_NotificationPreference_TenantId_Employee_Event",
                schema: "ntf",
                table: "NotificationPreference");

            migrationBuilder.DropIndex(
                name: "UX_NotificationPreference_TenantId_Id",
                schema: "ntf",
                table: "NotificationPreference");

            migrationBuilder.DropIndex(
                name: "UX_NotificationPreference_TenantId_User_Event",
                schema: "ntf",
                table: "NotificationPreference");

            migrationBuilder.DropPrimaryKey(
                name: "PK_NoticeRule",
                schema: "sep",
                table: "NoticeRule");

            migrationBuilder.DropIndex(
                name: "IX_NoticeRule_TenantId",
                schema: "sep",
                table: "NoticeRule");

            migrationBuilder.DropIndex(
                name: "UX_NoticeRule_TenantId_Id",
                schema: "sep",
                table: "NoticeRule");

            migrationBuilder.DropPrimaryKey(
                name: "PK_MilestoneActivity",
                schema: "prj",
                table: "MilestoneActivity");

            migrationBuilder.DropIndex(
                name: "IX_MilestoneActivity_MilestoneId",
                schema: "prj",
                table: "MilestoneActivity");

            migrationBuilder.DropIndex(
                name: "UX_MilestoneActivity_TenantId_Id",
                schema: "prj",
                table: "MilestoneActivity");

            migrationBuilder.DropIndex(
                name: "UX_MilestoneActivity_TenantId_Milestone_Employee",
                schema: "prj",
                table: "MilestoneActivity");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Message",
                schema: "ai",
                table: "Message");

            migrationBuilder.DropIndex(
                name: "IX_Message_ConversationId",
                schema: "ai",
                table: "Message");

            migrationBuilder.DropIndex(
                name: "UX_Message_TenantId_Conversation_Sequence",
                schema: "ai",
                table: "Message");

            migrationBuilder.DropIndex(
                name: "UX_Message_TenantId_Id",
                schema: "ai",
                table: "Message");

            migrationBuilder.DropPrimaryKey(
                name: "PK_MeetingAction",
                schema: "prj",
                table: "MeetingAction");

            migrationBuilder.DropIndex(
                name: "UX_MeetingAction_TenantId_Id",
                schema: "prj",
                table: "MeetingAction");

            migrationBuilder.DropPrimaryKey(
                name: "PK_MarketingSettings",
                schema: "crm",
                table: "MarketingSettings");

            migrationBuilder.DropIndex(
                name: "UX_MarketingSettings_TenantId",
                schema: "crm",
                table: "MarketingSettings");

            migrationBuilder.DropIndex(
                name: "UX_MarketingSettings_TenantId_Id",
                schema: "crm",
                table: "MarketingSettings");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ManpowerRequest",
                schema: "wfp",
                table: "ManpowerRequest");

            migrationBuilder.DropIndex(
                name: "IX_ManpowerRequest_TenantId_Department_Status",
                schema: "wfp",
                table: "ManpowerRequest");

            migrationBuilder.DropIndex(
                name: "UX_ManpowerRequest_TenantId_Id",
                schema: "wfp",
                table: "ManpowerRequest");

            migrationBuilder.DropIndex(
                name: "UX_ManpowerRequest_TenantId_Number",
                schema: "wfp",
                table: "ManpowerRequest");

            migrationBuilder.DropPrimaryKey(
                name: "PK_LookupValue",
                schema: "mdm",
                table: "LookupValue");

            migrationBuilder.DropIndex(
                name: "IX_LookupValue_TenantId_ListCode_Parent",
                schema: "mdm",
                table: "LookupValue");

            migrationBuilder.DropIndex(
                name: "UX_LookupValue_TenantId_Id",
                schema: "mdm",
                table: "LookupValue");

            migrationBuilder.DropIndex(
                name: "UX_LookupValue_TenantId_ListCode_Code",
                schema: "mdm",
                table: "LookupValue");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Location",
                schema: "org",
                table: "Location");

            migrationBuilder.DropIndex(
                name: "UX_Location_TenantId_Code",
                schema: "org",
                table: "Location");

            migrationBuilder.DropIndex(
                name: "UX_Location_TenantId_Id",
                schema: "org",
                table: "Location");

            migrationBuilder.DropPrimaryKey(
                name: "PK_LoanType",
                schema: "loan",
                table: "LoanType");

            migrationBuilder.DropIndex(
                name: "UX_LoanType_TenantId_Code",
                schema: "loan",
                table: "LoanType");

            migrationBuilder.DropIndex(
                name: "UX_LoanType_TenantId_Id",
                schema: "loan",
                table: "LoanType");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Loan",
                schema: "loan",
                table: "Loan");

            migrationBuilder.DropIndex(
                name: "IX_Loan_TenantId_Employee_Status",
                schema: "loan",
                table: "Loan");

            migrationBuilder.DropIndex(
                name: "IX_Loan_TenantId_Settlement",
                schema: "loan",
                table: "Loan");

            migrationBuilder.DropIndex(
                name: "UX_Loan_TenantId_Id",
                schema: "loan",
                table: "Loan");

            migrationBuilder.DropIndex(
                name: "UX_Loan_TenantId_Number",
                schema: "loan",
                table: "Loan");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Line",
                schema: "exp",
                table: "Line");

            migrationBuilder.DropIndex(
                name: "IX_Line_TenantId_Claim",
                schema: "exp",
                table: "Line");

            migrationBuilder.DropIndex(
                name: "UX_Line_TenantId_Id",
                schema: "exp",
                table: "Line");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Level",
                schema: "org",
                table: "Level");

            migrationBuilder.DropIndex(
                name: "IX_Level_TenantId_Rank",
                schema: "org",
                table: "Level");

            migrationBuilder.DropIndex(
                name: "UX_Level_TenantId_Code",
                schema: "org",
                table: "Level");

            migrationBuilder.DropIndex(
                name: "UX_Level_TenantId_Id",
                schema: "org",
                table: "Level");

            migrationBuilder.DropPrimaryKey(
                name: "PK_LeaveType",
                schema: "lv",
                table: "LeaveType");

            migrationBuilder.DropIndex(
                name: "UX_LeaveType_TenantId_Code",
                schema: "lv",
                table: "LeaveType");

            migrationBuilder.DropIndex(
                name: "UX_LeaveType_TenantId_Id",
                schema: "lv",
                table: "LeaveType");

            migrationBuilder.DropPrimaryKey(
                name: "PK_LeaveRequestAttachment",
                schema: "lv",
                table: "LeaveRequestAttachment");

            migrationBuilder.DropIndex(
                name: "IX_LeaveRequestAttachment_TenantId_Request",
                schema: "lv",
                table: "LeaveRequestAttachment");

            migrationBuilder.DropIndex(
                name: "UX_LeaveRequestAttachment_TenantId_Id",
                schema: "lv",
                table: "LeaveRequestAttachment");

            migrationBuilder.DropPrimaryKey(
                name: "PK_LeaveRequest",
                schema: "lv",
                table: "LeaveRequest");

            migrationBuilder.DropIndex(
                name: "IX_LeaveRequest_TenantId_Employee_Start",
                schema: "lv",
                table: "LeaveRequest");

            migrationBuilder.DropIndex(
                name: "IX_LeaveRequest_TenantId_Status_Start",
                schema: "lv",
                table: "LeaveRequest");

            migrationBuilder.DropIndex(
                name: "UX_LeaveRequest_TenantId_Id",
                schema: "lv",
                table: "LeaveRequest");

            migrationBuilder.DropPrimaryKey(
                name: "PK_LeavePolicy",
                schema: "lv",
                table: "LeavePolicy");

            migrationBuilder.DropIndex(
                name: "IX_LeavePolicy_LeaveTypeId",
                schema: "lv",
                table: "LeavePolicy");

            migrationBuilder.DropIndex(
                name: "IX_LeavePolicy_TenantId_Type",
                schema: "lv",
                table: "LeavePolicy");

            migrationBuilder.DropIndex(
                name: "UX_LeavePolicy_TenantId_Id",
                schema: "lv",
                table: "LeavePolicy");

            migrationBuilder.DropPrimaryKey(
                name: "PK_LeavePlanItem",
                schema: "lv",
                table: "LeavePlanItem");

            migrationBuilder.DropIndex(
                name: "IX_LeavePlanItem_PlanId",
                schema: "lv",
                table: "LeavePlanItem");

            migrationBuilder.DropIndex(
                name: "UX_LeavePlanItem_TenantId_Id",
                schema: "lv",
                table: "LeavePlanItem");

            migrationBuilder.DropIndex(
                name: "UX_LeavePlanItem_TenantId_Plan_Type",
                schema: "lv",
                table: "LeavePlanItem");

            migrationBuilder.DropPrimaryKey(
                name: "PK_LeavePlanAssignment",
                schema: "lv",
                table: "LeavePlanAssignment");

            migrationBuilder.DropIndex(
                name: "UX_LeavePlanAssignment_TenantId_EmploymentType",
                schema: "lv",
                table: "LeavePlanAssignment");

            migrationBuilder.DropIndex(
                name: "UX_LeavePlanAssignment_TenantId_Id",
                schema: "lv",
                table: "LeavePlanAssignment");

            migrationBuilder.DropPrimaryKey(
                name: "PK_LeavePlan",
                schema: "lv",
                table: "LeavePlan");

            migrationBuilder.DropIndex(
                name: "UX_LeavePlan_TenantId_Code",
                schema: "lv",
                table: "LeavePlan");

            migrationBuilder.DropIndex(
                name: "UX_LeavePlan_TenantId_Id",
                schema: "lv",
                table: "LeavePlan");

            migrationBuilder.DropPrimaryKey(
                name: "PK_LeaveLedgerEntry",
                schema: "lv",
                table: "LeaveLedgerEntry");

            migrationBuilder.DropIndex(
                name: "IX_LeaveLedgerEntry_TenantId_Employee_Type",
                schema: "lv",
                table: "LeaveLedgerEntry");

            migrationBuilder.DropIndex(
                name: "UX_LeaveLedgerEntry_TenantId_Employee_Type_Period",
                schema: "lv",
                table: "LeaveLedgerEntry");

            migrationBuilder.DropIndex(
                name: "UX_LeaveLedgerEntry_TenantId_Id",
                schema: "lv",
                table: "LeaveLedgerEntry");

            migrationBuilder.DropPrimaryKey(
                name: "PK_LeaveCostCenterAssignment",
                schema: "lv",
                table: "LeaveCostCenterAssignment");

            migrationBuilder.DropIndex(
                name: "UX_LeaveCostCenterAssignment_TenantId_CostCenter_Type",
                schema: "lv",
                table: "LeaveCostCenterAssignment");

            migrationBuilder.DropIndex(
                name: "UX_LeaveCostCenterAssignment_TenantId_Id",
                schema: "lv",
                table: "LeaveCostCenterAssignment");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Lead",
                schema: "crm",
                table: "Lead");

            migrationBuilder.DropIndex(
                name: "IX_Lead_TenantId_Campaign",
                schema: "crm",
                table: "Lead");

            migrationBuilder.DropIndex(
                name: "IX_Lead_TenantId_Company",
                schema: "crm",
                table: "Lead");

            migrationBuilder.DropIndex(
                name: "IX_Lead_TenantId_Status_Owner",
                schema: "crm",
                table: "Lead");

            migrationBuilder.DropIndex(
                name: "UX_Lead_TenantId_Id",
                schema: "crm",
                table: "Lead");

            migrationBuilder.DropPrimaryKey(
                name: "PK_KnowledgeArticle",
                schema: "hd",
                table: "KnowledgeArticle");

            migrationBuilder.DropIndex(
                name: "IX_KnowledgeArticle_TenantId_Published",
                schema: "hd",
                table: "KnowledgeArticle");

            migrationBuilder.DropIndex(
                name: "UX_KnowledgeArticle_TenantId_Id",
                schema: "hd",
                table: "KnowledgeArticle");

            migrationBuilder.DropPrimaryKey(
                name: "PK_KeyResult",
                schema: "goal",
                table: "KeyResult");

            migrationBuilder.DropIndex(
                name: "IX_KeyResult_TenantId_Goal",
                schema: "goal",
                table: "KeyResult");

            migrationBuilder.DropIndex(
                name: "UX_KeyResult_TenantId_Id",
                schema: "goal",
                table: "KeyResult");

            migrationBuilder.DropPrimaryKey(
                name: "PK_JobPosting",
                schema: "rec",
                table: "JobPosting");

            migrationBuilder.DropIndex(
                name: "IX_JobPosting_TenantId_Status",
                schema: "rec",
                table: "JobPosting");

            migrationBuilder.DropIndex(
                name: "UX_JobPosting_TenantId_Id",
                schema: "rec",
                table: "JobPosting");

            migrationBuilder.DropPrimaryKey(
                name: "PK_InvoiceWriteOff",
                schema: "pfin",
                table: "InvoiceWriteOff");

            migrationBuilder.DropIndex(
                name: "IX_InvoiceWriteOff_TenantId_Invoice",
                schema: "pfin",
                table: "InvoiceWriteOff");

            migrationBuilder.DropIndex(
                name: "UX_InvoiceWriteOff_TenantId_Id",
                schema: "pfin",
                table: "InvoiceWriteOff");

            migrationBuilder.DropPrimaryKey(
                name: "PK_InvoicePayment",
                schema: "pfin",
                table: "InvoicePayment");

            migrationBuilder.DropIndex(
                name: "IX_InvoicePayment_TenantId_Invoice",
                schema: "pfin",
                table: "InvoicePayment");

            migrationBuilder.DropIndex(
                name: "UX_InvoicePayment_TenantId_Id",
                schema: "pfin",
                table: "InvoicePayment");

            migrationBuilder.DropPrimaryKey(
                name: "PK_InvoiceDispute",
                schema: "pfin",
                table: "InvoiceDispute");

            migrationBuilder.DropIndex(
                name: "IX_InvoiceDispute_TenantId_Invoice",
                schema: "pfin",
                table: "InvoiceDispute");

            migrationBuilder.DropIndex(
                name: "UX_InvoiceDispute_TenantId_Id",
                schema: "pfin",
                table: "InvoiceDispute");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Interview",
                schema: "rec",
                table: "Interview");

            migrationBuilder.DropIndex(
                name: "IX_Interview_TenantId_Application",
                schema: "rec",
                table: "Interview");

            migrationBuilder.DropIndex(
                name: "IX_Interview_TenantId_ScheduledAt",
                schema: "rec",
                table: "Interview");

            migrationBuilder.DropIndex(
                name: "UX_Interview_TenantId_Id",
                schema: "rec",
                table: "Interview");

            migrationBuilder.DropPrimaryKey(
                name: "PK_IntegrationRun",
                schema: "ins",
                table: "IntegrationRun");

            migrationBuilder.DropIndex(
                name: "IX_IntegrationRun_ConnectionId",
                schema: "ins",
                table: "IntegrationRun");

            migrationBuilder.DropIndex(
                name: "IX_IntegrationRun_TenantId_Connection_Created",
                schema: "ins",
                table: "IntegrationRun");

            migrationBuilder.DropIndex(
                name: "UX_IntegrationRun_TenantId_Id",
                schema: "ins",
                table: "IntegrationRun");

            migrationBuilder.DropPrimaryKey(
                name: "PK_IntegrationConnection",
                schema: "ins",
                table: "IntegrationConnection");

            migrationBuilder.DropIndex(
                name: "UX_IntegrationConnection_TenantId_Id",
                schema: "ins",
                table: "IntegrationConnection");

            migrationBuilder.DropIndex(
                name: "UX_IntegrationConnection_TenantId_Name",
                schema: "ins",
                table: "IntegrationConnection");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Instalment",
                schema: "loan",
                table: "Instalment");

            migrationBuilder.DropIndex(
                name: "IX_Instalment_LoanId",
                schema: "loan",
                table: "Instalment");

            migrationBuilder.DropIndex(
                name: "IX_Instalment_TenantId_Loan_Sequence",
                schema: "loan",
                table: "Instalment");

            migrationBuilder.DropIndex(
                name: "IX_Instalment_TenantId_Status_Month",
                schema: "loan",
                table: "Instalment");

            migrationBuilder.DropIndex(
                name: "UX_Instalment_TenantId_Id",
                schema: "loan",
                table: "Instalment");

            migrationBuilder.DropPrimaryKey(
                name: "PK_InAppNotification",
                schema: "ntf",
                table: "InAppNotification");

            migrationBuilder.DropIndex(
                name: "IX_InAppNotification_TenantId_Employee",
                schema: "ntf",
                table: "InAppNotification");

            migrationBuilder.DropIndex(
                name: "IX_InAppNotification_TenantId_User",
                schema: "ntf",
                table: "InAppNotification");

            migrationBuilder.DropIndex(
                name: "UX_InAppNotification_TenantId_Id",
                schema: "ntf",
                table: "InAppNotification");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ImprovementPlan",
                schema: "perf",
                table: "ImprovementPlan");

            migrationBuilder.DropIndex(
                name: "IX_ImprovementPlan_TenantId_Employee",
                schema: "perf",
                table: "ImprovementPlan");

            migrationBuilder.DropIndex(
                name: "UX_ImprovementPlan_TenantId_Id",
                schema: "perf",
                table: "ImprovementPlan");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ImportRun",
                schema: "ins",
                table: "ImportRun");

            migrationBuilder.DropIndex(
                name: "IX_ImportRun_TenantId_Created",
                schema: "ins",
                table: "ImportRun");

            migrationBuilder.DropIndex(
                name: "UX_ImportRun_TenantId_Id",
                schema: "ins",
                table: "ImportRun");

            migrationBuilder.DropPrimaryKey(
                name: "PK_HolidayCalendar",
                schema: "lv",
                table: "HolidayCalendar");

            migrationBuilder.DropIndex(
                name: "UX_HolidayCalendar_TenantId_Code",
                schema: "lv",
                table: "HolidayCalendar");

            migrationBuilder.DropIndex(
                name: "UX_HolidayCalendar_TenantId_Id",
                schema: "lv",
                table: "HolidayCalendar");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Holiday",
                schema: "lv",
                table: "Holiday");

            migrationBuilder.DropIndex(
                name: "IX_Holiday_CalendarId",
                schema: "lv",
                table: "Holiday");

            migrationBuilder.DropIndex(
                name: "UX_Holiday_TenantId_Calendar_Date",
                schema: "lv",
                table: "Holiday");

            migrationBuilder.DropIndex(
                name: "UX_Holiday_TenantId_Id",
                schema: "lv",
                table: "Holiday");

            migrationBuilder.DropPrimaryKey(
                name: "PK_HireDraft",
                schema: "emp",
                table: "HireDraft");

            migrationBuilder.DropIndex(
                name: "IX_HireDraft_TenantId_Modified",
                schema: "emp",
                table: "HireDraft");

            migrationBuilder.DropIndex(
                name: "UX_HireDraft_TenantId_Id",
                schema: "emp",
                table: "HireDraft");

            migrationBuilder.DropPrimaryKey(
                name: "PK_HandoverItem",
                schema: "sep",
                table: "HandoverItem");

            migrationBuilder.DropIndex(
                name: "IX_HandoverItem_TenantId_Case",
                schema: "sep",
                table: "HandoverItem");

            migrationBuilder.DropIndex(
                name: "UX_HandoverItem_TenantId_Id",
                schema: "sep",
                table: "HandoverItem");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Handover",
                schema: "crm",
                table: "Handover");

            migrationBuilder.DropIndex(
                name: "UX_Handover_TenantId_Deal",
                schema: "crm",
                table: "Handover");

            migrationBuilder.DropIndex(
                name: "UX_Handover_TenantId_Id",
                schema: "crm",
                table: "Handover");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Goal",
                schema: "goal",
                table: "Goal");

            migrationBuilder.DropIndex(
                name: "IX_Goal_TenantId_Cycle",
                schema: "goal",
                table: "Goal");

            migrationBuilder.DropIndex(
                name: "IX_Goal_TenantId_Owner",
                schema: "goal",
                table: "Goal");

            migrationBuilder.DropIndex(
                name: "IX_Goal_TenantId_Parent",
                schema: "goal",
                table: "Goal");

            migrationBuilder.DropIndex(
                name: "UX_Goal_TenantId_Id",
                schema: "goal",
                table: "Goal");

            migrationBuilder.DropPrimaryKey(
                name: "PK_FormField",
                schema: "sales",
                table: "FormField");

            migrationBuilder.DropIndex(
                name: "UX_FormField_TenantId_Form_Key",
                schema: "sales",
                table: "FormField");

            migrationBuilder.DropIndex(
                name: "UX_FormField_TenantId_Id",
                schema: "sales",
                table: "FormField");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Feedback",
                schema: "perf",
                table: "Feedback");

            migrationBuilder.DropIndex(
                name: "IX_Feedback_ReviewId",
                schema: "perf",
                table: "Feedback");

            migrationBuilder.DropIndex(
                name: "IX_Feedback_TenantId_Reviewer_Status",
                schema: "perf",
                table: "Feedback");

            migrationBuilder.DropIndex(
                name: "UX_Feedback_TenantId_Id",
                schema: "perf",
                table: "Feedback");

            migrationBuilder.DropIndex(
                name: "UX_Feedback_TenantId_Review_Reviewer",
                schema: "perf",
                table: "Feedback");

            migrationBuilder.DropPrimaryKey(
                name: "PK_FeatureBanner",
                schema: "eng",
                table: "FeatureBanner");

            migrationBuilder.DropIndex(
                name: "IX_FeatureBanner_TenantId_Published_StartsOn",
                schema: "eng",
                table: "FeatureBanner");

            migrationBuilder.DropIndex(
                name: "UX_FeatureBanner_TenantId_Id",
                schema: "eng",
                table: "FeatureBanner");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ExitSurveyResponse",
                schema: "sep",
                table: "ExitSurveyResponse");

            migrationBuilder.DropIndex(
                name: "IX_ExitSurveyResponse_CaseId",
                schema: "sep",
                table: "ExitSurveyResponse");

            migrationBuilder.DropIndex(
                name: "UX_ExitSurveyResponse_TenantId_Case",
                schema: "sep",
                table: "ExitSurveyResponse");

            migrationBuilder.DropIndex(
                name: "UX_ExitSurveyResponse_TenantId_Id",
                schema: "sep",
                table: "ExitSurveyResponse");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ExitSurvey",
                schema: "sep",
                table: "ExitSurvey");

            migrationBuilder.DropIndex(
                name: "UX_ExitSurvey_TenantId",
                schema: "sep",
                table: "ExitSurvey");

            migrationBuilder.DropIndex(
                name: "UX_ExitSurvey_TenantId_Id",
                schema: "sep",
                table: "ExitSurvey");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ExitInterview",
                schema: "sep",
                table: "ExitInterview");

            migrationBuilder.DropIndex(
                name: "IX_ExitInterview_CaseId",
                schema: "sep",
                table: "ExitInterview");

            migrationBuilder.DropIndex(
                name: "UX_ExitInterview_TenantId_Case",
                schema: "sep",
                table: "ExitInterview");

            migrationBuilder.DropIndex(
                name: "UX_ExitInterview_TenantId_Id",
                schema: "sep",
                table: "ExitInterview");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Estimate",
                schema: "crm",
                table: "Estimate");

            migrationBuilder.DropIndex(
                name: "UX_Estimate_TenantId_Deal_Version",
                schema: "crm",
                table: "Estimate");

            migrationBuilder.DropIndex(
                name: "UX_Estimate_TenantId_Id",
                schema: "crm",
                table: "Estimate");

            migrationBuilder.DropPrimaryKey(
                name: "PK_EquityGrant",
                schema: "comp",
                table: "EquityGrant");

            migrationBuilder.DropIndex(
                name: "IX_EquityGrant_TenantId_Employee",
                schema: "comp",
                table: "EquityGrant");

            migrationBuilder.DropIndex(
                name: "UX_EquityGrant_TenantId_Id",
                schema: "comp",
                table: "EquityGrant");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Enrollment",
                schema: "lms",
                table: "Enrollment");

            migrationBuilder.DropIndex(
                name: "IX_Enrollment_TenantId_CertificateExpiresOn",
                schema: "lms",
                table: "Enrollment");

            migrationBuilder.DropIndex(
                name: "IX_Enrollment_TenantId_Course",
                schema: "lms",
                table: "Enrollment");

            migrationBuilder.DropIndex(
                name: "IX_Enrollment_TenantId_Employee_Status",
                schema: "lms",
                table: "Enrollment");

            migrationBuilder.DropIndex(
                name: "UX_Enrollment_TenantId_Id",
                schema: "lms",
                table: "Enrollment");

            migrationBuilder.DropPrimaryKey(
                name: "PK_EmploymentRecord",
                schema: "emp",
                table: "EmploymentRecord");

            migrationBuilder.DropIndex(
                name: "IX_EmploymentRecord_EmployeeId",
                schema: "emp",
                table: "EmploymentRecord");

            migrationBuilder.DropIndex(
                name: "IX_EmploymentRecord_TenantId_EmployeeId_EffectiveFrom",
                schema: "emp",
                table: "EmploymentRecord");

            migrationBuilder.DropIndex(
                name: "UX_EmploymentRecord_TenantId_EmployeeId_Open",
                schema: "emp",
                table: "EmploymentRecord");

            migrationBuilder.DropIndex(
                name: "UX_EmploymentRecord_TenantId_Id",
                schema: "emp",
                table: "EmploymentRecord");

            migrationBuilder.DropPrimaryKey(
                name: "PK_EmployeeWorkExperience",
                schema: "emp",
                table: "EmployeeWorkExperience");

            migrationBuilder.DropIndex(
                name: "IX_EmployeeWorkExperience_TenantId_EmployeeId",
                schema: "emp",
                table: "EmployeeWorkExperience");

            migrationBuilder.DropIndex(
                name: "UX_EmployeeWorkExperience_TenantId_Id",
                schema: "emp",
                table: "EmployeeWorkExperience");

            migrationBuilder.DropPrimaryKey(
                name: "PK_EmployeeSkill",
                schema: "skl",
                table: "EmployeeSkill");

            migrationBuilder.DropIndex(
                name: "IX_EmployeeSkill_SkillId",
                schema: "skl",
                table: "EmployeeSkill");

            migrationBuilder.DropIndex(
                name: "IX_EmployeeSkill_TenantId_Skill_Level",
                schema: "skl",
                table: "EmployeeSkill");

            migrationBuilder.DropIndex(
                name: "UX_EmployeeSkill_TenantId_Employee_Skill",
                schema: "skl",
                table: "EmployeeSkill");

            migrationBuilder.DropIndex(
                name: "UX_EmployeeSkill_TenantId_Id",
                schema: "skl",
                table: "EmployeeSkill");

            migrationBuilder.DropPrimaryKey(
                name: "PK_EmployeeSalary",
                schema: "pay",
                table: "EmployeeSalary");

            migrationBuilder.DropIndex(
                name: "IX_EmployeeSalary_TenantId_Employee_From",
                schema: "pay",
                table: "EmployeeSalary");

            migrationBuilder.DropIndex(
                name: "UX_EmployeeSalary_TenantId_Id",
                schema: "pay",
                table: "EmployeeSalary");

            migrationBuilder.DropPrimaryKey(
                name: "PK_EmployeeLeavePlan",
                schema: "lv",
                table: "EmployeeLeavePlan");

            migrationBuilder.DropIndex(
                name: "IX_EmployeeLeavePlan_TenantId_Employee_From",
                schema: "lv",
                table: "EmployeeLeavePlan");

            migrationBuilder.DropIndex(
                name: "UX_EmployeeLeavePlan_TenantId_Id",
                schema: "lv",
                table: "EmployeeLeavePlan");

            migrationBuilder.DropPrimaryKey(
                name: "PK_EmployeeEducation",
                schema: "emp",
                table: "EmployeeEducation");

            migrationBuilder.DropIndex(
                name: "IX_EmployeeEducation_TenantId_EmployeeId",
                schema: "emp",
                table: "EmployeeEducation");

            migrationBuilder.DropIndex(
                name: "UX_EmployeeEducation_TenantId_Id",
                schema: "emp",
                table: "EmployeeEducation");

            migrationBuilder.DropPrimaryKey(
                name: "PK_EmployeeDependent",
                schema: "emp",
                table: "EmployeeDependent");

            migrationBuilder.DropIndex(
                name: "IX_EmployeeDependent_TenantId_EmployeeId",
                schema: "emp",
                table: "EmployeeDependent");

            migrationBuilder.DropIndex(
                name: "UX_EmployeeDependent_TenantId_Id",
                schema: "emp",
                table: "EmployeeDependent");

            migrationBuilder.DropPrimaryKey(
                name: "PK_EmployeeCertification",
                schema: "skl",
                table: "EmployeeCertification");

            migrationBuilder.DropIndex(
                name: "IX_EmployeeCertification_TenantId_Employee",
                schema: "skl",
                table: "EmployeeCertification");

            migrationBuilder.DropIndex(
                name: "UX_EmployeeCertification_TenantId_Id",
                schema: "skl",
                table: "EmployeeCertification");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Employee",
                schema: "emp",
                table: "Employee");

            migrationBuilder.DropIndex(
                name: "IX_Employee_TenantId_DepartmentId",
                schema: "emp",
                table: "Employee");

            migrationBuilder.DropIndex(
                name: "IX_Employee_TenantId_DisplayName",
                schema: "emp",
                table: "Employee");

            migrationBuilder.DropIndex(
                name: "IX_Employee_TenantId_ManagerEmployeeId",
                schema: "emp",
                table: "Employee");

            migrationBuilder.DropIndex(
                name: "UX_Employee_TenantId_EmployeeCode",
                schema: "emp",
                table: "Employee");

            migrationBuilder.DropIndex(
                name: "UX_Employee_TenantId_Id",
                schema: "emp",
                table: "Employee");

            migrationBuilder.DropIndex(
                name: "UX_Employee_TenantId_OfficialEmail",
                schema: "emp",
                table: "Employee");

            migrationBuilder.DropPrimaryKey(
                name: "PK_EmergencyContact",
                schema: "emp",
                table: "EmergencyContact");

            migrationBuilder.DropIndex(
                name: "IX_EmergencyContact_TenantId_EmployeeId",
                schema: "emp",
                table: "EmergencyContact");

            migrationBuilder.DropIndex(
                name: "UX_EmergencyContact_TenantId_Id",
                schema: "emp",
                table: "EmergencyContact");

            migrationBuilder.DropPrimaryKey(
                name: "PK_EmailTemplate",
                schema: "crm",
                table: "EmailTemplate");

            migrationBuilder.DropIndex(
                name: "UX_EmailTemplate_TenantId_Id",
                schema: "crm",
                table: "EmailTemplate");

            migrationBuilder.DropPrimaryKey(
                name: "PK_EmailSender",
                schema: "ntf",
                table: "EmailSender");

            migrationBuilder.DropIndex(
                name: "UX_EmailSender_TenantId_Id",
                schema: "ntf",
                table: "EmailSender");

            migrationBuilder.DropIndex(
                name: "UX_EmailSender_TenantId_Module",
                schema: "ntf",
                table: "EmailSender");

            migrationBuilder.DropPrimaryKey(
                name: "PK_EmailMessage",
                schema: "ntf",
                table: "EmailMessage");

            migrationBuilder.DropIndex(
                name: "IX_EmailMessage_TenantId_Module",
                schema: "ntf",
                table: "EmailMessage");

            migrationBuilder.DropIndex(
                name: "IX_EmailMessage_TenantId_NextAttempt",
                schema: "ntf",
                table: "EmailMessage");

            migrationBuilder.DropIndex(
                name: "IX_EmailMessage_TenantId_Status",
                schema: "ntf",
                table: "EmailMessage");

            migrationBuilder.DropIndex(
                name: "UX_EmailMessage_TenantId_Id",
                schema: "ntf",
                table: "EmailMessage");

            migrationBuilder.DropPrimaryKey(
                name: "PK_EmailLogSetting",
                schema: "ntf",
                table: "EmailLogSetting");

            migrationBuilder.DropIndex(
                name: "UX_EmailLogSetting_TenantId",
                schema: "ntf",
                table: "EmailLogSetting");

            migrationBuilder.DropIndex(
                name: "UX_EmailLogSetting_TenantId_Id",
                schema: "ntf",
                table: "EmailLogSetting");

            migrationBuilder.DropPrimaryKey(
                name: "PK_DocumentVersion",
                schema: "doc",
                table: "DocumentVersion");

            migrationBuilder.DropIndex(
                name: "IX_DocumentVersion_DocumentId",
                schema: "doc",
                table: "DocumentVersion");

            migrationBuilder.DropIndex(
                name: "UX_DocumentVersion_TenantId_Document_Number",
                schema: "doc",
                table: "DocumentVersion");

            migrationBuilder.DropIndex(
                name: "UX_DocumentVersion_TenantId_Id",
                schema: "doc",
                table: "DocumentVersion");

            migrationBuilder.DropPrimaryKey(
                name: "PK_DocumentType",
                schema: "doc",
                table: "DocumentType");

            migrationBuilder.DropIndex(
                name: "UX_DocumentType_TenantId_Code",
                schema: "doc",
                table: "DocumentType");

            migrationBuilder.DropIndex(
                name: "UX_DocumentType_TenantId_Id",
                schema: "doc",
                table: "DocumentType");

            migrationBuilder.DropPrimaryKey(
                name: "PK_DocumentTemplate",
                schema: "doc",
                table: "DocumentTemplate");

            migrationBuilder.DropIndex(
                name: "UX_DocumentTemplate_TenantId_Code",
                schema: "doc",
                table: "DocumentTemplate");

            migrationBuilder.DropIndex(
                name: "UX_DocumentTemplate_TenantId_Id",
                schema: "doc",
                table: "DocumentTemplate");

            migrationBuilder.DropPrimaryKey(
                name: "PK_DocumentSignature",
                schema: "doc",
                table: "DocumentSignature");

            migrationBuilder.DropIndex(
                name: "IX_DocumentSignature_TenantId_DocumentId",
                schema: "doc",
                table: "DocumentSignature");

            migrationBuilder.DropIndex(
                name: "IX_DocumentSignature_TenantId_Signer",
                schema: "doc",
                table: "DocumentSignature");

            migrationBuilder.DropIndex(
                name: "UX_DocumentSignature_TenantId_Id",
                schema: "doc",
                table: "DocumentSignature");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Document",
                schema: "doc",
                table: "Document");

            migrationBuilder.DropIndex(
                name: "IX_Document_TenantId_ExpiresOn",
                schema: "doc",
                table: "Document");

            migrationBuilder.DropIndex(
                name: "IX_Document_TenantId_Owner",
                schema: "doc",
                table: "Document");

            migrationBuilder.DropIndex(
                name: "UX_Document_TenantId_Id",
                schema: "doc",
                table: "Document");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Designation",
                schema: "org",
                table: "Designation");

            migrationBuilder.DropIndex(
                name: "UX_Designation_TenantId_Code",
                schema: "org",
                table: "Designation");

            migrationBuilder.DropIndex(
                name: "UX_Designation_TenantId_Id",
                schema: "org",
                table: "Designation");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Department",
                schema: "org",
                table: "Department");

            migrationBuilder.DropIndex(
                name: "IX_Department_TenantId_Parent",
                schema: "org",
                table: "Department");

            migrationBuilder.DropIndex(
                name: "UX_Department_TenantId_Code",
                schema: "org",
                table: "Department");

            migrationBuilder.DropIndex(
                name: "UX_Department_TenantId_Id",
                schema: "org",
                table: "Department");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Delegation",
                schema: "wf",
                table: "Delegation");

            migrationBuilder.DropIndex(
                name: "IX_Delegation_TenantId_Delegator",
                schema: "wf",
                table: "Delegation");

            migrationBuilder.DropIndex(
                name: "UX_Delegation_TenantId_Id",
                schema: "wf",
                table: "Delegation");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Deal",
                schema: "crm",
                table: "Deal");

            migrationBuilder.DropIndex(
                name: "IX_Deal_TenantId_Booking",
                schema: "crm",
                table: "Deal");

            migrationBuilder.DropIndex(
                name: "IX_Deal_TenantId_Company",
                schema: "crm",
                table: "Deal");

            migrationBuilder.DropIndex(
                name: "IX_Deal_TenantId_Owner",
                schema: "crm",
                table: "Deal");

            migrationBuilder.DropIndex(
                name: "IX_Deal_TenantId_Stage",
                schema: "crm",
                table: "Deal");

            migrationBuilder.DropIndex(
                name: "UX_Deal_TenantId_Id",
                schema: "crm",
                table: "Deal");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Cycle",
                schema: "perf",
                table: "Cycle");

            migrationBuilder.DropIndex(
                name: "UX_Cycle_TenantId_Id",
                schema: "perf",
                table: "Cycle");

            migrationBuilder.DropPrimaryKey(
                name: "PK_CurrencyRate",
                schema: "mdm",
                table: "CurrencyRate");

            migrationBuilder.DropIndex(
                name: "UX_CurrencyRate_TenantId_Id",
                schema: "mdm",
                table: "CurrencyRate");

            migrationBuilder.DropIndex(
                name: "UX_CurrencyRate_TenantId_Pair_Month",
                schema: "mdm",
                table: "CurrencyRate");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Course",
                schema: "lms",
                table: "Course");

            migrationBuilder.DropIndex(
                name: "UX_Course_TenantId_Code",
                schema: "lms",
                table: "Course");

            migrationBuilder.DropIndex(
                name: "UX_Course_TenantId_Id",
                schema: "lms",
                table: "Course");

            migrationBuilder.DropPrimaryKey(
                name: "PK_CostCenter",
                schema: "org",
                table: "CostCenter");

            migrationBuilder.DropIndex(
                name: "UX_CostCenter_TenantId_Code",
                schema: "org",
                table: "CostCenter");

            migrationBuilder.DropIndex(
                name: "UX_CostCenter_TenantId_Id",
                schema: "org",
                table: "CostCenter");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Conversation",
                schema: "ai",
                table: "Conversation");

            migrationBuilder.DropIndex(
                name: "IX_Conversation_TenantId_User_Activity",
                schema: "ai",
                table: "Conversation");

            migrationBuilder.DropIndex(
                name: "UX_Conversation_TenantId_Id",
                schema: "ai",
                table: "Conversation");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Contract",
                schema: "ctr",
                table: "Contract");

            migrationBuilder.DropIndex(
                name: "IX_Contract_TenantId_Client",
                schema: "ctr",
                table: "Contract");

            migrationBuilder.DropIndex(
                name: "IX_Contract_TenantId_Status_EndDate",
                schema: "ctr",
                table: "Contract");

            migrationBuilder.DropIndex(
                name: "UX_Contract_TenantId_Id",
                schema: "ctr",
                table: "Contract");

            migrationBuilder.DropIndex(
                name: "UX_Contract_TenantId_Number",
                schema: "ctr",
                table: "Contract");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Contact",
                schema: "crm",
                table: "Contact");

            migrationBuilder.DropIndex(
                name: "IX_Contact_TenantId_Company",
                schema: "crm",
                table: "Contact");

            migrationBuilder.DropIndex(
                name: "IX_Contact_TenantId_Email",
                schema: "crm",
                table: "Contact");

            migrationBuilder.DropIndex(
                name: "UX_Contact_TenantId_Id",
                schema: "crm",
                table: "Contact");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ComplianceRegistration",
                schema: "cmp",
                table: "ComplianceRegistration");

            migrationBuilder.DropIndex(
                name: "IX_ComplianceRegistration_TenantId_Expires",
                schema: "cmp",
                table: "ComplianceRegistration");

            migrationBuilder.DropIndex(
                name: "UX_ComplianceRegistration_TenantId_Id",
                schema: "cmp",
                table: "ComplianceRegistration");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ComplianceObligation",
                schema: "cmp",
                table: "ComplianceObligation");

            migrationBuilder.DropIndex(
                name: "UX_ComplianceObligation_TenantId_Code",
                schema: "cmp",
                table: "ComplianceObligation");

            migrationBuilder.DropIndex(
                name: "UX_ComplianceObligation_TenantId_Id",
                schema: "cmp",
                table: "ComplianceObligation");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ComplianceFiling",
                schema: "cmp",
                table: "ComplianceFiling");

            migrationBuilder.DropIndex(
                name: "IX_ComplianceFiling_ObligationId",
                schema: "cmp",
                table: "ComplianceFiling");

            migrationBuilder.DropIndex(
                name: "IX_ComplianceFiling_TenantId_Status_Due",
                schema: "cmp",
                table: "ComplianceFiling");

            migrationBuilder.DropIndex(
                name: "UX_ComplianceFiling_TenantId_Id",
                schema: "cmp",
                table: "ComplianceFiling");

            migrationBuilder.DropIndex(
                name: "UX_ComplianceFiling_TenantId_Obligation_Period",
                schema: "cmp",
                table: "ComplianceFiling");

            migrationBuilder.DropPrimaryKey(
                name: "PK_CompensationRevision",
                schema: "comp",
                table: "CompensationRevision");

            migrationBuilder.DropIndex(
                name: "IX_CompensationRevision_TenantId_Cycle",
                schema: "comp",
                table: "CompensationRevision");

            migrationBuilder.DropIndex(
                name: "IX_CompensationRevision_TenantId_Employee_Date",
                schema: "comp",
                table: "CompensationRevision");

            migrationBuilder.DropIndex(
                name: "UX_CompensationRevision_TenantId_Id",
                schema: "comp",
                table: "CompensationRevision");

            migrationBuilder.DropPrimaryKey(
                name: "PK_CompensationCycle",
                schema: "comp",
                table: "CompensationCycle");

            migrationBuilder.DropIndex(
                name: "UX_CompensationCycle_TenantId_Id",
                schema: "comp",
                table: "CompensationCycle");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Company",
                schema: "org",
                table: "Company");

            migrationBuilder.DropIndex(
                name: "UX_Company_TenantId_Code",
                schema: "org",
                table: "Company");

            migrationBuilder.DropIndex(
                name: "UX_Company_TenantId_Id",
                schema: "org",
                table: "Company");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Company",
                schema: "crm",
                table: "Company");

            migrationBuilder.DropIndex(
                name: "IX_Company_TenantId_Client",
                schema: "crm",
                table: "Company");

            migrationBuilder.DropIndex(
                name: "IX_Company_TenantId_Domain",
                schema: "crm",
                table: "Company");

            migrationBuilder.DropIndex(
                name: "IX_Company_TenantId_NameKey",
                schema: "crm",
                table: "Company");

            migrationBuilder.DropIndex(
                name: "IX_Company_TenantId_Owner",
                schema: "crm",
                table: "Company");

            migrationBuilder.DropIndex(
                name: "UX_Company_TenantId_Id",
                schema: "crm",
                table: "Company");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ClientContact",
                schema: "crm",
                table: "ClientContact");

            migrationBuilder.DropIndex(
                name: "IX_ClientContact_TenantId_Client",
                schema: "crm",
                table: "ClientContact");

            migrationBuilder.DropIndex(
                name: "UX_ClientContact_TenantId_Client_Primary",
                schema: "crm",
                table: "ClientContact");

            migrationBuilder.DropIndex(
                name: "UX_ClientContact_TenantId_Id",
                schema: "crm",
                table: "ClientContact");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Client",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropIndex(
                name: "IX_Client_TenantId_Name",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropIndex(
                name: "IX_Client_TenantId_Partner",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropIndex(
                name: "UX_Client_TenantId_Code",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropIndex(
                name: "UX_Client_TenantId_Id",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ClearanceItem",
                schema: "sep",
                table: "ClearanceItem");

            migrationBuilder.DropIndex(
                name: "IX_ClearanceItem_TenantId_Case",
                schema: "sep",
                table: "ClearanceItem");

            migrationBuilder.DropIndex(
                name: "IX_ClearanceItem_TenantId_Owner_Status",
                schema: "sep",
                table: "ClearanceItem");

            migrationBuilder.DropIndex(
                name: "UX_ClearanceItem_TenantId_Id",
                schema: "sep",
                table: "ClearanceItem");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Claim",
                schema: "exp",
                table: "Claim");

            migrationBuilder.DropIndex(
                name: "IX_Claim_TenantId_Employee_Status",
                schema: "exp",
                table: "Claim");

            migrationBuilder.DropIndex(
                name: "IX_Claim_TenantId_TravelRequest",
                schema: "exp",
                table: "Claim");

            migrationBuilder.DropIndex(
                name: "UX_Claim_TenantId_Id",
                schema: "exp",
                table: "Claim");

            migrationBuilder.DropIndex(
                name: "UX_Claim_TenantId_Number",
                schema: "exp",
                table: "Claim");

            migrationBuilder.DropPrimaryKey(
                name: "PK_CheckInSettings",
                schema: "prj",
                table: "CheckInSettings");

            migrationBuilder.DropIndex(
                name: "UX_CheckInSettings_TenantId",
                schema: "prj",
                table: "CheckInSettings");

            migrationBuilder.DropIndex(
                name: "UX_CheckInSettings_TenantId_Id",
                schema: "prj",
                table: "CheckInSettings");

            migrationBuilder.DropPrimaryKey(
                name: "PK_CheckIn",
                schema: "goal",
                table: "CheckIn");

            migrationBuilder.DropIndex(
                name: "IX_CheckIn_TenantId_Goal",
                schema: "goal",
                table: "CheckIn");

            migrationBuilder.DropIndex(
                name: "UX_CheckIn_TenantId_Id",
                schema: "goal",
                table: "CheckIn");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ChannelRoute",
                schema: "stu",
                table: "ChannelRoute");

            migrationBuilder.DropIndex(
                name: "UX_ChannelRoute_TenantId_Channel",
                schema: "stu",
                table: "ChannelRoute");

            migrationBuilder.DropIndex(
                name: "UX_ChannelRoute_TenantId_Id",
                schema: "stu",
                table: "ChannelRoute");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ChangeRequest",
                schema: "prj",
                table: "ChangeRequest");

            migrationBuilder.DropIndex(
                name: "UX_ChangeRequest_TenantId_Id",
                schema: "prj",
                table: "ChangeRequest");

            migrationBuilder.DropPrimaryKey(
                name: "PK_CelebrationWish",
                schema: "eng",
                table: "CelebrationWish");

            migrationBuilder.DropIndex(
                name: "IX_CelebrationWish_TenantId_Kind_Day",
                schema: "eng",
                table: "CelebrationWish");

            migrationBuilder.DropIndex(
                name: "UX_CelebrationWish_TenantId_Employee_Kind_Day",
                schema: "eng",
                table: "CelebrationWish");

            migrationBuilder.DropIndex(
                name: "UX_CelebrationWish_TenantId_Id",
                schema: "eng",
                table: "CelebrationWish");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Category",
                schema: "hd",
                table: "Category");

            migrationBuilder.DropIndex(
                name: "UX_Category_TenantId_Code",
                schema: "hd",
                table: "Category");

            migrationBuilder.DropIndex(
                name: "UX_Category_TenantId_Id",
                schema: "hd",
                table: "Category");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Category",
                schema: "exp",
                table: "Category");

            migrationBuilder.DropIndex(
                name: "UX_Category_TenantId_Code",
                schema: "exp",
                table: "Category");

            migrationBuilder.DropIndex(
                name: "UX_Category_TenantId_Id",
                schema: "exp",
                table: "Category");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Category",
                schema: "ast",
                table: "Category");

            migrationBuilder.DropIndex(
                name: "UX_Category_TenantId_Code",
                schema: "ast",
                table: "Category");

            migrationBuilder.DropIndex(
                name: "UX_Category_TenantId_Id",
                schema: "ast",
                table: "Category");

            migrationBuilder.DropPrimaryKey(
                name: "PK_CatalogItem",
                schema: "rwd",
                table: "CatalogItem");

            migrationBuilder.DropIndex(
                name: "UX_CatalogItem_TenantId_Id",
                schema: "rwd",
                table: "CatalogItem");

            migrationBuilder.DropPrimaryKey(
                name: "PK_CaseEvent",
                schema: "sep",
                table: "CaseEvent");

            migrationBuilder.DropIndex(
                name: "IX_CaseEvent_CaseId",
                schema: "sep",
                table: "CaseEvent");

            migrationBuilder.DropIndex(
                name: "IX_CaseEvent_TenantId_Case",
                schema: "sep",
                table: "CaseEvent");

            migrationBuilder.DropIndex(
                name: "UX_CaseEvent_TenantId_Id",
                schema: "sep",
                table: "CaseEvent");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Case",
                schema: "sep",
                table: "Case");

            migrationBuilder.DropIndex(
                name: "IX_Case_TenantId_Employee",
                schema: "sep",
                table: "Case");

            migrationBuilder.DropIndex(
                name: "IX_Case_TenantId_Status_LastDay",
                schema: "sep",
                table: "Case");

            migrationBuilder.DropIndex(
                name: "UX_Case_TenantId_Id",
                schema: "sep",
                table: "Case");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Case",
                schema: "onb",
                table: "Case");

            migrationBuilder.DropIndex(
                name: "IX_Case_TenantId_Employee",
                schema: "onb",
                table: "Case");

            migrationBuilder.DropIndex(
                name: "IX_Case_TenantId_Status",
                schema: "onb",
                table: "Case");

            migrationBuilder.DropIndex(
                name: "UX_Case_TenantId_Id",
                schema: "onb",
                table: "Case");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Candidate",
                schema: "rec",
                table: "Candidate");

            migrationBuilder.DropIndex(
                name: "IX_Candidate_TenantId_Email",
                schema: "rec",
                table: "Candidate");

            migrationBuilder.DropIndex(
                name: "IX_Candidate_TenantId_Mobile",
                schema: "rec",
                table: "Candidate");

            migrationBuilder.DropIndex(
                name: "UX_Candidate_TenantId_Id",
                schema: "rec",
                table: "Candidate");

            migrationBuilder.DropIndex(
                name: "UX_Candidate_TenantId_Number",
                schema: "rec",
                table: "Candidate");

            migrationBuilder.DropPrimaryKey(
                name: "PK_CampaignRecipient",
                schema: "crm",
                table: "CampaignRecipient");

            migrationBuilder.DropIndex(
                name: "IX_CampaignRecipient_TenantId_Campaign_Status",
                schema: "crm",
                table: "CampaignRecipient");

            migrationBuilder.DropIndex(
                name: "IX_CampaignRecipient_TenantId_SentAt",
                schema: "crm",
                table: "CampaignRecipient");

            migrationBuilder.DropIndex(
                name: "IX_CampaignRecipient_TenantId_Token",
                schema: "crm",
                table: "CampaignRecipient");

            migrationBuilder.DropIndex(
                name: "UX_CampaignRecipient_TenantId_Campaign_Email",
                schema: "crm",
                table: "CampaignRecipient");

            migrationBuilder.DropIndex(
                name: "UX_CampaignRecipient_TenantId_Id",
                schema: "crm",
                table: "CampaignRecipient");

            migrationBuilder.DropPrimaryKey(
                name: "PK_CampaignMessage",
                schema: "crm",
                table: "CampaignMessage");

            migrationBuilder.DropIndex(
                name: "IX_CampaignMessage_TenantId_State",
                schema: "crm",
                table: "CampaignMessage");

            migrationBuilder.DropIndex(
                name: "UX_CampaignMessage_TenantId_Campaign",
                schema: "crm",
                table: "CampaignMessage");

            migrationBuilder.DropIndex(
                name: "UX_CampaignMessage_TenantId_Id",
                schema: "crm",
                table: "CampaignMessage");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Campaign",
                schema: "crm",
                table: "Campaign");

            migrationBuilder.DropIndex(
                name: "UX_Campaign_TenantId_Id",
                schema: "crm",
                table: "Campaign");

            migrationBuilder.DropPrimaryKey(
                name: "PK_BusinessUnit",
                schema: "org",
                table: "BusinessUnit");

            migrationBuilder.DropIndex(
                name: "UX_BusinessUnit_TenantId_Code",
                schema: "org",
                table: "BusinessUnit");

            migrationBuilder.DropIndex(
                name: "UX_BusinessUnit_TenantId_Id",
                schema: "org",
                table: "BusinessUnit");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Budget",
                schema: "rwd",
                table: "Budget");

            migrationBuilder.DropIndex(
                name: "UX_Budget_TenantId_Id",
                schema: "rwd",
                table: "Budget");

            migrationBuilder.DropIndex(
                name: "UX_Budget_TenantId_Year_Department",
                schema: "rwd",
                table: "Budget");

            migrationBuilder.DropPrimaryKey(
                name: "PK_BookingAttachment",
                schema: "sales",
                table: "BookingAttachment");

            migrationBuilder.DropIndex(
                name: "IX_BookingAttachment_TenantId_Booking",
                schema: "sales",
                table: "BookingAttachment");

            migrationBuilder.DropIndex(
                name: "UX_BookingAttachment_TenantId_Id",
                schema: "sales",
                table: "BookingAttachment");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Booking",
                schema: "sales",
                table: "Booking");

            migrationBuilder.DropIndex(
                name: "IX_Booking_TenantId_Owner",
                schema: "sales",
                table: "Booking");

            migrationBuilder.DropIndex(
                name: "IX_Booking_TenantId_Project",
                schema: "sales",
                table: "Booking");

            migrationBuilder.DropIndex(
                name: "IX_Booking_TenantId_Year_Status",
                schema: "sales",
                table: "Booking");

            migrationBuilder.DropIndex(
                name: "UX_Booking_TenantId_Id",
                schema: "sales",
                table: "Booking");

            migrationBuilder.DropIndex(
                name: "UX_Booking_TenantId_Reference",
                schema: "sales",
                table: "Booking");

            migrationBuilder.DropPrimaryKey(
                name: "PK_BoardColumn",
                schema: "prj",
                table: "BoardColumn");

            migrationBuilder.DropIndex(
                name: "UX_BoardColumn_TenantId_Id",
                schema: "prj",
                table: "BoardColumn");

            migrationBuilder.DropPrimaryKey(
                name: "PK_BillingRequest",
                schema: "pfin",
                table: "BillingRequest");

            migrationBuilder.DropIndex(
                name: "IX_BillingRequest_TenantId_Invoice",
                schema: "pfin",
                table: "BillingRequest");

            migrationBuilder.DropIndex(
                name: "IX_BillingRequest_TenantId_Project",
                schema: "pfin",
                table: "BillingRequest");

            migrationBuilder.DropIndex(
                name: "IX_BillingRequest_TenantId_Status",
                schema: "pfin",
                table: "BillingRequest");

            migrationBuilder.DropIndex(
                name: "UX_BillingRequest_TenantId_Id",
                schema: "pfin",
                table: "BillingRequest");

            migrationBuilder.DropIndex(
                name: "UX_BillingRequest_TenantId_Milestone_Live",
                schema: "pfin",
                table: "BillingRequest");

            migrationBuilder.DropPrimaryKey(
                name: "PK_BillingAttachment",
                schema: "pfin",
                table: "BillingAttachment");

            migrationBuilder.DropIndex(
                name: "IX_BillingAttachment_TenantId_Milestone",
                schema: "pfin",
                table: "BillingAttachment");

            migrationBuilder.DropIndex(
                name: "UX_BillingAttachment_TenantId_Id",
                schema: "pfin",
                table: "BillingAttachment");

            migrationBuilder.DropPrimaryKey(
                name: "PK_BenefitPlan",
                schema: "ben",
                table: "BenefitPlan");

            migrationBuilder.DropIndex(
                name: "UX_BenefitPlan_TenantId_Code",
                schema: "ben",
                table: "BenefitPlan");

            migrationBuilder.DropIndex(
                name: "UX_BenefitPlan_TenantId_Id",
                schema: "ben",
                table: "BenefitPlan");

            migrationBuilder.DropPrimaryKey(
                name: "PK_BenefitEnrollment",
                schema: "ben",
                table: "BenefitEnrollment");

            migrationBuilder.DropIndex(
                name: "IX_BenefitEnrollment_PlanId",
                schema: "ben",
                table: "BenefitEnrollment");

            migrationBuilder.DropIndex(
                name: "IX_BenefitEnrollment_TenantId_Employee_Plan",
                schema: "ben",
                table: "BenefitEnrollment");

            migrationBuilder.DropIndex(
                name: "IX_BenefitEnrollment_TenantId_Plan_Status",
                schema: "ben",
                table: "BenefitEnrollment");

            migrationBuilder.DropIndex(
                name: "UX_BenefitEnrollment_TenantId_Id",
                schema: "ben",
                table: "BenefitEnrollment");

            migrationBuilder.DropPrimaryKey(
                name: "PK_BackgroundCheck",
                schema: "rec",
                table: "BackgroundCheck");

            migrationBuilder.DropIndex(
                name: "IX_BackgroundCheck_TenantId_Candidate",
                schema: "rec",
                table: "BackgroundCheck");

            migrationBuilder.DropIndex(
                name: "UX_BackgroundCheck_TenantId_Id",
                schema: "rec",
                table: "BackgroundCheck");

            migrationBuilder.DropPrimaryKey(
                name: "PK_AutomationDelivery",
                schema: "stu",
                table: "AutomationDelivery");

            migrationBuilder.DropIndex(
                name: "IX_AutomationDelivery_TenantId_Created",
                schema: "stu",
                table: "AutomationDelivery");

            migrationBuilder.DropIndex(
                name: "IX_AutomationDelivery_TenantId_Status_Next",
                schema: "stu",
                table: "AutomationDelivery");

            migrationBuilder.DropIndex(
                name: "UX_AutomationDelivery_TenantId_Automation_Event",
                schema: "stu",
                table: "AutomationDelivery");

            migrationBuilder.DropIndex(
                name: "UX_AutomationDelivery_TenantId_Id",
                schema: "stu",
                table: "AutomationDelivery");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Automation",
                schema: "stu",
                table: "Automation");

            migrationBuilder.DropIndex(
                name: "IX_Automation_TenantId_Trigger",
                schema: "stu",
                table: "Automation");

            migrationBuilder.DropIndex(
                name: "UX_Automation_TenantId_Id",
                schema: "stu",
                table: "Automation");

            migrationBuilder.DropPrimaryKey(
                name: "PK_AuditLog",
                schema: "platform",
                table: "AuditLog");

            migrationBuilder.DropIndex(
                name: "IX_AuditLog_TenantId_EntityType_EntityId_OccurredDate",
                schema: "platform",
                table: "AuditLog");

            migrationBuilder.DropIndex(
                name: "IX_AuditLog_TenantId_OccurredDate",
                schema: "platform",
                table: "AuditLog");

            migrationBuilder.DropIndex(
                name: "UX_AuditLog_TenantId_Id",
                schema: "platform",
                table: "AuditLog");

            migrationBuilder.DropPrimaryKey(
                name: "PK_AudiencePerson",
                schema: "crm",
                table: "AudiencePerson");

            migrationBuilder.DropIndex(
                name: "UX_AudiencePerson_TenantId_Audience_Email",
                schema: "crm",
                table: "AudiencePerson");

            migrationBuilder.DropIndex(
                name: "UX_AudiencePerson_TenantId_Id",
                schema: "crm",
                table: "AudiencePerson");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Audience",
                schema: "crm",
                table: "Audience");

            migrationBuilder.DropIndex(
                name: "UX_Audience_TenantId_Id",
                schema: "crm",
                table: "Audience");

            migrationBuilder.DropPrimaryKey(
                name: "PK_AttendancePunch",
                schema: "att",
                table: "AttendancePunch");

            migrationBuilder.DropIndex(
                name: "IX_AttendancePunch_TenantId_Employee_At",
                schema: "att",
                table: "AttendancePunch");

            migrationBuilder.DropIndex(
                name: "UX_AttendancePunch_TenantId_Id",
                schema: "att",
                table: "AttendancePunch");

            migrationBuilder.DropPrimaryKey(
                name: "PK_AttendanceProfile",
                schema: "att",
                table: "AttendanceProfile");

            migrationBuilder.DropIndex(
                name: "UX_AttendanceProfile_TenantId_Employee",
                schema: "att",
                table: "AttendanceProfile");

            migrationBuilder.DropIndex(
                name: "UX_AttendanceProfile_TenantId_Id",
                schema: "att",
                table: "AttendanceProfile");

            migrationBuilder.DropPrimaryKey(
                name: "PK_AttendanceDevice",
                schema: "att",
                table: "AttendanceDevice");

            migrationBuilder.DropIndex(
                name: "UX_AttendanceDevice_TenantId_Code",
                schema: "att",
                table: "AttendanceDevice");

            migrationBuilder.DropIndex(
                name: "UX_AttendanceDevice_TenantId_Id",
                schema: "att",
                table: "AttendanceDevice");

            migrationBuilder.DropPrimaryKey(
                name: "PK_AttendanceDay",
                schema: "att",
                table: "AttendanceDay");

            migrationBuilder.DropIndex(
                name: "IX_AttendanceDay_TenantId_Date_Status",
                schema: "att",
                table: "AttendanceDay");

            migrationBuilder.DropIndex(
                name: "UX_AttendanceDay_TenantId_Employee_Date",
                schema: "att",
                table: "AttendanceDay");

            migrationBuilder.DropIndex(
                name: "UX_AttendanceDay_TenantId_Id",
                schema: "att",
                table: "AttendanceDay");

            migrationBuilder.DropPrimaryKey(
                name: "PK_AssetEvent",
                schema: "ast",
                table: "AssetEvent");

            migrationBuilder.DropIndex(
                name: "IX_AssetEvent_TenantId_Asset",
                schema: "ast",
                table: "AssetEvent");

            migrationBuilder.DropIndex(
                name: "UX_AssetEvent_TenantId_Id",
                schema: "ast",
                table: "AssetEvent");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Asset",
                schema: "ast",
                table: "Asset");

            migrationBuilder.DropIndex(
                name: "IX_Asset_TenantId_AssignedEmployee",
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

            migrationBuilder.DropIndex(
                name: "IX_Asset_TenantId_Status",
                schema: "ast",
                table: "Asset");

            migrationBuilder.DropIndex(
                name: "UX_Asset_TenantId_Id",
                schema: "ast",
                table: "Asset");

            migrationBuilder.DropIndex(
                name: "UX_Asset_TenantId_Tag",
                schema: "ast",
                table: "Asset");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Application",
                schema: "rec",
                table: "Application");

            migrationBuilder.DropIndex(
                name: "IX_Application_RequisitionId",
                schema: "rec",
                table: "Application");

            migrationBuilder.DropIndex(
                name: "IX_Application_TenantId_Candidate",
                schema: "rec",
                table: "Application");

            migrationBuilder.DropIndex(
                name: "UX_Application_TenantId_Id",
                schema: "rec",
                table: "Application");

            migrationBuilder.DropIndex(
                name: "UX_Application_TenantId_Requisition_Candidate",
                schema: "rec",
                table: "Application");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ApiKey",
                schema: "iam",
                table: "ApiKey");

            migrationBuilder.DropIndex(
                name: "UX_ApiKey_TenantId_Id",
                schema: "iam",
                table: "ApiKey");

            migrationBuilder.DropIndex(
                name: "UX_ApiKey_TenantId_Prefix",
                schema: "iam",
                table: "ApiKey");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Alumni",
                schema: "sep",
                table: "Alumni");

            migrationBuilder.DropIndex(
                name: "UX_Alumni_TenantId_Employee",
                schema: "sep",
                table: "Alumni");

            migrationBuilder.DropIndex(
                name: "UX_Alumni_TenantId_Id",
                schema: "sep",
                table: "Alumni");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Agency",
                schema: "rec",
                table: "Agency");

            migrationBuilder.DropIndex(
                name: "UX_Agency_TenantId_Id",
                schema: "rec",
                table: "Agency");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Activity",
                schema: "crm",
                table: "Activity");

            migrationBuilder.DropIndex(
                name: "IX_Activity_TenantId_Assignee",
                schema: "crm",
                table: "Activity");

            migrationBuilder.DropIndex(
                name: "IX_Activity_TenantId_Company",
                schema: "crm",
                table: "Activity");

            migrationBuilder.DropIndex(
                name: "IX_Activity_TenantId_Deal",
                schema: "crm",
                table: "Activity");

            migrationBuilder.DropIndex(
                name: "IX_Activity_TenantId_Lead",
                schema: "crm",
                table: "Activity");

            migrationBuilder.DropIndex(
                name: "UX_Activity_TenantId_Id",
                schema: "crm",
                table: "Activity");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Action",
                schema: "ai",
                table: "Action");

            migrationBuilder.DropIndex(
                name: "IX_Action_TenantId_User_Status",
                schema: "ai",
                table: "Action");

            migrationBuilder.DropIndex(
                name: "UX_Action_TenantId_Id",
                schema: "ai",
                table: "Action");

            migrationBuilder.DropPrimaryKey(
                name: "PK_AccumulatedHours",
                schema: "pfin",
                table: "AccumulatedHours");

            migrationBuilder.DropIndex(
                name: "IX_AccumulatedHours_TenantId_Project_Employee",
                schema: "pfin",
                table: "AccumulatedHours");

            migrationBuilder.DropIndex(
                name: "IX_AccumulatedHours_TenantId_Request",
                schema: "pfin",
                table: "AccumulatedHours");

            migrationBuilder.DropIndex(
                name: "UX_AccumulatedHours_TenantId_Id",
                schema: "pfin",
                table: "AccumulatedHours");

            migrationBuilder.DropPrimaryKey(
                name: "PK_AbsenceAlert",
                schema: "sep",
                table: "AbsenceAlert");

            migrationBuilder.DropIndex(
                name: "IX_AbsenceAlert_TenantId_Employee",
                schema: "sep",
                table: "AbsenceAlert");

            migrationBuilder.DropIndex(
                name: "IX_AbsenceAlert_TenantId_Status",
                schema: "sep",
                table: "AbsenceAlert");

            migrationBuilder.DropIndex(
                name: "UX_AbsenceAlert_TenantId_Id",
                schema: "sep",
                table: "AbsenceAlert");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "wfp",
                table: "WorkforcePlanLine");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "wfp",
                table: "WorkforcePlan");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "wf",
                table: "WorkflowTask");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "wf",
                table: "WorkflowInstance");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "wf",
                table: "WorkflowDefinition");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "wf",
                table: "WorkflowAction");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "comp",
                table: "VariablePayAward");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "iam",
                table: "UserRole");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "iam",
                table: "User");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "exp",
                table: "TravelRequest");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ai",
                table: "ToolCall");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "TicketSla");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "hd",
                table: "TicketComment");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "hd",
                table: "TicketAttachment");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "hd",
                table: "Ticket");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "onb",
                table: "Template");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "hd",
                table: "Team");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pay",
                table: "TaxDeclaration");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "TaskWatcher");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "TaskSavedView");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "TaskDependency");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "TaskComment");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "TaskCodeLink");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "TaskActivity");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "onb",
                table: "Task");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "Target");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "car",
                table: "TalentAssessment");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "eng",
                table: "SurveyResponse");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "eng",
                table: "SurveyInvitation");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "eng",
                table: "Survey");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "Suppression");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "car",
                table: "SuccessionPlan");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ast",
                table: "StockMovement");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ast",
                table: "StockItem");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "cmp",
                table: "StatutoryRule");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "Stage");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "iam",
                table: "SsoProvider");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "Sprint");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ntf",
                table: "SmsMessage");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "skl",
                table: "Skill");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "sep",
                table: "ShowCause");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "shf",
                table: "ShiftSwapRequest");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "shf",
                table: "ShiftAssignment");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "shf",
                table: "Shift");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "sep",
                table: "SettlementLine");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "sep",
                table: "Settlement");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "rwd",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "onb",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "SequenceEnrollment");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "Sequence");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "ScoringRule");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "rec",
                table: "Scorecard");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pay",
                table: "SalaryStructure");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pay",
                table: "SalaryComponent");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "comp",
                table: "SalaryBand");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "rwd",
                table: "Rule");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "shf",
                table: "RosterOverride");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "org",
                table: "Role");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "iam",
                table: "Role");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "perf",
                table: "Review");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "res",
                table: "ResourceTransfer");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "res",
                table: "ResourceRequest");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "res",
                table: "ResourceProfile");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "res",
                table: "ResourceCandidate");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "rec",
                table: "Requisition");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "Requirement");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "hd",
                table: "RequestType");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ast",
                table: "Request");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ins",
                table: "ReportSubscription");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "loan",
                table: "Repayment");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "att",
                table: "RegularizationRequest");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "rec",
                table: "Referral");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "rwd",
                table: "Redemption");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "rec",
                table: "RecruitmentSettings");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "rwd",
                table: "RecognitionType");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "rwd",
                table: "RecognitionCheer");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "rwd",
                table: "Recognition");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "iam",
                table: "RecentPage");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "RaidItem");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "stu",
                table: "ProvisioningSetting");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "stu",
                table: "ProvisionedAccount");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "Proposal");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "car",
                table: "Promotion");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "ProjectTemplate");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "ProjectTeamMember");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "ProjectTask");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "ProjectStatusHistory");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "ProjectSlaPolicy");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "ProjectRole");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pfin",
                table: "ProjectRate");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "ProjectPhase");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pfin",
                table: "ProjectOutcomeUnits");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "ProjectMilestone");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "ProjectMeeting");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pfin",
                table: "ProjectInvoiceLine");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pfin",
                table: "ProjectInvoice");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "ProjectHealthSnapshot");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "ProjectHealthSettings");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pfin",
                table: "ProjectFinancialSnapshot");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pfin",
                table: "ProjectFinanceProfile");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pfin",
                table: "ProjectCreditNote");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pfin",
                table: "ProjectCost");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "ProjectCheckIn");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pfin",
                table: "ProjectBudgetLine");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "Project");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "PresalesRequest");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pol",
                table: "PolicyVersion");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pol",
                table: "PolicyAcknowledgement");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "sep",
                table: "Policy");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pol",
                table: "Policy");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "rwd",
                table: "PointEntry");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ast",
                table: "Place");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "loan",
                table: "Perquisite");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pay",
                table: "Payslip");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pay",
                table: "PayrollSettings");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pay",
                table: "PayrollRunItem");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pay",
                table: "PayrollRun");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pay",
                table: "PayrollInput");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "lms",
                table: "Path");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "car",
                table: "Path");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "iam",
                table: "PasswordPolicy");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "Partner");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "messaging",
                table: "OutboxMessage");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "rec",
                table: "Offer");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "sep",
                table: "OffboardingTemplate");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "sep",
                table: "OffboardingTask");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ntf",
                table: "NotificationTemplate");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ntf",
                table: "NotificationPreference");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "sep",
                table: "NoticeRule");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "MilestoneActivity");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ai",
                table: "Message");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "MeetingAction");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "MarketingSettings");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "wfp",
                table: "ManpowerRequest");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "mdm",
                table: "LookupValue");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "org",
                table: "Location");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "loan",
                table: "LoanType");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "loan",
                table: "Loan");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "exp",
                table: "Line");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "org",
                table: "Level");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "lv",
                table: "LeaveType");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "lv",
                table: "LeaveRequestAttachment");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "lv",
                table: "LeaveRequest");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "lv",
                table: "LeavePolicy");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "lv",
                table: "LeavePlanItem");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "lv",
                table: "LeavePlanAssignment");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "lv",
                table: "LeavePlan");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "lv",
                table: "LeaveLedgerEntry");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "lv",
                table: "LeaveCostCenterAssignment");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "Lead");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "hd",
                table: "KnowledgeArticle");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "goal",
                table: "KeyResult");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "rec",
                table: "JobPosting");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pfin",
                table: "InvoiceWriteOff");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pfin",
                table: "InvoicePayment");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pfin",
                table: "InvoiceDispute");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "rec",
                table: "Interview");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ins",
                table: "IntegrationRun");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ins",
                table: "IntegrationConnection");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "loan",
                table: "Instalment");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "messaging",
                table: "InboxMessage");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ntf",
                table: "InAppNotification");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "perf",
                table: "ImprovementPlan");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ins",
                table: "ImportRun");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "lv",
                table: "HolidayCalendar");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "lv",
                table: "Holiday");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "emp",
                table: "HireDraft");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "sep",
                table: "HandoverItem");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "Handover");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "goal",
                table: "Goal");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "sales",
                table: "FormField");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "perf",
                table: "Feedback");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "eng",
                table: "FeatureBanner");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "sep",
                table: "ExitSurveyResponse");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "sep",
                table: "ExitSurvey");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "sep",
                table: "ExitInterview");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "Estimate");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "comp",
                table: "EquityGrant");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "lms",
                table: "Enrollment");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "emp",
                table: "EmploymentRecord");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "emp",
                table: "EmployeeWorkExperience");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "skl",
                table: "EmployeeSkill");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pay",
                table: "EmployeeSalary");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "lv",
                table: "EmployeeLeavePlan");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "emp",
                table: "EmployeeEducation");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "emp",
                table: "EmployeeDependent");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "skl",
                table: "EmployeeCertification");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "emp",
                table: "Employee");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "emp",
                table: "EmergencyContact");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "EmailTemplate");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ntf",
                table: "EmailSender");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ntf",
                table: "EmailMessage");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ntf",
                table: "EmailLogSetting");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "doc",
                table: "DocumentVersion");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "doc",
                table: "DocumentType");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "doc",
                table: "DocumentTemplate");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "doc",
                table: "DocumentSignature");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "doc",
                table: "Document");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "org",
                table: "Designation");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "org",
                table: "Department");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "wf",
                table: "Delegation");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "Deal");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "perf",
                table: "Cycle");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "mdm",
                table: "CurrencyRate");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "lms",
                table: "Course");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "org",
                table: "CostCenter");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ai",
                table: "Conversation");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ctr",
                table: "Contract");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "Contact");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "cmp",
                table: "ComplianceRegistration");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "cmp",
                table: "ComplianceObligation");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "cmp",
                table: "ComplianceFiling");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "comp",
                table: "CompensationRevision");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "comp",
                table: "CompensationCycle");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "org",
                table: "Company");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "Company");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "ClientContact");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "sep",
                table: "ClearanceItem");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "exp",
                table: "Claim");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "CheckInSettings");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "goal",
                table: "CheckIn");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "stu",
                table: "ChannelRoute");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "ChangeRequest");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "eng",
                table: "CelebrationWish");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "hd",
                table: "Category");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "exp",
                table: "Category");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ast",
                table: "Category");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "rwd",
                table: "CatalogItem");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "sep",
                table: "CaseEvent");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "sep",
                table: "Case");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "onb",
                table: "Case");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "rec",
                table: "Candidate");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "CampaignRecipient");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "CampaignMessage");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "Campaign");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "org",
                table: "BusinessUnit");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "rwd",
                table: "Budget");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "sales",
                table: "BookingAttachment");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "sales",
                table: "Booking");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "prj",
                table: "BoardColumn");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pfin",
                table: "BillingRequest");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pfin",
                table: "BillingAttachment");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ben",
                table: "BenefitPlan");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ben",
                table: "BenefitEnrollment");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "rec",
                table: "BackgroundCheck");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "stu",
                table: "AutomationDelivery");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "stu",
                table: "Automation");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "platform",
                table: "AuditLog");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "AudiencePerson");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "Audience");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "att",
                table: "AttendancePunch");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "att",
                table: "AttendanceProfile");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "att",
                table: "AttendanceDevice");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "att",
                table: "AttendanceDay");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ast",
                table: "AssetEvent");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ast",
                table: "Asset");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "rec",
                table: "Application");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "iam",
                table: "ApiKey");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "sep",
                table: "Alumni");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "rec",
                table: "Agency");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "crm",
                table: "Activity");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "ai",
                table: "Action");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "pfin",
                table: "AccumulatedHours");

            migrationBuilder.DropColumn(
                name: "TenantId",
                schema: "sep",
                table: "AbsenceAlert");

            migrationBuilder.RenameIndex(
                name: "IX_WorkforcePlanLine_PlanId",
                schema: "wfp",
                table: "WorkforcePlanLine",
                newName: "IX_WorkforcePlanLine_Plan");

            migrationBuilder.RenameIndex(
                name: "IX_ToolCall_ConversationId",
                schema: "ai",
                table: "ToolCall",
                newName: "IX_ToolCall_Conversation");

            migrationBuilder.RenameIndex(
                name: "IX_TicketComment_TicketId",
                schema: "hd",
                table: "TicketComment",
                newName: "IX_TicketComment_Ticket");

            migrationBuilder.RenameIndex(
                name: "IX_TicketAttachment_TicketId",
                schema: "hd",
                table: "TicketAttachment",
                newName: "IX_TicketAttachment_Ticket");

            migrationBuilder.RenameIndex(
                name: "IX_Task_CaseId",
                schema: "onb",
                table: "Task",
                newName: "IX_Task_Case");

            migrationBuilder.RenameIndex(
                name: "IX_SurveyResponse_SurveyId",
                schema: "eng",
                table: "SurveyResponse",
                newName: "IX_SurveyResponse_Survey");

            migrationBuilder.RenameIndex(
                name: "IX_StockMovement_StockItemId",
                schema: "ast",
                table: "StockMovement",
                newName: "IX_StockMovement_Item");

            migrationBuilder.RenameIndex(
                name: "IX_SettlementLine_SettlementId",
                schema: "sep",
                table: "SettlementLine",
                newName: "IX_SettlementLine_Settlement");

            migrationBuilder.RenameIndex(
                name: "IX_Repayment_LoanId",
                schema: "loan",
                table: "Repayment",
                newName: "IX_Repayment_Loan");

            migrationBuilder.RenameIndex(
                name: "IX_Referral_CandidateId",
                schema: "rec",
                table: "Referral",
                newName: "IX_Referral_Candidate");

            migrationBuilder.RenameIndex(
                name: "IX_ProjectTask_SprintId",
                schema: "prj",
                table: "ProjectTask",
                newName: "IX_ProjectTask_Sprint");

            migrationBuilder.RenameIndex(
                name: "IX_Place_ParentId",
                schema: "ast",
                table: "Place",
                newName: "IX_Place_Parent");

            migrationBuilder.RenameIndex(
                name: "IX_Payslip_RunId",
                schema: "pay",
                table: "Payslip",
                newName: "IX_Payslip_Run");

            migrationBuilder.RenameIndex(
                name: "IX_Offer_ApplicationId",
                schema: "rec",
                table: "Offer",
                newName: "IX_Offer_Application");

            migrationBuilder.RenameIndex(
                name: "IX_OffboardingTask_CaseId",
                schema: "sep",
                table: "OffboardingTask",
                newName: "IX_OffboardingTask_Case");

            migrationBuilder.RenameIndex(
                name: "IX_Line_ClaimId",
                schema: "exp",
                table: "Line",
                newName: "IX_Line_Claim");

            migrationBuilder.RenameIndex(
                name: "IX_LeaveRequestAttachment_RequestId",
                schema: "lv",
                table: "LeaveRequestAttachment",
                newName: "IX_LeaveRequestAttachment_Request");

            migrationBuilder.RenameIndex(
                name: "IX_KeyResult_GoalId",
                schema: "goal",
                table: "KeyResult",
                newName: "IX_KeyResult_Goal");

            migrationBuilder.RenameIndex(
                name: "IX_InvoiceWriteOff_InvoiceId",
                schema: "pfin",
                table: "InvoiceWriteOff",
                newName: "IX_InvoiceWriteOff_Invoice");

            migrationBuilder.RenameIndex(
                name: "IX_InvoicePayment_InvoiceId",
                schema: "pfin",
                table: "InvoicePayment",
                newName: "IX_InvoicePayment_Invoice");

            migrationBuilder.RenameIndex(
                name: "IX_InvoiceDispute_InvoiceId",
                schema: "pfin",
                table: "InvoiceDispute",
                newName: "IX_InvoiceDispute_Invoice");

            migrationBuilder.RenameIndex(
                name: "IX_Interview_ApplicationId",
                schema: "rec",
                table: "Interview",
                newName: "IX_Interview_Application");

            migrationBuilder.RenameIndex(
                name: "IX_HandoverItem_CaseId",
                schema: "sep",
                table: "HandoverItem",
                newName: "IX_HandoverItem_Case");

            migrationBuilder.RenameIndex(
                name: "IX_Goal_ParentGoalId",
                schema: "goal",
                table: "Goal",
                newName: "IX_Goal_Parent");

            migrationBuilder.RenameIndex(
                name: "IX_Enrollment_CourseId",
                schema: "lms",
                table: "Enrollment",
                newName: "IX_Enrollment_Course");

            migrationBuilder.RenameIndex(
                name: "IX_Department_ParentDepartmentId",
                schema: "org",
                table: "Department",
                newName: "IX_Department_Parent");

            migrationBuilder.RenameIndex(
                name: "IX_CompensationRevision_CycleId",
                schema: "comp",
                table: "CompensationRevision",
                newName: "IX_CompensationRevision_Cycle");

            migrationBuilder.RenameIndex(
                name: "IX_ClientContact_ClientId",
                schema: "crm",
                table: "ClientContact",
                newName: "IX_ClientContact_Client");

            migrationBuilder.RenameIndex(
                name: "IX_Client_PartnerId",
                schema: "crm",
                table: "Client",
                newName: "IX_Client_Partner");

            migrationBuilder.RenameIndex(
                name: "IX_ClearanceItem_CaseId",
                schema: "sep",
                table: "ClearanceItem",
                newName: "IX_ClearanceItem_Case");

            migrationBuilder.RenameIndex(
                name: "IX_CheckIn_GoalId",
                schema: "goal",
                table: "CheckIn",
                newName: "IX_CheckIn_Goal");

            migrationBuilder.RenameIndex(
                name: "IX_BookingAttachment_BookingId",
                schema: "sales",
                table: "BookingAttachment",
                newName: "IX_BookingAttachment_Booking");

            migrationBuilder.RenameIndex(
                name: "IX_BackgroundCheck_CandidateId",
                schema: "rec",
                table: "BackgroundCheck",
                newName: "IX_BackgroundCheck_Candidate");

            migrationBuilder.RenameIndex(
                name: "IX_AssetEvent_AssetId",
                schema: "ast",
                table: "AssetEvent",
                newName: "IX_AssetEvent_Asset");

            migrationBuilder.RenameIndex(
                name: "IX_Asset_PlaceId",
                schema: "ast",
                table: "Asset",
                newName: "IX_Asset_Place");

            migrationBuilder.RenameIndex(
                name: "IX_Application_CandidateId",
                schema: "rec",
                table: "Application",
                newName: "IX_Application_Candidate");

            migrationBuilder.AddPrimaryKey(
                name: "PK_WorkforcePlanLine",
                schema: "wfp",
                table: "WorkforcePlanLine",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_WorkforcePlan",
                schema: "wfp",
                table: "WorkforcePlan",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_WorkflowTask",
                schema: "wf",
                table: "WorkflowTask",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_WorkflowInstance",
                schema: "wf",
                table: "WorkflowInstance",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_WorkflowDefinition",
                schema: "wf",
                table: "WorkflowDefinition",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_WorkflowAction",
                schema: "wf",
                table: "WorkflowAction",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_VariablePayAward",
                schema: "comp",
                table: "VariablePayAward",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_UserRole",
                schema: "iam",
                table: "UserRole",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_User",
                schema: "iam",
                table: "User",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_TravelRequest",
                schema: "exp",
                table: "TravelRequest",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ToolCall",
                schema: "ai",
                table: "ToolCall",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_TicketSla",
                schema: "prj",
                table: "TicketSla",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_TicketComment",
                schema: "hd",
                table: "TicketComment",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_TicketAttachment",
                schema: "hd",
                table: "TicketAttachment",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Ticket",
                schema: "hd",
                table: "Ticket",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Template",
                schema: "onb",
                table: "Template",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Team",
                schema: "hd",
                table: "Team",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_TaxDeclaration",
                schema: "pay",
                table: "TaxDeclaration",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_TaskWatcher",
                schema: "prj",
                table: "TaskWatcher",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_TaskSavedView",
                schema: "prj",
                table: "TaskSavedView",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_TaskDependency",
                schema: "prj",
                table: "TaskDependency",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_TaskComment",
                schema: "prj",
                table: "TaskComment",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_TaskCodeLink",
                schema: "prj",
                table: "TaskCodeLink",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_TaskActivity",
                schema: "prj",
                table: "TaskActivity",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Task",
                schema: "onb",
                table: "Task",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Target",
                schema: "crm",
                table: "Target",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_TalentAssessment",
                schema: "car",
                table: "TalentAssessment",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_SurveyResponse",
                schema: "eng",
                table: "SurveyResponse",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_SurveyInvitation",
                schema: "eng",
                table: "SurveyInvitation",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Survey",
                schema: "eng",
                table: "Survey",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Suppression",
                schema: "crm",
                table: "Suppression",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_SuccessionPlan",
                schema: "car",
                table: "SuccessionPlan",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_StockMovement",
                schema: "ast",
                table: "StockMovement",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_StockItem",
                schema: "ast",
                table: "StockItem",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_StatutoryRule",
                schema: "cmp",
                table: "StatutoryRule",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Stage",
                schema: "crm",
                table: "Stage",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_SsoProvider",
                schema: "iam",
                table: "SsoProvider",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Sprint",
                schema: "prj",
                table: "Sprint",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_SmsMessage",
                schema: "ntf",
                table: "SmsMessage",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Skill",
                schema: "skl",
                table: "Skill",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ShowCause",
                schema: "sep",
                table: "ShowCause",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ShiftSwapRequest",
                schema: "shf",
                table: "ShiftSwapRequest",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ShiftAssignment",
                schema: "shf",
                table: "ShiftAssignment",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Shift",
                schema: "shf",
                table: "Shift",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_SettlementLine",
                schema: "sep",
                table: "SettlementLine",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Settlement",
                schema: "sep",
                table: "Settlement",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Settings",
                schema: "rwd",
                table: "Settings",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Settings",
                schema: "onb",
                table: "Settings",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Settings",
                schema: "crm",
                table: "Settings",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_SequenceEnrollment",
                schema: "crm",
                table: "SequenceEnrollment",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Sequence",
                schema: "crm",
                table: "Sequence",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ScoringRule",
                schema: "crm",
                table: "ScoringRule",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Scorecard",
                schema: "rec",
                table: "Scorecard",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_SalaryStructure",
                schema: "pay",
                table: "SalaryStructure",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_SalaryComponent",
                schema: "pay",
                table: "SalaryComponent",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_SalaryBand",
                schema: "comp",
                table: "SalaryBand",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Rule",
                schema: "rwd",
                table: "Rule",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_RosterOverride",
                schema: "shf",
                table: "RosterOverride",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Role",
                schema: "org",
                table: "Role",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Role",
                schema: "iam",
                table: "Role",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Review",
                schema: "perf",
                table: "Review",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ResourceTransfer",
                schema: "res",
                table: "ResourceTransfer",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ResourceRequest",
                schema: "res",
                table: "ResourceRequest",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ResourceProfile",
                schema: "res",
                table: "ResourceProfile",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ResourceCandidate",
                schema: "res",
                table: "ResourceCandidate",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Requisition",
                schema: "rec",
                table: "Requisition",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Requirement",
                schema: "prj",
                table: "Requirement",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_RequestType",
                schema: "hd",
                table: "RequestType",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Request",
                schema: "ast",
                table: "Request",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ReportSubscription",
                schema: "ins",
                table: "ReportSubscription",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Repayment",
                schema: "loan",
                table: "Repayment",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_RegularizationRequest",
                schema: "att",
                table: "RegularizationRequest",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Referral",
                schema: "rec",
                table: "Referral",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Redemption",
                schema: "rwd",
                table: "Redemption",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_RecruitmentSettings",
                schema: "rec",
                table: "RecruitmentSettings",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_RecognitionType",
                schema: "rwd",
                table: "RecognitionType",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_RecognitionCheer",
                schema: "rwd",
                table: "RecognitionCheer",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Recognition",
                schema: "rwd",
                table: "Recognition",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_RecentPage",
                schema: "iam",
                table: "RecentPage",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_RaidItem",
                schema: "prj",
                table: "RaidItem",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProvisioningSetting",
                schema: "stu",
                table: "ProvisioningSetting",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProvisionedAccount",
                schema: "stu",
                table: "ProvisionedAccount",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Proposal",
                schema: "crm",
                table: "Proposal",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Promotion",
                schema: "car",
                table: "Promotion",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProjectTemplate",
                schema: "prj",
                table: "ProjectTemplate",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProjectTeamMember",
                schema: "prj",
                table: "ProjectTeamMember",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProjectTask",
                schema: "prj",
                table: "ProjectTask",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProjectStatusHistory",
                schema: "prj",
                table: "ProjectStatusHistory",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProjectSlaPolicy",
                schema: "prj",
                table: "ProjectSlaPolicy",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProjectRole",
                schema: "prj",
                table: "ProjectRole",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProjectRate",
                schema: "pfin",
                table: "ProjectRate",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProjectPhase",
                schema: "prj",
                table: "ProjectPhase",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProjectOutcomeUnits",
                schema: "pfin",
                table: "ProjectOutcomeUnits",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProjectMilestone",
                schema: "prj",
                table: "ProjectMilestone",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProjectMeeting",
                schema: "prj",
                table: "ProjectMeeting",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProjectInvoiceLine",
                schema: "pfin",
                table: "ProjectInvoiceLine",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProjectInvoice",
                schema: "pfin",
                table: "ProjectInvoice",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProjectHealthSnapshot",
                schema: "prj",
                table: "ProjectHealthSnapshot",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProjectHealthSettings",
                schema: "prj",
                table: "ProjectHealthSettings",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProjectFinancialSnapshot",
                schema: "pfin",
                table: "ProjectFinancialSnapshot",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProjectFinanceProfile",
                schema: "pfin",
                table: "ProjectFinanceProfile",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProjectCreditNote",
                schema: "pfin",
                table: "ProjectCreditNote",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProjectCost",
                schema: "pfin",
                table: "ProjectCost",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProjectCheckIn",
                schema: "prj",
                table: "ProjectCheckIn",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProjectBudgetLine",
                schema: "pfin",
                table: "ProjectBudgetLine",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Project",
                schema: "prj",
                table: "Project",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_PresalesRequest",
                schema: "crm",
                table: "PresalesRequest",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_PolicyVersion",
                schema: "pol",
                table: "PolicyVersion",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_PolicyAcknowledgement",
                schema: "pol",
                table: "PolicyAcknowledgement",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Policy",
                schema: "sep",
                table: "Policy",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Policy",
                schema: "pol",
                table: "Policy",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_PointEntry",
                schema: "rwd",
                table: "PointEntry",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Place",
                schema: "ast",
                table: "Place",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Perquisite",
                schema: "loan",
                table: "Perquisite",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Payslip",
                schema: "pay",
                table: "Payslip",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_PayrollSettings",
                schema: "pay",
                table: "PayrollSettings",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_PayrollRunItem",
                schema: "pay",
                table: "PayrollRunItem",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_PayrollRun",
                schema: "pay",
                table: "PayrollRun",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_PayrollInput",
                schema: "pay",
                table: "PayrollInput",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Path",
                schema: "lms",
                table: "Path",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Path",
                schema: "car",
                table: "Path",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_PasswordPolicy",
                schema: "iam",
                table: "PasswordPolicy",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Partner",
                schema: "crm",
                table: "Partner",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Offer",
                schema: "rec",
                table: "Offer",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_OffboardingTemplate",
                schema: "sep",
                table: "OffboardingTemplate",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_OffboardingTask",
                schema: "sep",
                table: "OffboardingTask",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_NotificationTemplate",
                schema: "ntf",
                table: "NotificationTemplate",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_NotificationPreference",
                schema: "ntf",
                table: "NotificationPreference",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_NoticeRule",
                schema: "sep",
                table: "NoticeRule",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_MilestoneActivity",
                schema: "prj",
                table: "MilestoneActivity",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Message",
                schema: "ai",
                table: "Message",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_MeetingAction",
                schema: "prj",
                table: "MeetingAction",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_MarketingSettings",
                schema: "crm",
                table: "MarketingSettings",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ManpowerRequest",
                schema: "wfp",
                table: "ManpowerRequest",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_LookupValue",
                schema: "mdm",
                table: "LookupValue",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Location",
                schema: "org",
                table: "Location",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_LoanType",
                schema: "loan",
                table: "LoanType",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Loan",
                schema: "loan",
                table: "Loan",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Line",
                schema: "exp",
                table: "Line",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Level",
                schema: "org",
                table: "Level",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_LeaveType",
                schema: "lv",
                table: "LeaveType",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_LeaveRequestAttachment",
                schema: "lv",
                table: "LeaveRequestAttachment",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_LeaveRequest",
                schema: "lv",
                table: "LeaveRequest",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_LeavePolicy",
                schema: "lv",
                table: "LeavePolicy",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_LeavePlanItem",
                schema: "lv",
                table: "LeavePlanItem",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_LeavePlanAssignment",
                schema: "lv",
                table: "LeavePlanAssignment",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_LeavePlan",
                schema: "lv",
                table: "LeavePlan",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_LeaveLedgerEntry",
                schema: "lv",
                table: "LeaveLedgerEntry",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_LeaveCostCenterAssignment",
                schema: "lv",
                table: "LeaveCostCenterAssignment",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Lead",
                schema: "crm",
                table: "Lead",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_KnowledgeArticle",
                schema: "hd",
                table: "KnowledgeArticle",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_KeyResult",
                schema: "goal",
                table: "KeyResult",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_JobPosting",
                schema: "rec",
                table: "JobPosting",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_InvoiceWriteOff",
                schema: "pfin",
                table: "InvoiceWriteOff",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_InvoicePayment",
                schema: "pfin",
                table: "InvoicePayment",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_InvoiceDispute",
                schema: "pfin",
                table: "InvoiceDispute",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Interview",
                schema: "rec",
                table: "Interview",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_IntegrationRun",
                schema: "ins",
                table: "IntegrationRun",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_IntegrationConnection",
                schema: "ins",
                table: "IntegrationConnection",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Instalment",
                schema: "loan",
                table: "Instalment",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_InAppNotification",
                schema: "ntf",
                table: "InAppNotification",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ImprovementPlan",
                schema: "perf",
                table: "ImprovementPlan",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ImportRun",
                schema: "ins",
                table: "ImportRun",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_HolidayCalendar",
                schema: "lv",
                table: "HolidayCalendar",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Holiday",
                schema: "lv",
                table: "Holiday",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_HireDraft",
                schema: "emp",
                table: "HireDraft",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_HandoverItem",
                schema: "sep",
                table: "HandoverItem",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Handover",
                schema: "crm",
                table: "Handover",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Goal",
                schema: "goal",
                table: "Goal",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_FormField",
                schema: "sales",
                table: "FormField",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Feedback",
                schema: "perf",
                table: "Feedback",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_FeatureBanner",
                schema: "eng",
                table: "FeatureBanner",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ExitSurveyResponse",
                schema: "sep",
                table: "ExitSurveyResponse",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ExitSurvey",
                schema: "sep",
                table: "ExitSurvey",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ExitInterview",
                schema: "sep",
                table: "ExitInterview",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Estimate",
                schema: "crm",
                table: "Estimate",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_EquityGrant",
                schema: "comp",
                table: "EquityGrant",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Enrollment",
                schema: "lms",
                table: "Enrollment",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_EmploymentRecord",
                schema: "emp",
                table: "EmploymentRecord",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_EmployeeWorkExperience",
                schema: "emp",
                table: "EmployeeWorkExperience",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_EmployeeSkill",
                schema: "skl",
                table: "EmployeeSkill",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_EmployeeSalary",
                schema: "pay",
                table: "EmployeeSalary",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_EmployeeLeavePlan",
                schema: "lv",
                table: "EmployeeLeavePlan",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_EmployeeEducation",
                schema: "emp",
                table: "EmployeeEducation",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_EmployeeDependent",
                schema: "emp",
                table: "EmployeeDependent",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_EmployeeCertification",
                schema: "skl",
                table: "EmployeeCertification",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Employee",
                schema: "emp",
                table: "Employee",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_EmergencyContact",
                schema: "emp",
                table: "EmergencyContact",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_EmailTemplate",
                schema: "crm",
                table: "EmailTemplate",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_EmailSender",
                schema: "ntf",
                table: "EmailSender",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_EmailMessage",
                schema: "ntf",
                table: "EmailMessage",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_EmailLogSetting",
                schema: "ntf",
                table: "EmailLogSetting",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_DocumentVersion",
                schema: "doc",
                table: "DocumentVersion",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_DocumentType",
                schema: "doc",
                table: "DocumentType",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_DocumentTemplate",
                schema: "doc",
                table: "DocumentTemplate",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_DocumentSignature",
                schema: "doc",
                table: "DocumentSignature",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Document",
                schema: "doc",
                table: "Document",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Designation",
                schema: "org",
                table: "Designation",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Department",
                schema: "org",
                table: "Department",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Delegation",
                schema: "wf",
                table: "Delegation",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Deal",
                schema: "crm",
                table: "Deal",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Cycle",
                schema: "perf",
                table: "Cycle",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_CurrencyRate",
                schema: "mdm",
                table: "CurrencyRate",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Course",
                schema: "lms",
                table: "Course",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_CostCenter",
                schema: "org",
                table: "CostCenter",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Conversation",
                schema: "ai",
                table: "Conversation",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Contract",
                schema: "ctr",
                table: "Contract",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Contact",
                schema: "crm",
                table: "Contact",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ComplianceRegistration",
                schema: "cmp",
                table: "ComplianceRegistration",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ComplianceObligation",
                schema: "cmp",
                table: "ComplianceObligation",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ComplianceFiling",
                schema: "cmp",
                table: "ComplianceFiling",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_CompensationRevision",
                schema: "comp",
                table: "CompensationRevision",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_CompensationCycle",
                schema: "comp",
                table: "CompensationCycle",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Company",
                schema: "org",
                table: "Company",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Company",
                schema: "crm",
                table: "Company",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ClientContact",
                schema: "crm",
                table: "ClientContact",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Client",
                schema: "crm",
                table: "Client",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ClearanceItem",
                schema: "sep",
                table: "ClearanceItem",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Claim",
                schema: "exp",
                table: "Claim",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_CheckInSettings",
                schema: "prj",
                table: "CheckInSettings",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_CheckIn",
                schema: "goal",
                table: "CheckIn",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ChannelRoute",
                schema: "stu",
                table: "ChannelRoute",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ChangeRequest",
                schema: "prj",
                table: "ChangeRequest",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_CelebrationWish",
                schema: "eng",
                table: "CelebrationWish",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Category",
                schema: "hd",
                table: "Category",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Category",
                schema: "exp",
                table: "Category",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Category",
                schema: "ast",
                table: "Category",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_CatalogItem",
                schema: "rwd",
                table: "CatalogItem",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_CaseEvent",
                schema: "sep",
                table: "CaseEvent",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Case",
                schema: "sep",
                table: "Case",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Case",
                schema: "onb",
                table: "Case",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Candidate",
                schema: "rec",
                table: "Candidate",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_CampaignRecipient",
                schema: "crm",
                table: "CampaignRecipient",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_CampaignMessage",
                schema: "crm",
                table: "CampaignMessage",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Campaign",
                schema: "crm",
                table: "Campaign",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_BusinessUnit",
                schema: "org",
                table: "BusinessUnit",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Budget",
                schema: "rwd",
                table: "Budget",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_BookingAttachment",
                schema: "sales",
                table: "BookingAttachment",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Booking",
                schema: "sales",
                table: "Booking",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_BoardColumn",
                schema: "prj",
                table: "BoardColumn",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_BillingRequest",
                schema: "pfin",
                table: "BillingRequest",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_BillingAttachment",
                schema: "pfin",
                table: "BillingAttachment",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_BenefitPlan",
                schema: "ben",
                table: "BenefitPlan",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_BenefitEnrollment",
                schema: "ben",
                table: "BenefitEnrollment",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_BackgroundCheck",
                schema: "rec",
                table: "BackgroundCheck",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_AutomationDelivery",
                schema: "stu",
                table: "AutomationDelivery",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Automation",
                schema: "stu",
                table: "Automation",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_AuditLog",
                schema: "platform",
                table: "AuditLog",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_AudiencePerson",
                schema: "crm",
                table: "AudiencePerson",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Audience",
                schema: "crm",
                table: "Audience",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_AttendancePunch",
                schema: "att",
                table: "AttendancePunch",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_AttendanceProfile",
                schema: "att",
                table: "AttendanceProfile",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_AttendanceDevice",
                schema: "att",
                table: "AttendanceDevice",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_AttendanceDay",
                schema: "att",
                table: "AttendanceDay",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_AssetEvent",
                schema: "ast",
                table: "AssetEvent",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Asset",
                schema: "ast",
                table: "Asset",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Application",
                schema: "rec",
                table: "Application",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ApiKey",
                schema: "iam",
                table: "ApiKey",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Alumni",
                schema: "sep",
                table: "Alumni",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Agency",
                schema: "rec",
                table: "Agency",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Activity",
                schema: "crm",
                table: "Activity",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Action",
                schema: "ai",
                table: "Action",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_AccumulatedHours",
                schema: "pfin",
                table: "AccumulatedHours",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_AbsenceAlert",
                schema: "sep",
                table: "AbsenceAlert",
                column: "Id");

            migrationBuilder.CreateTable(
                name: "LicenceCopy",
                schema: "platform",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    CustomerCode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Json = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ReadDate = table.Column<DateTime>(type: "datetime2(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LicenceCopy", x => x.Id);
                },
                comment: "One row: the organisation's profile and licence as last read from the register, used while the register cannot be reached.");

            migrationBuilder.CreateIndex(
                name: "IX_WorkforcePlan_Year",
                schema: "wfp",
                table: "WorkforcePlan",
                column: "Year");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowTask_Assignee_Status",
                schema: "wf",
                table: "WorkflowTask",
                columns: new[] { "AssigneeEmployeeId", "Status", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowTask_Status_DueDate",
                schema: "wf",
                table: "WorkflowTask",
                columns: new[] { "Status", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowInstance_Requester",
                schema: "wf",
                table: "WorkflowInstance",
                columns: new[] { "RequesterEmployeeId", "SubmittedDate" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowInstance_Status",
                schema: "wf",
                table: "WorkflowInstance",
                columns: new[] { "Status", "SubmittedDate" });

            migrationBuilder.CreateIndex(
                name: "UX_WorkflowInstance_Subject_Open",
                schema: "wf",
                table: "WorkflowInstance",
                columns: new[] { "SubjectType", "SubjectId" },
                unique: true,
                filter: "[Status] IN (1, 4) AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_WorkflowDefinition_Code",
                schema: "wf",
                table: "WorkflowDefinition",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_WorkflowDefinition_SubjectType_Active",
                schema: "wf",
                table: "WorkflowDefinition",
                column: "SubjectType",
                unique: true,
                filter: "[IsActive] = 1 AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowAction_InstanceId",
                schema: "wf",
                table: "WorkflowAction",
                columns: new[] { "InstanceId", "OccurredDate" });

            migrationBuilder.CreateIndex(
                name: "IX_VariablePayAward_Employee_Month",
                schema: "comp",
                table: "VariablePayAward",
                columns: new[] { "EmployeeId", "PayoutMonth" });

            migrationBuilder.CreateIndex(
                name: "IX_UserRole_RoleId",
                schema: "iam",
                table: "UserRole",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "IX_UserRole_UserId",
                schema: "iam",
                table: "UserRole",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "UX_UserRole_Assignment",
                schema: "iam",
                table: "UserRole",
                columns: new[] { "UserId", "RoleId", "ScopeType", "ScopeId" },
                unique: true,
                filter: "[IsDeleted] = 0 AND [ValidTo] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UX_User_EmployeeId",
                schema: "iam",
                table: "User",
                column: "EmployeeId",
                unique: true,
                filter: "[EmployeeId] IS NOT NULL AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_User_NormalizedEmail",
                schema: "iam",
                table: "User",
                column: "NormalizedEmail",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_TravelRequest_Employee",
                schema: "exp",
                table: "TravelRequest",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "UX_TravelRequest_Number",
                schema: "exp",
                table: "TravelRequest",
                column: "Number",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_TicketSla_Project",
                schema: "prj",
                table: "TicketSla",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_TicketSla_Sweep",
                schema: "prj",
                table: "TicketSla",
                columns: new[] { "ResolvedAt", "ResolutionDueAt" });

            migrationBuilder.CreateIndex(
                name: "UX_TicketSla_Task",
                schema: "prj",
                table: "TicketSla",
                column: "TaskId",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Ticket_Approver",
                schema: "hd",
                table: "Ticket",
                column: "ApproverEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Ticket_Assignee",
                schema: "hd",
                table: "Ticket",
                column: "AssigneeEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Ticket_Requester",
                schema: "hd",
                table: "Ticket",
                column: "RequesterEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Ticket_Status",
                schema: "hd",
                table: "Ticket",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "UX_Ticket_Number",
                schema: "hd",
                table: "Ticket",
                column: "Number",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Team_Name",
                schema: "hd",
                table: "Team",
                column: "Name",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_TaxDeclaration_Employee_Year",
                schema: "pay",
                table: "TaxDeclaration",
                columns: new[] { "EmployeeId", "FinancialYear" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_TaskWatcher_Task_Employee",
                schema: "prj",
                table: "TaskWatcher",
                columns: new[] { "TaskId", "EmployeeId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_TaskSavedView_Project_Owner",
                schema: "prj",
                table: "TaskSavedView",
                columns: new[] { "ProjectId", "OwnerEmployeeId" });

            migrationBuilder.CreateIndex(
                name: "UX_TaskDependency_Pair",
                schema: "prj",
                table: "TaskDependency",
                columns: new[] { "PredecessorTaskId", "SuccessorTaskId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_TaskComment_Task",
                schema: "prj",
                table: "TaskComment",
                column: "TaskId");

            migrationBuilder.CreateIndex(
                name: "UX_TaskCodeLink_Task_External",
                schema: "prj",
                table: "TaskCodeLink",
                columns: new[] { "TaskId", "Provider", "Kind", "ExternalId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_TaskActivity_Task_At",
                schema: "prj",
                table: "TaskActivity",
                columns: new[] { "TaskId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_Task_Assignee_Status",
                schema: "onb",
                table: "Task",
                columns: new[] { "AssigneeEmployeeId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_Target_Quarter_Owner",
                schema: "crm",
                table: "Target",
                columns: new[] { "Year", "Quarter", "OwnerEmployeeId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_TalentAssessment_Employee_On",
                schema: "car",
                table: "TalentAssessment",
                columns: new[] { "EmployeeId", "AssessedOn" });

            migrationBuilder.CreateIndex(
                name: "IX_SurveyInvitation_Employee",
                schema: "eng",
                table: "SurveyInvitation",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "UX_SurveyInvitation_Survey_Employee",
                schema: "eng",
                table: "SurveyInvitation",
                columns: new[] { "SurveyId", "EmployeeId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Survey_Status",
                schema: "eng",
                table: "Survey",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "UX_Suppression_Value",
                schema: "crm",
                table: "Suppression",
                column: "Value",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_StockItem_Store_Name",
                schema: "ast",
                table: "StockItem",
                columns: new[] { "StorePlaceId", "Name" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_StatutoryRule_Type_State",
                schema: "cmp",
                table: "StatutoryRule",
                columns: new[] { "Type", "StateCode", "EffectiveFrom" });

            migrationBuilder.CreateIndex(
                name: "UX_StatutoryRule_Code_Version",
                schema: "cmp",
                table: "StatutoryRule",
                columns: new[] { "Code", "Version" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Stage_SortOrder",
                schema: "crm",
                table: "Stage",
                column: "SortOrder");

            migrationBuilder.CreateIndex(
                name: "UX_SsoProvider_Key",
                schema: "iam",
                table: "SsoProvider",
                column: "Key",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Sprint_Project_Active",
                schema: "prj",
                table: "Sprint",
                column: "ProjectId",
                unique: true,
                filter: "[Status] = 2 AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_SmsMessage_Created",
                schema: "ntf",
                table: "SmsMessage",
                column: "CreatedDate");

            migrationBuilder.CreateIndex(
                name: "UX_Skill_Code",
                schema: "skl",
                table: "Skill",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ShowCause_Employee",
                schema: "sep",
                table: "ShowCause",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_ShowCause_Status",
                schema: "sep",
                table: "ShowCause",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_ShiftSwapRequest_Requester",
                schema: "shf",
                table: "ShiftSwapRequest",
                columns: new[] { "RequesterEmployeeId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_ShiftAssignment_Employee",
                schema: "shf",
                table: "ShiftAssignment",
                columns: new[] { "EmployeeId", "EffectiveFrom" });

            migrationBuilder.CreateIndex(
                name: "UX_Shift_Code",
                schema: "shf",
                table: "Shift",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Shift_Default",
                schema: "shf",
                table: "Shift",
                column: "IsDefault",
                unique: true,
                filter: "[IsDefault] = 1 AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Settlement_Case",
                schema: "sep",
                table: "Settlement",
                column: "CaseId",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_SequenceEnrollment_Lead",
                schema: "crm",
                table: "SequenceEnrollment",
                column: "LeadId");

            migrationBuilder.CreateIndex(
                name: "IX_SequenceEnrollment_Status",
                schema: "crm",
                table: "SequenceEnrollment",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_ScoringRule_SortOrder",
                schema: "crm",
                table: "ScoringRule",
                column: "SortOrder");

            migrationBuilder.CreateIndex(
                name: "IX_Scorecard_Application",
                schema: "rec",
                table: "Scorecard",
                column: "ApplicationId");

            migrationBuilder.CreateIndex(
                name: "UX_Scorecard_Interview_Interviewer",
                schema: "rec",
                table: "Scorecard",
                columns: new[] { "InterviewId", "InterviewerEmployeeId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_SalaryStructure_Code",
                schema: "pay",
                table: "SalaryStructure",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_SalaryComponent_Code",
                schema: "pay",
                table: "SalaryComponent",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_SalaryBand_Level_Currency_From",
                schema: "comp",
                table: "SalaryBand",
                columns: new[] { "LevelId", "Currency", "EffectiveFrom" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_RosterOverride_Employee_Date",
                schema: "shf",
                table: "RosterOverride",
                columns: new[] { "EmployeeId", "Date" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Role_Code",
                schema: "org",
                table: "Role",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Role_NormalizedName",
                schema: "iam",
                table: "Role",
                column: "NormalizedName",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Review_Employee",
                schema: "perf",
                table: "Review",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Review_Manager",
                schema: "perf",
                table: "Review",
                column: "ManagerEmployeeId");

            migrationBuilder.CreateIndex(
                name: "UX_Review_Cycle_Employee",
                schema: "perf",
                table: "Review",
                columns: new[] { "CycleId", "EmployeeId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ResourceTransfer_Employee",
                schema: "res",
                table: "ResourceTransfer",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "UX_ResourceTransfer_FromMember_Pending",
                schema: "res",
                table: "ResourceTransfer",
                column: "FromMemberId",
                unique: true,
                filter: "[Status] = 1 AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ResourceRequest_Project",
                schema: "res",
                table: "ResourceRequest",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_ResourceRequest_Status",
                schema: "res",
                table: "ResourceRequest",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "UX_ResourceProfile_Employee",
                schema: "res",
                table: "ResourceProfile",
                column: "EmployeeId",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_ResourceCandidate_Request_Employee",
                schema: "res",
                table: "ResourceCandidate",
                columns: new[] { "RequestId", "EmployeeId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Requisition_ManpowerRequest",
                schema: "rec",
                table: "Requisition",
                column: "ManpowerRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_Requisition_Status",
                schema: "rec",
                table: "Requisition",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "UX_Requisition_Number",
                schema: "rec",
                table: "Requisition",
                column: "Number",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_RequestType_Category_Name",
                schema: "hd",
                table: "RequestType",
                columns: new[] { "CategoryId", "Name" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Request_Employee",
                schema: "ast",
                table: "Request",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "UX_ReportSubscription_User_Area",
                schema: "ins",
                table: "ReportSubscription",
                columns: new[] { "UserId", "Area" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_RegularizationRequest_Employee_Date",
                schema: "att",
                table: "RegularizationRequest",
                columns: new[] { "EmployeeId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_RegularizationRequest_Status",
                schema: "att",
                table: "RegularizationRequest",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_Referral_Referrer",
                schema: "rec",
                table: "Referral",
                column: "ReferrerEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Redemption_Employee",
                schema: "rwd",
                table: "Redemption",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Redemption_Status",
                schema: "rwd",
                table: "Redemption",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "UX_RecognitionType_Code",
                schema: "rwd",
                table: "RecognitionType",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_RecognitionCheer_Recognition_Employee",
                schema: "rwd",
                table: "RecognitionCheer",
                columns: new[] { "RecognitionId", "EmployeeId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Recognition_Giver_GivenOn",
                schema: "rwd",
                table: "Recognition",
                columns: new[] { "GiverEmployeeId", "GivenOn" });

            migrationBuilder.CreateIndex(
                name: "IX_Recognition_Recipient",
                schema: "rwd",
                table: "Recognition",
                column: "RecipientEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Recognition_Recipient_Sealed",
                schema: "rwd",
                table: "Recognition",
                column: "RecipientEmployeeId",
                filter: "[UnboxedAt] IS NULL AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Recognition_Status_GivenOn",
                schema: "rwd",
                table: "Recognition",
                columns: new[] { "Status", "GivenOn" });

            migrationBuilder.CreateIndex(
                name: "UX_Recognition_Rule_Recipient_Source",
                schema: "rwd",
                table: "Recognition",
                columns: new[] { "RuleId", "RecipientEmployeeId", "SourceKey" },
                unique: true,
                filter: "[RuleId] IS NOT NULL AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_RecentPage_UserId_Route",
                schema: "iam",
                table: "RecentPage",
                columns: new[] { "UserId", "Route" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RaidItem_Kind_Status",
                schema: "prj",
                table: "RaidItem",
                columns: new[] { "Kind", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_ProvisioningSetting_Connection",
                schema: "stu",
                table: "ProvisioningSetting",
                column: "ConnectionId",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ProvisionedAccount_Status_Next",
                schema: "stu",
                table: "ProvisionedAccount",
                columns: new[] { "Status", "NextAttemptAt" });

            migrationBuilder.CreateIndex(
                name: "UX_ProvisionedAccount_Employee_Connection",
                schema: "stu",
                table: "ProvisionedAccount",
                columns: new[] { "EmployeeId", "ConnectionId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Proposal_Deal_Version",
                schema: "crm",
                table: "Proposal",
                columns: new[] { "DealId", "Version" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Promotion_Employee",
                schema: "car",
                table: "Promotion",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Promotion_Status",
                schema: "car",
                table: "Promotion",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "UX_ProjectTemplate_Code",
                schema: "prj",
                table: "ProjectTemplate",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectTeamMember_Employee",
                schema: "prj",
                table: "ProjectTeamMember",
                columns: new[] { "EmployeeId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_ProjectTeamMember_Project_Employee_Role",
                schema: "prj",
                table: "ProjectTeamMember",
                columns: new[] { "ProjectId", "EmployeeId", "ProjectRoleId" },
                unique: true,
                filter: "[Status] = 1 AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectTask_Assignee",
                schema: "prj",
                table: "ProjectTask",
                column: "AssigneeEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectTask_Board",
                schema: "prj",
                table: "ProjectTask",
                columns: new[] { "ProjectId", "ColumnId", "Rank" });

            migrationBuilder.CreateIndex(
                name: "UX_ProjectTask_Project_ExternalKey",
                schema: "prj",
                table: "ProjectTask",
                columns: new[] { "ProjectId", "ExternalKey" },
                unique: true,
                filter: "[ExternalKey] IS NOT NULL AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_ProjectTask_Project_Number",
                schema: "prj",
                table: "ProjectTask",
                columns: new[] { "ProjectId", "Number" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_ProjectSlaPolicy_Project",
                schema: "prj",
                table: "ProjectSlaPolicy",
                column: "ProjectId",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_ProjectRole_Code",
                schema: "prj",
                table: "ProjectRole",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectRate_Project",
                schema: "pfin",
                table: "ProjectRate",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectOutcomeUnits_Project_Date",
                schema: "pfin",
                table: "ProjectOutcomeUnits",
                columns: new[] { "ProjectId", "AcceptedOn" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectMilestone_Status_Date",
                schema: "prj",
                table: "ProjectMilestone",
                columns: new[] { "Status", "PlannedDate" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectInvoiceLine_Project_Kind_Month",
                schema: "pfin",
                table: "ProjectInvoiceLine",
                columns: new[] { "ProjectId", "Kind", "Month" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectInvoice_Project",
                schema: "pfin",
                table: "ProjectInvoice",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "UX_ProjectInvoice_Number",
                schema: "pfin",
                table: "ProjectInvoice",
                column: "Number",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_ProjectHealthSnapshot_Project_Date",
                schema: "prj",
                table: "ProjectHealthSnapshot",
                columns: new[] { "ProjectId", "AssessedOn" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_ProjectFinancialSnapshot_Project_Month",
                schema: "pfin",
                table: "ProjectFinancialSnapshot",
                columns: new[] { "ProjectId", "Month" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_ProjectFinanceProfile_Project",
                schema: "pfin",
                table: "ProjectFinanceProfile",
                column: "ProjectId",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_ProjectCreditNote_Number",
                schema: "pfin",
                table: "ProjectCreditNote",
                column: "Number",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectCost_Project_Date",
                schema: "pfin",
                table: "ProjectCost",
                columns: new[] { "ProjectId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectCheckIn_Employee",
                schema: "prj",
                table: "ProjectCheckIn",
                columns: new[] { "EmployeeId", "PeriodStart" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectCheckIn_Status",
                schema: "prj",
                table: "ProjectCheckIn",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "UX_ProjectCheckIn_Period",
                schema: "prj",
                table: "ProjectCheckIn",
                columns: new[] { "ProjectId", "EmployeeId", "Cadence", "PeriodStart" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_ProjectBudgetLine_Project_Category",
                schema: "pfin",
                table: "ProjectBudgetLine",
                columns: new[] { "ProjectId", "Category" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Project_Client",
                schema: "prj",
                table: "Project",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_Project_Manager",
                schema: "prj",
                table: "Project",
                column: "ProjectManagerEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Project_Status",
                schema: "prj",
                table: "Project",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "UX_Project_Code",
                schema: "prj",
                table: "Project",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Project_DefaultDepartment",
                schema: "prj",
                table: "Project",
                column: "DepartmentId",
                unique: true,
                filter: "[Type] = 10 AND [Status] IN (1, 2) AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_PresalesRequest_Deal",
                schema: "crm",
                table: "PresalesRequest",
                column: "DealId");

            migrationBuilder.CreateIndex(
                name: "IX_PolicyVersion_Status",
                schema: "pol",
                table: "PolicyVersion",
                columns: new[] { "Status", "PolicyId" });

            migrationBuilder.CreateIndex(
                name: "UX_PolicyVersion_Policy_Number",
                schema: "pol",
                table: "PolicyVersion",
                columns: new[] { "PolicyId", "Number" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_PolicyVersion_Policy_Open",
                schema: "pol",
                table: "PolicyVersion",
                column: "PolicyId",
                unique: true,
                filter: "[Status] IN (1, 2) AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_PolicyAcknowledgement_Employee",
                schema: "pol",
                table: "PolicyAcknowledgement",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "UX_PolicyAcknowledgement_Version_Employee",
                schema: "pol",
                table: "PolicyAcknowledgement",
                columns: new[] { "PolicyVersionId", "EmployeeId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Policy_Code",
                schema: "pol",
                table: "Policy",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_PointEntry_Employee_OccurredOn",
                schema: "rwd",
                table: "PointEntry",
                columns: new[] { "EmployeeId", "OccurredOn" });

            migrationBuilder.CreateIndex(
                name: "IX_PointEntry_ExpiresOn",
                schema: "rwd",
                table: "PointEntry",
                column: "ExpiresOn",
                filter: "[RemainingPoints] > 0");

            migrationBuilder.CreateIndex(
                name: "UX_Perquisite_Employee_Month",
                schema: "loan",
                table: "Perquisite",
                columns: new[] { "EmployeeId", "Month" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Payslip_Employee_Period",
                schema: "pay",
                table: "Payslip",
                columns: new[] { "EmployeeId", "Period" });

            migrationBuilder.CreateIndex(
                name: "IX_PayrollRunItem_Employee",
                schema: "pay",
                table: "PayrollRunItem",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollRunItem_Run_Employee",
                schema: "pay",
                table: "PayrollRunItem",
                columns: new[] { "RunId", "EmployeeId" });

            migrationBuilder.CreateIndex(
                name: "IX_PayrollRun_Period",
                schema: "pay",
                table: "PayrollRun",
                column: "Period");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollRun_Source",
                schema: "pay",
                table: "PayrollRun",
                column: "SourceId");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollInput_Period_Employee",
                schema: "pay",
                table: "PayrollInput",
                columns: new[] { "Period", "EmployeeId" });

            migrationBuilder.CreateIndex(
                name: "IX_PayrollInput_Source",
                schema: "pay",
                table: "PayrollInput",
                columns: new[] { "Source", "SourceId" });

            migrationBuilder.CreateIndex(
                name: "UX_Path_Code",
                schema: "lms",
                table: "Path",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Partner_Code",
                schema: "crm",
                table: "Partner",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessage_PublishedDate",
                schema: "messaging",
                table: "OutboxMessage",
                column: "PublishedDate");

            migrationBuilder.CreateIndex(
                name: "UX_Offer_Number",
                schema: "rec",
                table: "Offer",
                column: "Number",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_OffboardingTask_Assignee_Status",
                schema: "sep",
                table: "OffboardingTask",
                columns: new[] { "AssigneeEmployeeId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_NotificationTemplate_Code",
                schema: "ntf",
                table: "NotificationTemplate",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_NotificationPreference_Employee_Event",
                schema: "ntf",
                table: "NotificationPreference",
                columns: new[] { "EmployeeId", "EventCode" });

            migrationBuilder.CreateIndex(
                name: "UX_NotificationPreference_User_Event",
                schema: "ntf",
                table: "NotificationPreference",
                columns: new[] { "UserId", "EventCode" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_MilestoneActivity_Milestone_Employee",
                schema: "prj",
                table: "MilestoneActivity",
                columns: new[] { "MilestoneId", "EmployeeId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Message_Conversation_Sequence",
                schema: "ai",
                table: "Message",
                columns: new[] { "ConversationId", "Sequence" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ManpowerRequest_Department_Status",
                schema: "wfp",
                table: "ManpowerRequest",
                columns: new[] { "DepartmentId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_ManpowerRequest_Number",
                schema: "wfp",
                table: "ManpowerRequest",
                column: "Number",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_LookupValue_ListCode_Parent",
                schema: "mdm",
                table: "LookupValue",
                columns: new[] { "ListCode", "ParentCode", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "UX_LookupValue_ListCode_Code",
                schema: "mdm",
                table: "LookupValue",
                columns: new[] { "ListCode", "Code" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Location_Code",
                schema: "org",
                table: "Location",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_LoanType_Code",
                schema: "loan",
                table: "LoanType",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Loan_Employee_Status",
                schema: "loan",
                table: "Loan",
                columns: new[] { "EmployeeId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Loan_Settlement",
                schema: "loan",
                table: "Loan",
                column: "SettlementId");

            migrationBuilder.CreateIndex(
                name: "UX_Loan_Number",
                schema: "loan",
                table: "Loan",
                column: "Number",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Level_Rank",
                schema: "org",
                table: "Level",
                column: "Rank");

            migrationBuilder.CreateIndex(
                name: "UX_Level_Code",
                schema: "org",
                table: "Level",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_LeaveType_Code",
                schema: "lv",
                table: "LeaveType",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_LeaveRequest_Employee_Start",
                schema: "lv",
                table: "LeaveRequest",
                columns: new[] { "EmployeeId", "StartDate" });

            migrationBuilder.CreateIndex(
                name: "IX_LeaveRequest_Status_Start",
                schema: "lv",
                table: "LeaveRequest",
                columns: new[] { "Status", "StartDate" });

            migrationBuilder.CreateIndex(
                name: "IX_LeavePolicy_Type",
                schema: "lv",
                table: "LeavePolicy",
                columns: new[] { "LeaveTypeId", "EmploymentTypeCode" });

            migrationBuilder.CreateIndex(
                name: "UX_LeavePlanItem_Plan_Type",
                schema: "lv",
                table: "LeavePlanItem",
                columns: new[] { "PlanId", "LeaveTypeId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_LeavePlanAssignment_EmploymentType",
                schema: "lv",
                table: "LeavePlanAssignment",
                column: "EmploymentTypeCode",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_LeavePlan_Code",
                schema: "lv",
                table: "LeavePlan",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_LeaveLedgerEntry_Employee_Type",
                schema: "lv",
                table: "LeaveLedgerEntry",
                columns: new[] { "EmployeeId", "LeaveTypeId", "EntryDate" });

            migrationBuilder.CreateIndex(
                name: "UX_LeaveLedgerEntry_Employee_Type_Period",
                schema: "lv",
                table: "LeaveLedgerEntry",
                columns: new[] { "EmployeeId", "LeaveTypeId", "PeriodKey" },
                unique: true,
                filter: "[PeriodKey] IS NOT NULL AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_LeaveCostCenterAssignment_CostCenter_Type",
                schema: "lv",
                table: "LeaveCostCenterAssignment",
                columns: new[] { "CostCenterId", "EmploymentTypeCode" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Lead_Campaign",
                schema: "crm",
                table: "Lead",
                column: "CampaignId");

            migrationBuilder.CreateIndex(
                name: "IX_Lead_Company",
                schema: "crm",
                table: "Lead",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Lead_Status_Owner",
                schema: "crm",
                table: "Lead",
                columns: new[] { "Status", "OwnerEmployeeId" });

            migrationBuilder.CreateIndex(
                name: "IX_KnowledgeArticle_Published",
                schema: "hd",
                table: "KnowledgeArticle",
                column: "IsPublished");

            migrationBuilder.CreateIndex(
                name: "IX_JobPosting_Status",
                schema: "rec",
                table: "JobPosting",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_Interview_ScheduledAt",
                schema: "rec",
                table: "Interview",
                column: "ScheduledAt");

            migrationBuilder.CreateIndex(
                name: "IX_IntegrationRun_Connection_Created",
                schema: "ins",
                table: "IntegrationRun",
                columns: new[] { "ConnectionId", "CreatedDate" });

            migrationBuilder.CreateIndex(
                name: "UX_IntegrationConnection_Name",
                schema: "ins",
                table: "IntegrationConnection",
                column: "Name",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Instalment_Loan_Sequence",
                schema: "loan",
                table: "Instalment",
                columns: new[] { "LoanId", "Sequence" });

            migrationBuilder.CreateIndex(
                name: "IX_Instalment_Status_Month",
                schema: "loan",
                table: "Instalment",
                columns: new[] { "Status", "Month" });

            migrationBuilder.CreateIndex(
                name: "IX_InAppNotification_Employee",
                schema: "ntf",
                table: "InAppNotification",
                columns: new[] { "RecipientEmployeeId", "ReadDate", "CreatedDate" });

            migrationBuilder.CreateIndex(
                name: "IX_InAppNotification_User",
                schema: "ntf",
                table: "InAppNotification",
                columns: new[] { "RecipientUserId", "ReadDate", "CreatedDate" });

            migrationBuilder.CreateIndex(
                name: "IX_ImprovementPlan_Employee",
                schema: "perf",
                table: "ImprovementPlan",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_ImportRun_Created",
                schema: "ins",
                table: "ImportRun",
                column: "CreatedDate");

            migrationBuilder.CreateIndex(
                name: "UX_HolidayCalendar_Code",
                schema: "lv",
                table: "HolidayCalendar",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Holiday_Calendar_Date",
                schema: "lv",
                table: "Holiday",
                columns: new[] { "CalendarId", "Date" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_HireDraft_Modified",
                schema: "emp",
                table: "HireDraft",
                column: "ModifiedDate");

            migrationBuilder.CreateIndex(
                name: "UX_Handover_Deal",
                schema: "crm",
                table: "Handover",
                column: "DealId",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Goal_Cycle",
                schema: "goal",
                table: "Goal",
                column: "CycleId");

            migrationBuilder.CreateIndex(
                name: "IX_Goal_Owner",
                schema: "goal",
                table: "Goal",
                column: "OwnerEmployeeId");

            migrationBuilder.CreateIndex(
                name: "UX_FormField_Form_Key",
                schema: "sales",
                table: "FormField",
                columns: new[] { "Form", "Key" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Feedback_Reviewer_Status",
                schema: "perf",
                table: "Feedback",
                columns: new[] { "ReviewerEmployeeId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_Feedback_Review_Reviewer",
                schema: "perf",
                table: "Feedback",
                columns: new[] { "ReviewId", "ReviewerEmployeeId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_FeatureBanner_Published_StartsOn",
                schema: "eng",
                table: "FeatureBanner",
                columns: new[] { "IsPublished", "StartsOn" });

            migrationBuilder.CreateIndex(
                name: "UX_ExitSurveyResponse_Case",
                schema: "sep",
                table: "ExitSurveyResponse",
                column: "CaseId",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_ExitInterview_Case",
                schema: "sep",
                table: "ExitInterview",
                column: "CaseId",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Estimate_Deal_Version",
                schema: "crm",
                table: "Estimate",
                columns: new[] { "DealId", "Version" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_EquityGrant_Employee",
                schema: "comp",
                table: "EquityGrant",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Enrollment_CertificateExpiresOn",
                schema: "lms",
                table: "Enrollment",
                column: "CertificateExpiresOn");

            migrationBuilder.CreateIndex(
                name: "IX_Enrollment_Employee_Status",
                schema: "lms",
                table: "Enrollment",
                columns: new[] { "EmployeeId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_EmploymentRecord_EmployeeId_EffectiveFrom",
                schema: "emp",
                table: "EmploymentRecord",
                columns: new[] { "EmployeeId", "EffectiveFrom" });

            migrationBuilder.CreateIndex(
                name: "UX_EmploymentRecord_EmployeeId_Open",
                schema: "emp",
                table: "EmploymentRecord",
                column: "EmployeeId",
                unique: true,
                filter: "[EffectiveTo] IS NULL AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeSkill_Skill_Level",
                schema: "skl",
                table: "EmployeeSkill",
                columns: new[] { "SkillId", "CurrentLevel" });

            migrationBuilder.CreateIndex(
                name: "UX_EmployeeSkill_Employee_Skill",
                schema: "skl",
                table: "EmployeeSkill",
                columns: new[] { "EmployeeId", "SkillId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeSalary_Employee_From",
                schema: "pay",
                table: "EmployeeSalary",
                columns: new[] { "EmployeeId", "EffectiveFrom" });

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeLeavePlan_Employee_From",
                schema: "lv",
                table: "EmployeeLeavePlan",
                columns: new[] { "EmployeeId", "EffectiveFrom" });

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeCertification_Employee",
                schema: "skl",
                table: "EmployeeCertification",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Employee_DepartmentId",
                schema: "emp",
                table: "Employee",
                columns: new[] { "DepartmentId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Employee_DisplayName",
                schema: "emp",
                table: "Employee",
                column: "DisplayName");

            migrationBuilder.CreateIndex(
                name: "IX_Employee_ManagerEmployeeId",
                schema: "emp",
                table: "Employee",
                column: "ManagerEmployeeId");

            migrationBuilder.CreateIndex(
                name: "UX_Employee_EmployeeCode",
                schema: "emp",
                table: "Employee",
                column: "EmployeeCode",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Employee_OfficialEmail",
                schema: "emp",
                table: "Employee",
                column: "OfficialEmail",
                unique: true,
                filter: "[OfficialEmail] IS NOT NULL AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_EmailSender_Module",
                schema: "ntf",
                table: "EmailSender",
                column: "ModuleKey",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_EmailMessage_Module",
                schema: "ntf",
                table: "EmailMessage",
                columns: new[] { "ModuleKey", "CreatedDate" });

            migrationBuilder.CreateIndex(
                name: "IX_EmailMessage_NextAttempt",
                schema: "ntf",
                table: "EmailMessage",
                column: "NextAttemptAt",
                filter: "[NextAttemptAt] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_EmailMessage_Status",
                schema: "ntf",
                table: "EmailMessage",
                columns: new[] { "Status", "CreatedDate" });

            migrationBuilder.CreateIndex(
                name: "UX_DocumentVersion_Document_Number",
                schema: "doc",
                table: "DocumentVersion",
                columns: new[] { "DocumentId", "Number" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_DocumentType_Code",
                schema: "doc",
                table: "DocumentType",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_DocumentTemplate_Code",
                schema: "doc",
                table: "DocumentTemplate",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentSignature_Signer",
                schema: "doc",
                table: "DocumentSignature",
                columns: new[] { "SignerEmployeeId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Document_ExpiresOn",
                schema: "doc",
                table: "Document",
                column: "ExpiresOn",
                filter: "[ExpiresOn] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Document_Owner",
                schema: "doc",
                table: "Document",
                columns: new[] { "OwnerType", "OwnerId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "UX_Designation_Code",
                schema: "org",
                table: "Designation",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Department_Code",
                schema: "org",
                table: "Department",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Delegation_Delegator",
                schema: "wf",
                table: "Delegation",
                columns: new[] { "DelegatorEmployeeId", "StartsOn" });

            migrationBuilder.CreateIndex(
                name: "IX_Deal_Booking",
                schema: "crm",
                table: "Deal",
                column: "BookingId");

            migrationBuilder.CreateIndex(
                name: "IX_Deal_Company",
                schema: "crm",
                table: "Deal",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Deal_Owner",
                schema: "crm",
                table: "Deal",
                column: "OwnerEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Deal_Stage",
                schema: "crm",
                table: "Deal",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "UX_CurrencyRate_Pair_Month",
                schema: "mdm",
                table: "CurrencyRate",
                columns: new[] { "FromCurrency", "ToCurrency", "Month" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Course_Code",
                schema: "lms",
                table: "Course",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_CostCenter_Code",
                schema: "org",
                table: "CostCenter",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Conversation_User_Activity",
                schema: "ai",
                table: "Conversation",
                columns: new[] { "UserId", "LastActivityAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Contract_Client",
                schema: "ctr",
                table: "Contract",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_Contract_Status_EndDate",
                schema: "ctr",
                table: "Contract",
                columns: new[] { "Status", "EndDate" });

            migrationBuilder.CreateIndex(
                name: "UX_Contract_Number",
                schema: "ctr",
                table: "Contract",
                column: "Number",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Contact_Company",
                schema: "crm",
                table: "Contact",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Contact_Email",
                schema: "crm",
                table: "Contact",
                column: "Email");

            migrationBuilder.CreateIndex(
                name: "IX_ComplianceRegistration_Expires",
                schema: "cmp",
                table: "ComplianceRegistration",
                column: "ExpiresOn");

            migrationBuilder.CreateIndex(
                name: "UX_ComplianceObligation_Code",
                schema: "cmp",
                table: "ComplianceObligation",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ComplianceFiling_Status_Due",
                schema: "cmp",
                table: "ComplianceFiling",
                columns: new[] { "Status", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "UX_ComplianceFiling_Obligation_Period",
                schema: "cmp",
                table: "ComplianceFiling",
                columns: new[] { "ObligationId", "PeriodStart" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_CompensationRevision_Employee_Date",
                schema: "comp",
                table: "CompensationRevision",
                columns: new[] { "EmployeeId", "EffectiveDate" });

            migrationBuilder.CreateIndex(
                name: "UX_Company_Code",
                schema: "org",
                table: "Company",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Company_Client",
                schema: "crm",
                table: "Company",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_Company_Domain",
                schema: "crm",
                table: "Company",
                column: "Domain");

            migrationBuilder.CreateIndex(
                name: "IX_Company_NameKey",
                schema: "crm",
                table: "Company",
                column: "NameKey");

            migrationBuilder.CreateIndex(
                name: "IX_Company_Owner",
                schema: "crm",
                table: "Company",
                column: "OwnerEmployeeId");

            migrationBuilder.CreateIndex(
                name: "UX_ClientContact_Client_Primary",
                schema: "crm",
                table: "ClientContact",
                column: "ClientId",
                unique: true,
                filter: "[IsPrimary] = 1 AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Client_Name",
                schema: "crm",
                table: "Client",
                column: "Name");

            migrationBuilder.CreateIndex(
                name: "UX_Client_Code",
                schema: "crm",
                table: "Client",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ClearanceItem_Owner_Status",
                schema: "sep",
                table: "ClearanceItem",
                columns: new[] { "OwnerEmployeeId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Claim_Employee_Status",
                schema: "exp",
                table: "Claim",
                columns: new[] { "EmployeeId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Claim_TravelRequest",
                schema: "exp",
                table: "Claim",
                column: "TravelRequestId");

            migrationBuilder.CreateIndex(
                name: "UX_Claim_Number",
                schema: "exp",
                table: "Claim",
                column: "Number",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_ChannelRoute_Channel",
                schema: "stu",
                table: "ChannelRoute",
                column: "Channel",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_CelebrationWish_Kind_Day",
                schema: "eng",
                table: "CelebrationWish",
                columns: new[] { "Kind", "OccurredOn" });

            migrationBuilder.CreateIndex(
                name: "UX_CelebrationWish_Employee_Kind_Day",
                schema: "eng",
                table: "CelebrationWish",
                columns: new[] { "EmployeeId", "Kind", "OccurredOn" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Category_Code",
                schema: "hd",
                table: "Category",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Category_Code",
                schema: "exp",
                table: "Category",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Category_Code",
                schema: "ast",
                table: "Category",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_CaseEvent_Case",
                schema: "sep",
                table: "CaseEvent",
                columns: new[] { "CaseId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Case_Employee",
                schema: "sep",
                table: "Case",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Case_Status_LastDay",
                schema: "sep",
                table: "Case",
                columns: new[] { "Status", "LastWorkingDay" });

            migrationBuilder.CreateIndex(
                name: "IX_Case_Employee",
                schema: "onb",
                table: "Case",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Case_Status",
                schema: "onb",
                table: "Case",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_Candidate_Email",
                schema: "rec",
                table: "Candidate",
                column: "Email");

            migrationBuilder.CreateIndex(
                name: "IX_Candidate_Mobile",
                schema: "rec",
                table: "Candidate",
                column: "Mobile");

            migrationBuilder.CreateIndex(
                name: "UX_Candidate_Number",
                schema: "rec",
                table: "Candidate",
                column: "Number",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_CampaignRecipient_Campaign_Status",
                schema: "crm",
                table: "CampaignRecipient",
                columns: new[] { "CampaignId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_CampaignRecipient_SentAt",
                schema: "crm",
                table: "CampaignRecipient",
                column: "SentAt");

            migrationBuilder.CreateIndex(
                name: "IX_CampaignRecipient_Token",
                schema: "crm",
                table: "CampaignRecipient",
                column: "Token");

            migrationBuilder.CreateIndex(
                name: "UX_CampaignRecipient_Campaign_Email",
                schema: "crm",
                table: "CampaignRecipient",
                columns: new[] { "CampaignId", "Email" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_CampaignMessage_State",
                schema: "crm",
                table: "CampaignMessage",
                column: "State");

            migrationBuilder.CreateIndex(
                name: "UX_CampaignMessage_Campaign",
                schema: "crm",
                table: "CampaignMessage",
                column: "CampaignId",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_BusinessUnit_Code",
                schema: "org",
                table: "BusinessUnit",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Budget_Year_Department",
                schema: "rwd",
                table: "Budget",
                columns: new[] { "Year", "DepartmentId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Booking_Owner",
                schema: "sales",
                table: "Booking",
                column: "OwnerEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Booking_Project",
                schema: "sales",
                table: "Booking",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_Booking_Year_Status",
                schema: "sales",
                table: "Booking",
                columns: new[] { "FiscalYear", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_Booking_Reference",
                schema: "sales",
                table: "Booking",
                column: "Reference",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_BillingRequest_Invoice",
                schema: "pfin",
                table: "BillingRequest",
                column: "InvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_BillingRequest_Project",
                schema: "pfin",
                table: "BillingRequest",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_BillingRequest_Status",
                schema: "pfin",
                table: "BillingRequest",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "UX_BillingRequest_Milestone_Live",
                schema: "pfin",
                table: "BillingRequest",
                column: "MilestoneId",
                unique: true,
                filter: "[IsDeleted] = 0 AND [Status] <> 4");

            migrationBuilder.CreateIndex(
                name: "IX_BillingAttachment_Milestone",
                schema: "pfin",
                table: "BillingAttachment",
                column: "MilestoneId");

            migrationBuilder.CreateIndex(
                name: "UX_BenefitPlan_Code",
                schema: "ben",
                table: "BenefitPlan",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_BenefitEnrollment_Employee_Plan",
                schema: "ben",
                table: "BenefitEnrollment",
                columns: new[] { "EmployeeId", "PlanId" });

            migrationBuilder.CreateIndex(
                name: "IX_BenefitEnrollment_Plan_Status",
                schema: "ben",
                table: "BenefitEnrollment",
                columns: new[] { "PlanId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_AutomationDelivery_Created",
                schema: "stu",
                table: "AutomationDelivery",
                column: "CreatedDate");

            migrationBuilder.CreateIndex(
                name: "IX_AutomationDelivery_Status_Next",
                schema: "stu",
                table: "AutomationDelivery",
                columns: new[] { "Status", "NextAttemptAt" });

            migrationBuilder.CreateIndex(
                name: "UX_AutomationDelivery_Automation_Event",
                schema: "stu",
                table: "AutomationDelivery",
                columns: new[] { "AutomationId", "EventId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Automation_Trigger",
                schema: "stu",
                table: "Automation",
                column: "TriggerCode");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_EntityType_EntityId_OccurredDate",
                schema: "platform",
                table: "AuditLog",
                columns: new[] { "EntityType", "EntityId", "OccurredDate" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_OccurredDate",
                schema: "platform",
                table: "AuditLog",
                column: "OccurredDate");

            migrationBuilder.CreateIndex(
                name: "UX_AudiencePerson_Audience_Email",
                schema: "crm",
                table: "AudiencePerson",
                columns: new[] { "AudienceId", "Email" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_AttendancePunch_Employee_At",
                schema: "att",
                table: "AttendancePunch",
                columns: new[] { "EmployeeId", "PunchedAt" });

            migrationBuilder.CreateIndex(
                name: "UX_AttendanceProfile_Employee",
                schema: "att",
                table: "AttendanceProfile",
                column: "EmployeeId",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_AttendanceDevice_Code",
                schema: "att",
                table: "AttendanceDevice",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceDay_Date_Status",
                schema: "att",
                table: "AttendanceDay",
                columns: new[] { "Date", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_AttendanceDay_Employee_Date",
                schema: "att",
                table: "AttendanceDay",
                columns: new[] { "EmployeeId", "Date" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Asset_AssignedEmployee",
                schema: "ast",
                table: "Asset",
                column: "AssignedEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Asset_Client",
                schema: "ast",
                table: "Asset",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_Asset_Status",
                schema: "ast",
                table: "Asset",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "UX_Asset_Tag",
                schema: "ast",
                table: "Asset",
                column: "Tag",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Application_Requisition_Candidate",
                schema: "rec",
                table: "Application",
                columns: new[] { "RequisitionId", "CandidateId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_ApiKey_Prefix",
                schema: "iam",
                table: "ApiKey",
                column: "Prefix",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "UX_Alumni_Employee",
                schema: "sep",
                table: "Alumni",
                column: "EmployeeId",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Activity_Assignee",
                schema: "crm",
                table: "Activity",
                columns: new[] { "AssigneeEmployeeId", "Done" });

            migrationBuilder.CreateIndex(
                name: "IX_Activity_Company",
                schema: "crm",
                table: "Activity",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Activity_Deal",
                schema: "crm",
                table: "Activity",
                columns: new[] { "DealId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_Activity_Lead",
                schema: "crm",
                table: "Activity",
                column: "LeadId");

            migrationBuilder.CreateIndex(
                name: "IX_Action_User_Status",
                schema: "ai",
                table: "Action",
                columns: new[] { "UserId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_AccumulatedHours_Project_Employee",
                schema: "pfin",
                table: "AccumulatedHours",
                columns: new[] { "ProjectId", "EmployeeId" });

            migrationBuilder.CreateIndex(
                name: "IX_AccumulatedHours_Request",
                schema: "pfin",
                table: "AccumulatedHours",
                column: "BillingRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_AbsenceAlert_Employee",
                schema: "sep",
                table: "AbsenceAlert",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_AbsenceAlert_Status",
                schema: "sep",
                table: "AbsenceAlert",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "UX_OrganisationSetting_Module_Key",
                schema: "platform",
                table: "OrganisationSetting",
                columns: new[] { "Module", "Key" },
                unique: true,
                filter: "[IsDeleted] = 0");

            // Stored file keys lose the organisation's folder: "t-{tenant id}/leave/..." becomes "leave/...".
            foreach ((string schema, string table, string column) in new[]
            {
                ("lv", "LeaveRequestAttachment", "StorageKey"),
                ("hd", "TicketAttachment", "StorageKey"),
                ("doc", "DocumentVersion", "StorageKey"),
                ("sales", "BookingAttachment", "StorageKey"),
                ("rec", "Candidate", "CvStorageKey"),
            })
            {
                migrationBuilder.Sql($"""
                    UPDATE [{schema}].[{table}] SET [{column}] = SUBSTRING([{column}], 36, 4000)
                    WHERE [{column}] LIKE 't-%/%' AND CHARINDEX('/', [{column}]) = 35;
                    """);
            }

            migrationBuilder.Sql("""
                DECLARE @create nvarchar(max) = N'';
                SELECT @create = @create + CreateSql + CHAR(10) FROM dbo.__GggsForeignKeyRebuild;
                EXEC sys.sp_executesql @create;
                DROP TABLE dbo.__GggsForeignKeyRebuild;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException(
                "RemoveMultiTenancy cannot be undone: restore the database backup taken before it ran.");
    }
}
