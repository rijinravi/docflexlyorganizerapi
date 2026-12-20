/*
  DocFlexy role separation
  Adds a dedicated Super Admin capability. Existing special users remain approval-only.
  Run this script once against the DocFlexy database before deploying the API.
*/
IF COL_LENGTH('dbo.LoginAccount', 'IsSuperAdmin') IS NULL
BEGIN
    ALTER TABLE dbo.LoginAccount
    ADD IsSuperAdmin BIT NOT NULL
        CONSTRAINT DF_LoginAccount_IsSuperAdmin DEFAULT (0) WITH VALUES;
END
GO

/*
  IMPORTANT: Explicitly grant Super Admin to the designated account.
  Replace the value below with the actual Super Admin username before running.
  Do not grant this flag to ordinary special users.
*/
-- UPDATE dbo.LoginAccount SET IsSuperAdmin = 1 WHERE Username = 'your-super-admin-username';
GO
