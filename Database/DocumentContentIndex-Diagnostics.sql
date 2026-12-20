/*
 DocFlexy content-index verification and diagnostics.
 Run against the SAME database configured in the deployed API.
*/
IF OBJECT_ID(N'dbo.DocumentContentIndex', N'U') IS NULL
BEGIN
    THROW 50001, 'dbo.DocumentContentIndex does not exist. Run Database/DocumentContentIndex.sql first.', 1;
END;
GO

SELECT
    (SELECT COUNT_BIG(*) FROM dbo.FileContent WHERE ISNULL(IsDeleted, 0) = 0) AS ActiveDocuments,
    (SELECT COUNT_BIG(DISTINCT FileContentID) FROM dbo.DocumentContentIndex) AS IndexedDocuments,
    (SELECT COUNT_BIG(*) FROM dbo.DocumentContentIndex) AS IndexRows;

SELECT
    f.FileContentID,
    f.FileTitle,
    f.FilePath,
    f.DepartmentId,
    f.CreatedDate,
    COUNT(i.DocumentContentIndexID) AS IndexRows
FROM dbo.FileContent f
LEFT JOIN dbo.DocumentContentIndex i ON i.FileContentID = f.FileContentID
WHERE ISNULL(f.IsDeleted, 0) = 0
GROUP BY f.FileContentID, f.FileTitle, f.FilePath, f.DepartmentId, f.CreatedDate
ORDER BY f.CreatedDate DESC;
GO
