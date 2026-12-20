/*
    Optional performance indexes for the existing DocumentSearchHistory table.
    Run once after confirming the table uses the suggested column names.
*/
IF OBJECT_ID(N'dbo.DocumentSearchHistory', N'U') IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_DocumentSearchHistory_Enterprise_SearchDate' AND object_id = OBJECT_ID(N'dbo.DocumentSearchHistory'))
        CREATE NONCLUSTERED INDEX IX_DocumentSearchHistory_Enterprise_SearchDate
        ON dbo.DocumentSearchHistory (EnterpriseID, SearchDate)
        INCLUDE (DepartmentID, UserID, SearchTerm, SearchType, ResultCount, IsSuccessful);

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_DocumentSearchHistory_Enterprise_Term' AND object_id = OBJECT_ID(N'dbo.DocumentSearchHistory'))
        CREATE NONCLUSTERED INDEX IX_DocumentSearchHistory_Enterprise_Term
        ON dbo.DocumentSearchHistory (EnterpriseID, SearchTerm);
END
