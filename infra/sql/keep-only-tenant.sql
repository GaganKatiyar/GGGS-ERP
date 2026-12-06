-- Keeps one organisation's data in a multi-tenant HR database and deletes every other
-- organisation's rows (and stray test rows): the first step of moving to one database per customer.
--
-- Deletes data for good. Take a backup first and check that it restores.
--
-- Must run as a member of rls_bypass (for example gggs_admin): row-level security hides other
-- organisations' rows from everyone else, sysadmins included.
--
--   sqlcmd -S localhost -U gggs_admin -P "..." -d peopleos -I -b -i infra/sql/keep-only-tenant.sql -v KeepTenantId=765086A5-FBA7-13DD-9C1D-01A1168BA615
--
-- What it does, in one transaction:
--   1. Lists every table with a TenantId column and how many rows each organisation has.
--   2. Turns off the foreign keys of those tables, deletes every row whose TenantId is not the one
--      kept, and turns the foreign keys back on WITH CHECK (so nothing is left pointing at a deleted row).
--   3. Deletes Hangfire jobs that ran for another organisation.
-- Afterwards it reports the tables that still hold more than one TenantId: there must be none.

SET NOCOUNT ON;
SET XACT_ABORT ON;

IF IS_ROLEMEMBER(N'rls_bypass') <> 1
    THROW 50000, N'Run this as a member of rls_bypass (for example gggs_admin), or row-level security hides the rows to delete.', 1;

DECLARE @keep uniqueidentifier = N'$(KeepTenantId)';
IF NOT EXISTS (SELECT 1 FROM iam.[User] WHERE TenantId = @keep)
    THROW 50001, N'No users belong to the organisation to keep. Check KeepTenantId.', 1;

DECLARE @tables TABLE (Id int IDENTITY, SchemaName sysname, TableName sysname);
INSERT INTO @tables (SchemaName, TableName)
SELECT s.name, t.name
FROM sys.columns c
JOIN sys.tables t ON t.object_id = c.object_id
JOIN sys.schemas s ON s.schema_id = t.schema_id
WHERE c.name = N'TenantId' AND t.is_ms_shipped = 0
ORDER BY s.name, t.name;

DECLARE @report TABLE (SchemaName sysname, TableName sysname, Kept bigint, Deleted bigint);
DECLARE @i int = 1, @n int, @schema sysname, @table sysname, @sql nvarchar(max);
DECLARE @kept bigint, @deleted bigint;
SELECT @n = COUNT(*) FROM @tables;
PRINT CONCAT(N'Tables with a TenantId column: ', @n);

BEGIN TRANSACTION;

-- Foreign keys off on every table involved, so rows can go in any order.
WHILE @i <= @n
BEGIN
    SELECT @schema = SchemaName, @table = TableName FROM @tables WHERE Id = @i;
    SET @sql = N'ALTER TABLE ' + QUOTENAME(@schema) + N'.' + QUOTENAME(@table) + N' NOCHECK CONSTRAINT ALL;';
    EXEC sys.sp_executesql @sql;
    SET @i += 1;
END;

SET @i = 1;
WHILE @i <= @n
BEGIN
    SELECT @schema = SchemaName, @table = TableName FROM @tables WHERE Id = @i;
    SET @sql = N'SELECT @kept = COUNT_BIG(*) FROM ' + QUOTENAME(@schema) + N'.' + QUOTENAME(@table) + N' WHERE TenantId = @keep;'
             + N' DELETE FROM ' + QUOTENAME(@schema) + N'.' + QUOTENAME(@table) + N' WHERE TenantId IS NULL OR TenantId <> @keep;'
             + N' SET @deleted = @@ROWCOUNT;';
    EXEC sys.sp_executesql @sql, N'@keep uniqueidentifier, @kept bigint OUTPUT, @deleted bigint OUTPUT', @keep, @kept OUTPUT, @deleted OUTPUT;
    INSERT INTO @report VALUES (@schema, @table, @kept, @deleted);
    SET @i += 1;
END;

-- Foreign keys back on, and checked: fails (and rolls everything back) if a kept row points at a deleted one.
SET @i = 1;
WHILE @i <= @n
BEGIN
    SELECT @schema = SchemaName, @table = TableName FROM @tables WHERE Id = @i;
    SET @sql = N'ALTER TABLE ' + QUOTENAME(@schema) + N'.' + QUOTENAME(@table) + N' WITH CHECK CHECK CONSTRAINT ALL;';
    EXEC sys.sp_executesql @sql;
    SET @i += 1;
END;

-- Hangfire: jobs that ran for another organisation (their state and parameters go with them).
IF OBJECT_ID(N'hangfire.Job') IS NOT NULL
BEGIN
    DECLARE @keepText nvarchar(36) = LOWER(CONVERT(nvarchar(36), @keep));
    DECLARE @otherJobs TABLE (Id bigint PRIMARY KEY);
    INSERT INTO @otherJobs
    SELECT DISTINCT p.JobId
    FROM hangfire.JobParameter p
    WHERE p.Name = N'GggsTenantId' AND LOWER(p.Value) NOT LIKE N'%' + @keepText + N'%' AND p.Value NOT IN (N'null', N'');

    DELETE q FROM hangfire.JobQueue q JOIN @otherJobs o ON o.Id = q.JobId;
    DELETE s FROM hangfire.[State] s JOIN @otherJobs o ON o.Id = s.JobId;
    DELETE p FROM hangfire.JobParameter p JOIN @otherJobs o ON o.Id = p.JobId;
    DELETE j FROM hangfire.Job j JOIN @otherJobs o ON o.Id = j.Id;
    DECLARE @jobs int;
    SELECT @jobs = COUNT(*) FROM @otherJobs;
    PRINT CONCAT(N'Hangfire jobs deleted: ', @jobs);
END;

COMMIT TRANSACTION;

SELECT SchemaName, TableName, Kept, Deleted FROM @report WHERE Deleted > 0 ORDER BY Deleted DESC;
SELECT SUM(Kept) AS RowsKept, SUM(Deleted) AS RowsDeleted FROM @report;

-- Check: no table may hold any TenantId but the one kept.
DECLARE @left TABLE (SchemaName sysname, TableName sysname, Tenants int);
SET @i = 1;
WHILE @i <= @n
BEGIN
    SELECT @schema = SchemaName, @table = TableName FROM @tables WHERE Id = @i;
    SET @sql = N'SELECT @kept = COUNT(*) FROM ' + QUOTENAME(@schema) + N'.' + QUOTENAME(@table) + N' WHERE TenantId IS NULL OR TenantId <> @keep;';
    EXEC sys.sp_executesql @sql, N'@keep uniqueidentifier, @kept bigint OUTPUT', @keep, @kept OUTPUT;
    IF @kept > 0 INSERT INTO @left VALUES (@schema, @table, @kept);
    SET @i += 1;
END;

IF EXISTS (SELECT 1 FROM @left)
    SELECT N'STILL HOLDS OTHER ROWS' AS Problem, * FROM @left;
ELSE
    PRINT N'Check passed: every table holds only the organisation kept.';
