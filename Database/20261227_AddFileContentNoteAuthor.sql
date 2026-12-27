/*
    Adds the author snapshot for FileContentNotes.
    Run once against the database used by EnterpriseContentOrganizerAPI.
    Existing notes remain valid and show the fallback label until updated manually.
*/
IF COL_LENGTH('dbo.FileContentNotes', 'CreatedBy') IS NULL
BEGIN
    ALTER TABLE dbo.FileContentNotes ADD CreatedBy NVARCHAR(200) NULL;
END
GO
