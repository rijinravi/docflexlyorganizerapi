/*
    DocFlexy extracted-content index.
    Run this script against the same database used by the API before deploying
    the updated API. Original document bytes remain in dbo.FileContent.
*/
IF OBJECT_ID(N'dbo.DocumentContentIndex', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.DocumentContentIndex
    (
        DocumentContentIndexID BIGINT IDENTITY(1,1) NOT NULL
            CONSTRAINT PK_DocumentContentIndex PRIMARY KEY,
        FileContentID BIGINT NOT NULL,
        DepartmentId BIGINT NULL,
        ContentType NVARCHAR(20) NOT NULL,
        Location NVARCHAR(255) NULL,
        ExtractedText NVARCHAR(MAX) NOT NULL,
        IndexedDate DATETIME2 NOT NULL
    );

    CREATE NONCLUSTERED INDEX IX_DocumentContentIndex_FileContentID
        ON dbo.DocumentContentIndex(FileContentID);

    CREATE NONCLUSTERED INDEX IX_DocumentContentIndex_DepartmentId
        ON dbo.DocumentContentIndex(DepartmentId, FileContentID);
END;
GO

/*
    Existing documents are not automatically indexed by this schema script.
    Call POST FileContent/ReindexContent/{fileContentId} for each existing
    document using an authenticated user who has access to that document.
*/
