-- Empties an installation's database down to its setup, for a fresh start (go-live after testing).
--
-- KEPT: users, roles and sign-in setup; master data; the organisation structure; every module's
-- configuration (types, catalogues, templates, policies, plans, rules, settings).
-- DELETED: employees and everything about them, and every transaction in every module (leave,
-- attendance, payroll, expenses, loans, projects and billing, CRM, recruitment, tickets, workflows,
-- notifications, the audit log, the message outbox and inbox, sign-in tokens).
-- Also deleted: soft-deleted rows in the kept tables, where nothing still points at them.
--
-- Kept rows that pointed at an employee (department heads, owners, a user's employee link) are
-- cleared, so nothing points at a deleted person. Stored files of deleted records (the documents,
-- employee, leave, helpdesk, recruitment and sales folders) must be deleted separately.
--
-- Single-tenant databases only (after migration RemoveMultiTenancy). Run as the database owner, after
-- a backup, with the HR site and worker stopped:
--   sqlcmd -S localhost -d peopleos -E -I -i infra/sql/clear-business-data.sql -v Confirm=YES
-- Any table not named below is emptied, so a table added later is emptied too until it is listed.

SET NOCOUNT ON;
SET XACT_ABORT ON;

IF '$(Confirm)' <> 'YES'
    THROW 50001, 'Pass -v Confirm=YES: this deletes every employee and every transaction.', 1;

IF EXISTS (SELECT 1 FROM sys.columns WHERE name = 'TenantId')
    THROW 50002, 'This database still has TenantId columns: apply migration RemoveMultiTenancy first.', 1;

DECLARE @keep TABLE (Name sysname PRIMARY KEY);
INSERT INTO @keep (Name) VALUES
    -- Sign-in and access
    ('iam.User'), ('iam.Role'), ('iam.UserRole'), ('iam.PasswordPolicy'), ('iam.SsoProvider'), ('iam.ApiKey'), ('iam.RecentPage'),
    ('oidc.OpenIddictApplications'), ('oidc.OpenIddictScopes'),
    -- The installation and master data
    ('platform.OrganisationSetting'), ('platform.LicenceCopy'),
    ('mdm.LookupValue'), ('mdm.CurrencyRate'),
    -- Organisation structure
    ('org.Company'), ('org.BusinessUnit'), ('org.Department'), ('org.CostCenter'), ('org.Location'),
    ('org.Role'), ('org.Level'), ('org.Designation'),
    -- Module configuration
    ('ast.Category'), ('ast.Place'),
    ('att.AttendanceDevice'),
    ('ben.BenefitPlan'),
    ('car.Path'),
    ('cmp.StatutoryRule'), ('cmp.ComplianceRegistration'), ('cmp.ComplianceObligation'),
    ('comp.SalaryBand'),
    ('crm.Stage'), ('crm.ScoringRule'), ('crm.Settings'), ('crm.MarketingSettings'), ('crm.EmailTemplate'),
    ('crm.Sequence'), ('crm.Audience'), ('crm.Suppression'),
    ('doc.DocumentType'), ('doc.DocumentTemplate'),
    ('eng.FeatureBanner'),
    ('exp.Category'),
    ('hd.Category'), ('hd.RequestType'), ('hd.Team'), ('hd.KnowledgeArticle'),
    ('ins.IntegrationConnection'), ('ins.ReportSubscription'),
    ('lms.Course'), ('lms.Path'),
    ('loan.LoanType'),
    ('lv.LeaveType'), ('lv.LeavePolicy'), ('lv.LeavePlan'), ('lv.LeavePlanItem'), ('lv.LeavePlanAssignment'),
    ('lv.HolidayCalendar'), ('lv.Holiday'), ('lv.LeaveCostCenterAssignment'),
    ('ntf.NotificationTemplate'), ('ntf.EmailLogSetting'), ('ntf.EmailSender'), ('ntf.NotificationPreference'),
    ('onb.Template'), ('onb.Settings'),
    ('pay.SalaryComponent'), ('pay.SalaryStructure'), ('pay.PayrollSettings'),
    ('pol.Policy'), ('pol.PolicyVersion'),
    ('prj.ProjectTemplate'), ('prj.ProjectRole'), ('prj.CheckInSettings'), ('prj.ProjectHealthSettings'), ('prj.ProjectSlaPolicy'),
    ('rec.RecruitmentSettings'), ('rec.Agency'),
    ('rwd.Budget'), ('rwd.CatalogItem'), ('rwd.RecognitionType'), ('rwd.Rule'), ('rwd.Settings'),
    ('sales.FormField'),
    ('sep.Policy'), ('sep.NoticeRule'), ('sep.OffboardingTemplate'), ('sep.ExitSurvey'),
    ('shf.Shift'),
    ('skl.Skill'),
    ('stu.Automation'), ('stu.ChannelRoute'), ('stu.ProvisioningSetting'),
    ('wf.WorkflowDefinition');

-- Every listed table must exist: a typo would otherwise empty a table meant to be kept.
DECLARE @missing nvarchar(max) = (SELECT STRING_AGG(k.Name, ', ') FROM @keep k WHERE OBJECT_ID(k.Name, 'U') IS NULL);
IF @missing IS NOT NULL
BEGIN
    DECLARE @message nvarchar(2048) = N'Kept tables not found: ' + @missing;
    THROW 50003, @message, 1;
END

-- 1. Kept rows stop pointing at employees.
DECLARE @sql nvarchar(max) = N'';
SELECT @sql = @sql + N'UPDATE ' + QUOTENAME(SCHEMA_NAME(t.schema_id)) + N'.' + QUOTENAME(t.name)
    + N' SET ' + QUOTENAME(c.name) + N' = NULL WHERE ' + QUOTENAME(c.name) + N' IS NOT NULL;' + CHAR(10)
FROM sys.tables t
JOIN sys.columns c ON c.object_id = t.object_id
WHERE c.name LIKE N'%EmployeeId' AND c.is_nullable = 1
  AND EXISTS (SELECT 1 FROM @keep k WHERE OBJECT_ID(k.Name, 'U') = t.object_id);
EXEC sys.sp_executesql @sql;

UPDATE hd.Team SET MemberEmployeeIds = N'[]', LastAssignedEmployeeId = NULL;

-- 2. Everything not kept is emptied, in whatever order the foreign keys allow.
DECLARE @targets TABLE (Name nvarchar(300) PRIMARY KEY);
INSERT INTO @targets (Name)
SELECT QUOTENAME(SCHEMA_NAME(t.schema_id)) + N'.' + QUOTENAME(t.name)
FROM sys.tables t
WHERE SCHEMA_NAME(t.schema_id) NOT IN (N'HangFire', N'hangfire')
  AND t.name <> N'__EFMigrationsHistory'
  AND NOT EXISTS (SELECT 1 FROM @keep k WHERE OBJECT_ID(k.Name, 'U') = t.object_id);

DECLARE @deleted bigint = 0, @pass int = 0, @left int = (SELECT COUNT(*) FROM @targets);
WHILE @left > 0
BEGIN
    SET @pass += 1;
    DECLARE @blocked int = 0, @name nvarchar(300);
    DECLARE targets CURSOR LOCAL FAST_FORWARD FOR SELECT Name FROM @targets;
    OPEN targets;
    FETCH NEXT FROM targets INTO @name;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        BEGIN TRY
            SET @sql = N'DELETE FROM ' + @name + N';';
            EXEC sys.sp_executesql @sql;
            SET @deleted += @@ROWCOUNT;
            DELETE FROM @targets WHERE Name = @name;
        END TRY
        BEGIN CATCH
            IF ERROR_NUMBER() <> 547 THROW;   -- only "still referenced" waits for a later pass
            SET @blocked += 1;
        END CATCH;
        FETCH NEXT FROM targets INTO @name;
    END;
    CLOSE targets;
    DEALLOCATE targets;

    IF @blocked = @left
    BEGIN
        DECLARE @stuck nvarchar(max) = (SELECT STRING_AGG(Name, ', ') FROM @targets);
        DECLARE @stuckMessage nvarchar(2048) = N'Stopped: rows in ' + @stuck + N' are still referenced by kept tables.';
        THROW 50004, @stuckMessage, 1;
    END;
    SET @left = @blocked;
END;
PRINT CONCAT(N'Deleted ', @deleted, N' row(s) in ', @pass, N' pass(es).');

-- 3. Soft-deleted rows in kept tables, unless something still points at them.
DECLARE @purged bigint = 0, @kept nvarchar(300);
DECLARE kept CURSOR LOCAL FAST_FORWARD FOR
    SELECT QUOTENAME(SCHEMA_NAME(t.schema_id)) + N'.' + QUOTENAME(t.name)
    FROM sys.tables t
    WHERE EXISTS (SELECT 1 FROM @keep k WHERE OBJECT_ID(k.Name, 'U') = t.object_id)
      AND EXISTS (SELECT 1 FROM sys.columns c WHERE c.object_id = t.object_id AND c.name = N'IsDeleted');
OPEN kept;
FETCH NEXT FROM kept INTO @kept;
WHILE @@FETCH_STATUS = 0
BEGIN
    BEGIN TRY
        SET @sql = N'DELETE FROM ' + @kept + N' WHERE IsDeleted = 1;';
        EXEC sys.sp_executesql @sql;
        SET @purged += @@ROWCOUNT;
    END TRY
    BEGIN CATCH
        IF ERROR_NUMBER() <> 547 THROW;
        PRINT N'Soft-deleted rows kept in ' + @kept + N': still referenced.';
    END CATCH;
    FETCH NEXT FROM kept INTO @kept;
END;
CLOSE kept;
DEALLOCATE kept;
PRINT CONCAT(N'Purged ', @purged, N' soft-deleted row(s) from kept tables.');
