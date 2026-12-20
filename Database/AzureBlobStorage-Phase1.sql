/*
    DocFlexy Azure Blob Storage migration – Phase 1
    Adds a nullable storage key. Existing SQL varbinary documents remain readable
    through the legacy fallback until they are migrated to Blob Storage.
    Run once against the DocFlexy database before deploying the updated API.
*/
IF COL_LENGTH('dbo.FileContent', 'StorageKey') IS NULL
BEGIN
    ALTER TABLE dbo.FileContent
    ADD StorageKey NVARCHAR(1024) NULL;
END;
GO

-- New Blob-backed rows have no binary payload in SQL. Ensure the legacy
-- varbinary(max) column permits NULL while existing binaries remain untouched.
ALTER TABLE dbo.FileContent
ALTER COLUMN [FileContent] VARBINARY(MAX) NULL;
GO

-- Review current legacy documents before scheduling migration.
SELECT
    COUNT(*) AS TotalDocuments,
    SUM(CASE WHEN FileContent IS NOT NULL AND DATALENGTH(FileContent) > 0 THEN 1 ELSE 0 END) AS DocumentsStillInSqlBinary,
    SUM(CASE WHEN StorageKey IS NOT NULL THEN 1 ELSE 0 END) AS DocumentsInBlobStorage
FROM dbo.FileContent;
GO
