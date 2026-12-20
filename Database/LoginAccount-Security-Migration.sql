/* DocFlexy LoginAccount security update. Run once against the DocFlexy database. */
IF COL_LENGTH('dbo.LoginAccount', 'Password') IS NOT NULL
BEGIN
    ALTER TABLE dbo.LoginAccount ALTER COLUMN [Password] NVARCHAR(500) NULL;
END;
GO

IF COL_LENGTH('dbo.LoginAccount', 'mobileNumber') IS NULL
BEGIN
    ALTER TABLE dbo.LoginAccount ADD mobileNumber NVARCHAR(30) NULL;
END;
GO
