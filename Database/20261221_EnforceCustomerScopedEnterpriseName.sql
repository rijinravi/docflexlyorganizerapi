/*
  Enforce enterprise-name uniqueness per customer owner.
  The same enterprise name may be used by different owner email addresses.
  Review the preflight check before applying this script.
*/
SET XACT_ABORT ON;
GO

IF EXISTS (
    SELECT 1
    FROM dbo.EnterPrise
    WHERE EmailAddress IS NOT NULL
      AND LTRIM(RTRIM(EmailAddress)) <> ''
      AND EnterpriseName IS NOT NULL
      AND LTRIM(RTRIM(EnterpriseName)) <> ''
    GROUP BY LOWER(LTRIM(RTRIM(EmailAddress))), LOWER(LTRIM(RTRIM(EnterpriseName)))
    HAVING COUNT_BIG(*) > 1
)
    THROW 51020, 'Duplicate enterprise names exist for the same owner email. Resolve these rows before applying the customer-scoped uniqueness index.', 1;
GO

IF EXISTS (
    SELECT 1
    FROM dbo.EnterPrise
    WHERE EnterpriseName IS NOT NULL
      AND LEN(LTRIM(RTRIM(EnterpriseName))) > 450
)
    THROW 51021, 'An enterprise name exceeds 450 characters. Shorten the value before applying the normalized-name index.', 1;
GO

BEGIN TRANSACTION;

IF COL_LENGTH('dbo.EnterPrise', 'NormalizedEnterpriseEmail') IS NULL
    ALTER TABLE dbo.EnterPrise
    ADD NormalizedEnterpriseEmail AS
        CONVERT(nvarchar(254), LOWER(LTRIM(RTRIM(EmailAddress)))) PERSISTED;

IF COL_LENGTH('dbo.EnterPrise', 'NormalizedEnterpriseName') IS NULL
    ALTER TABLE dbo.EnterPrise
    ADD NormalizedEnterpriseName AS
        CONVERT(nvarchar(450), LOWER(LTRIM(RTRIM(EnterpriseName)))) PERSISTED;

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = 'UX_EnterPrise_OwnerEmail_NormalizedName'
      AND object_id = OBJECT_ID('dbo.EnterPrise')
)
    CREATE UNIQUE INDEX UX_EnterPrise_OwnerEmail_NormalizedName
        ON dbo.EnterPrise(NormalizedEnterpriseEmail, NormalizedEnterpriseName)
        WHERE NormalizedEnterpriseEmail IS NOT NULL
          AND NormalizedEnterpriseEmail <> ''
          AND NormalizedEnterpriseName IS NOT NULL
          AND NormalizedEnterpriseName <> '';

COMMIT TRANSACTION;
GO
