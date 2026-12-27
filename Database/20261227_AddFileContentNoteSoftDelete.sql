/*
    Adds soft-delete and ownership metadata for FileContentNotes.
    Run once against the database used by EnterpriseContentOrganizerAPI.
    Existing notes are retained and remain visible; their creator ID is unknown,
    so only a Super Admin can delete legacy notes until ownership is established.
*/
IF COL_LENGTH('dbo.FileContentNotes', 'CreatedByLoginAccountID') IS NULL
    ALTER TABLE dbo.FileContentNotes ADD CreatedByLoginAccountID BIGINT NULL;
GO
IF COL_LENGTH('dbo.FileContentNotes', 'IsDeleted') IS NULL
    ALTER TABLE dbo.FileContentNotes ADD IsDeleted BIT NOT NULL CONSTRAINT DF_FileContentNotes_IsDeleted DEFAULT (0);
GO
IF COL_LENGTH('dbo.FileContentNotes', 'DeletedByLoginAccountID') IS NULL
    ALTER TABLE dbo.FileContentNotes ADD DeletedByLoginAccountID BIGINT NULL;
GO
IF COL_LENGTH('dbo.FileContentNotes', 'DeletedDate') IS NULL
    ALTER TABLE dbo.FileContentNotes ADD DeletedDate DATETIMEOFFSET NULL;
GO
