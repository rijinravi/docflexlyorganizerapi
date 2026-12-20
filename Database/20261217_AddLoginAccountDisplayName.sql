/*
    DocFlexy Team Management prerequisite.
    Run once against the same database used by EnterpriseContentOrganizerAPI.
    DisplayName is nullable to preserve all existing user records.
*/
IF COL_LENGTH('dbo.LoginAccount', 'DisplayName') IS NULL
BEGIN
    ALTER TABLE dbo.LoginAccount ADD DisplayName NVARCHAR(200) NULL;
END
GO
