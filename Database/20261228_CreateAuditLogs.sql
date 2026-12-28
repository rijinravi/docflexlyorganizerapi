IF OBJECT_ID(N'dbo.AuditLogs', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AuditLogs
    (
        Id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AuditLogs PRIMARY KEY,
        EnterpriseId BIGINT NOT NULL,
        DepartmentId BIGINT NULL,
        DocumentId BIGINT NULL,
        ActorLoginAccountId BIGINT NOT NULL,
        ActorName NVARCHAR(200) NULL,
        Action NVARCHAR(80) NOT NULL,
        Category NVARCHAR(40) NOT NULL,
        EntityType NVARCHAR(40) NULL,
        EntityName NVARCHAR(300) NULL,
        Details NVARCHAR(1000) NULL,
        OccurredUtc DATETIME2 NOT NULL CONSTRAINT DF_AuditLogs_OccurredUtc DEFAULT SYSUTCDATETIME()
    );

    CREATE INDEX IX_AuditLogs_Enterprise_OccurredUtc
        ON dbo.AuditLogs (EnterpriseId, OccurredUtc DESC, Id DESC);
    CREATE INDEX IX_AuditLogs_Enterprise_Category_OccurredUtc
        ON dbo.AuditLogs (EnterpriseId, Category, OccurredUtc DESC);
END;
