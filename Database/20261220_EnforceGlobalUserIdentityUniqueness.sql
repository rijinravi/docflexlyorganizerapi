/*
  DocFlexly global identity and enterprise-isolation safeguards.

  Review the preflight checks before running this script. It intentionally stops
  rather than deleting or merging existing accounts/memberships when legacy
  duplicate data is found.
*/
SET XACT_ABORT ON;
GO

IF EXISTS (
    SELECT LOWER(LTRIM(RTRIM(EmailAddress)))
    FROM dbo.LoginAccount
    WHERE EmailAddress IS NOT NULL AND LTRIM(RTRIM(EmailAddress)) <> ''
    GROUP BY LOWER(LTRIM(RTRIM(EmailAddress)))
    HAVING COUNT_BIG(*) > 1
)
    THROW 51001, 'Duplicate email addresses exist in LoginAccount. Resolve them before applying DocFlexly identity constraints.', 1;
GO

IF EXISTS (
    SELECT LOWER(LTRIM(RTRIM(Username)))
    FROM dbo.LoginAccount
    WHERE Username IS NOT NULL AND LTRIM(RTRIM(Username)) <> ''
    GROUP BY LOWER(LTRIM(RTRIM(Username)))
    HAVING COUNT_BIG(*) > 1
)
    THROW 51002, 'Duplicate usernames exist in LoginAccount. Resolve them before applying DocFlexly identity constraints.', 1;
GO

IF EXISTS (
    SELECT 1 FROM dbo.LoginAccount
    WHERE (EmailAddress IS NOT NULL AND LEN(LTRIM(RTRIM(EmailAddress))) > 254)
       OR (Username IS NOT NULL AND LEN(LTRIM(RTRIM(Username))) > 254)
)
    THROW 51005, 'An email address or username exceeds 254 characters. Review these values before applying the normalized identity indexes.', 1;
GO

IF EXISTS (
    SELECT mobileNumber
    FROM dbo.LoginAccount
    WHERE mobileNumber IS NOT NULL AND mobileNumber > 0
    GROUP BY mobileNumber
    HAVING COUNT_BIG(*) > 1
)
    THROW 51003, 'Duplicate mobile numbers exist in LoginAccount. Resolve them before applying DocFlexly identity constraints.', 1;
GO

IF EXISTS (
    SELECT LoginAccountID
    FROM dbo.LoginAccountEnterPrise
    WHERE IsActive = 1
    GROUP BY LoginAccountID
    HAVING COUNT_BIG(*) > 1
)
    THROW 51004, 'Some users are actively linked to multiple enterprises. Review these memberships before applying the single-enterprise rule.', 1;
GO

BEGIN TRANSACTION;

IF COL_LENGTH('dbo.LoginAccount', 'NormalizedEmailAddress') IS NULL
    ALTER TABLE dbo.LoginAccount
    ADD NormalizedEmailAddress AS CONVERT(nvarchar(254), LOWER(LTRIM(RTRIM(EmailAddress)))) PERSISTED;

IF COL_LENGTH('dbo.LoginAccount', 'NormalizedUsername') IS NULL
    ALTER TABLE dbo.LoginAccount
    ADD NormalizedUsername AS CONVERT(nvarchar(254), LOWER(LTRIM(RTRIM(Username)))) PERSISTED;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_LoginAccount_NormalizedEmailAddress' AND object_id = OBJECT_ID('dbo.LoginAccount'))
    CREATE UNIQUE INDEX UX_LoginAccount_NormalizedEmailAddress
        ON dbo.LoginAccount(NormalizedEmailAddress)
        WHERE NormalizedEmailAddress IS NOT NULL AND NormalizedEmailAddress <> '';

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_LoginAccount_NormalizedUsername' AND object_id = OBJECT_ID('dbo.LoginAccount'))
    CREATE UNIQUE INDEX UX_LoginAccount_NormalizedUsername
        ON dbo.LoginAccount(NormalizedUsername)
        WHERE NormalizedUsername IS NOT NULL AND NormalizedUsername <> '';

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_LoginAccount_MobileNumber' AND object_id = OBJECT_ID('dbo.LoginAccount'))
    CREATE UNIQUE INDEX UX_LoginAccount_MobileNumber
        ON dbo.LoginAccount(mobileNumber)
        WHERE mobileNumber IS NOT NULL AND mobileNumber > 0;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_LoginAccountEnterPrise_OneActiveEnterprisePerUser' AND object_id = OBJECT_ID('dbo.LoginAccountEnterPrise'))
    CREATE UNIQUE INDEX UX_LoginAccountEnterPrise_OneActiveEnterprisePerUser
        ON dbo.LoginAccountEnterPrise(LoginAccountID)
        WHERE IsActive = 1;

COMMIT TRANSACTION;
GO
