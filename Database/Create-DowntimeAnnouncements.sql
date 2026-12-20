/* Run against the DocFlexly application database. */
IF OBJECT_ID(N'dbo.DowntimeAnnouncements', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.DowntimeAnnouncements
    (
        Id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_DowntimeAnnouncements PRIMARY KEY,
        Subject NVARCHAR(180) NOT NULL,
        Message NVARCHAR(4000) NOT NULL,
        CreatedUtc DATETIMEOFFSET NOT NULL,
        StartsUtc DATETIMEOFFSET NOT NULL CONSTRAINT DF_DowntimeAnnouncements_StartsUtc DEFAULT(SYSDATETIMEOFFSET()),
        EndsUtc DATETIMEOFFSET NOT NULL CONSTRAINT DF_DowntimeAnnouncements_EndsUtc DEFAULT(DATEADD(hour, 1, SYSDATETIMEOFFSET())),
        ExpiresUtc DATETIMEOFFSET NULL,
        CreatedByLoginAccountId BIGINT NOT NULL,
        IsActive BIT NOT NULL CONSTRAINT DF_DowntimeAnnouncements_IsActive DEFAULT(1)
    );
    CREATE INDEX IX_DowntimeAnnouncements_Active_CreatedUtc
        ON dbo.DowntimeAnnouncements(IsActive, CreatedUtc DESC);
END
ELSE
BEGIN
    IF COL_LENGTH('dbo.DowntimeAnnouncements', 'StartsUtc') IS NULL
        ALTER TABLE dbo.DowntimeAnnouncements ADD StartsUtc DATETIMEOFFSET NOT NULL
            CONSTRAINT DF_DowntimeAnnouncements_StartsUtc DEFAULT(SYSDATETIMEOFFSET()) WITH VALUES;
    IF COL_LENGTH('dbo.DowntimeAnnouncements', 'EndsUtc') IS NULL
        ALTER TABLE dbo.DowntimeAnnouncements ADD EndsUtc DATETIMEOFFSET NOT NULL
            CONSTRAINT DF_DowntimeAnnouncements_EndsUtc DEFAULT(DATEADD(hour, 1, SYSDATETIMEOFFSET())) WITH VALUES;
END
