/* Run against the same DocFlexy database used by the API. Back up first. */
IF OBJECT_ID('dbo.CustomerSubscriptions','U') IS NULL CREATE TABLE dbo.CustomerSubscriptions(
 Id BIGINT IDENTITY(1,1) PRIMARY KEY, Email NVARCHAR(320) NOT NULL, PlanCode NVARCHAR(40) NOT NULL,
 StorageGb INT NOT NULL, AmountPaise BIGINT NOT NULL, Currency NVARCHAR(3) NOT NULL,
 Status NVARCHAR(40) NOT NULL, RazorpayOrderId NVARCHAR(80) NULL, RazorpayPaymentId NVARCHAR(80) NULL,
 CreatedUtc DATETIME2 NOT NULL, PaidUtc DATETIME2 NULL, PeriodEndUtc DATETIME2 NULL);
IF OBJECT_ID('dbo.SubscriptionPayments','U') IS NULL CREATE TABLE dbo.SubscriptionPayments(
 Id BIGINT IDENTITY(1,1) PRIMARY KEY, SubscriptionId BIGINT NOT NULL, RazorpayOrderId NVARCHAR(80) NOT NULL,
 RazorpayPaymentId NVARCHAR(80) NOT NULL, AmountPaise BIGINT NOT NULL, Status NVARCHAR(30) NOT NULL,
 CreatedUtc DATETIME2 NOT NULL, VerifiedUtc DATETIME2 NULL,
 CONSTRAINT FK_SubscriptionPayments_Subscriptions FOREIGN KEY(SubscriptionId) REFERENCES dbo.CustomerSubscriptions(Id));
IF OBJECT_ID('dbo.EnterpriseCreationRequests','U') IS NULL CREATE TABLE dbo.EnterpriseCreationRequests(
 Id BIGINT IDENTITY(1,1) PRIMARY KEY, SubscriptionId BIGINT NOT NULL, Email NVARCHAR(320) NOT NULL,
 EnterpriseName NVARCHAR(200) NOT NULL, PrimaryAddressLine1 NVARCHAR(300) NULL, PrimaryCity NVARCHAR(100) NULL,
 PrimaryState NVARCHAR(100) NULL, PrimaryZip NVARCHAR(20) NULL, CellPhone NVARCHAR(30) NULL,
 Status NVARCHAR(30) NOT NULL, EnterpriseId BIGINT NULL, CreatedUtc DATETIME2 NOT NULL,
 ReviewedUtc DATETIME2 NULL, ReviewNotes NVARCHAR(1000) NULL,
 CONSTRAINT FK_EnterpriseRequests_Subscriptions FOREIGN KEY(SubscriptionId) REFERENCES dbo.CustomerSubscriptions(Id));
IF OBJECT_ID('dbo.DepartmentCreationRequests','U') IS NULL CREATE TABLE dbo.DepartmentCreationRequests(
 Id BIGINT IDENTITY(1,1) PRIMARY KEY, EnterpriseId BIGINT NOT NULL, RequestedByLoginAccountId BIGINT NOT NULL,
 DepartmentName NVARCHAR(200) NOT NULL, DepartmentColor NVARCHAR(30) NULL, Status NVARCHAR(30) NOT NULL,
 DepartmentId BIGINT NULL, CreatedUtc DATETIME2 NOT NULL, ReviewedUtc DATETIME2 NULL, ReviewNotes NVARCHAR(1000) NULL);
IF OBJECT_ID('dbo.AccountActivations','U') IS NULL CREATE TABLE dbo.AccountActivations(
 Id BIGINT IDENTITY(1,1) PRIMARY KEY, LoginAccountId BIGINT NOT NULL, TokenHash NVARCHAR(64) NOT NULL,
 ExpiresUtc DATETIME2 NOT NULL, UsedUtc DATETIME2 NULL, CreatedUtc DATETIME2 NOT NULL,
 CONSTRAINT FK_AccountActivations_LoginAccount FOREIGN KEY(LoginAccountId) REFERENCES dbo.LoginAccount(LoginAccountID));
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name='UX_CustomerSubscriptions_RazorpayOrderId' AND object_id=OBJECT_ID('dbo.CustomerSubscriptions')) CREATE UNIQUE INDEX UX_CustomerSubscriptions_RazorpayOrderId ON dbo.CustomerSubscriptions(RazorpayOrderId) WHERE RazorpayOrderId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name='UX_SubscriptionPayments_RazorpayPaymentId' AND object_id=OBJECT_ID('dbo.SubscriptionPayments')) CREATE UNIQUE INDEX UX_SubscriptionPayments_RazorpayPaymentId ON dbo.SubscriptionPayments(RazorpayPaymentId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name='IX_CustomerSubscriptions_Email_Status' AND object_id=OBJECT_ID('dbo.CustomerSubscriptions')) CREATE INDEX IX_CustomerSubscriptions_Email_Status ON dbo.CustomerSubscriptions(Email,Status);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name='IX_EnterpriseCreationRequests_Status' AND object_id=OBJECT_ID('dbo.EnterpriseCreationRequests')) CREATE INDEX IX_EnterpriseCreationRequests_Status ON dbo.EnterpriseCreationRequests(Status,CreatedUtc);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name='IX_DepartmentCreationRequests_Status' AND object_id=OBJECT_ID('dbo.DepartmentCreationRequests')) CREATE INDEX IX_DepartmentCreationRequests_Status ON dbo.DepartmentCreationRequests(Status,CreatedUtc);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name='UX_AccountActivations_TokenHash' AND object_id=OBJECT_ID('dbo.AccountActivations')) CREATE UNIQUE INDEX UX_AccountActivations_TokenHash ON dbo.AccountActivations(TokenHash);

IF OBJECT_ID('dbo.SubscriptionEmailVerifications','U') IS NULL CREATE TABLE dbo.SubscriptionEmailVerifications(
 Id BIGINT IDENTITY(1,1) PRIMARY KEY, Email NVARCHAR(320) NOT NULL, CodeHash NVARCHAR(64) NOT NULL,
 ExpiresUtc DATETIME2 NOT NULL, VerifiedUtc DATETIME2 NULL, CreatedUtc DATETIME2 NOT NULL);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name='IX_SubscriptionEmailVerifications_Email_Expiry' AND object_id=OBJECT_ID('dbo.SubscriptionEmailVerifications')) CREATE INDEX IX_SubscriptionEmailVerifications_Email_Expiry ON dbo.SubscriptionEmailVerifications(Email,ExpiresUtc);

IF COL_LENGTH('dbo.CustomerSubscriptions','EnterpriseId') IS NULL ALTER TABLE dbo.CustomerSubscriptions ADD EnterpriseId BIGINT NULL;


-- Developer test plan storage precision (10 MB). Safe to run repeatedly.
IF COL_LENGTH('dbo.CustomerSubscriptions','StorageMb') IS NULL
    ALTER TABLE dbo.CustomerSubscriptions ADD StorageMb INT NOT NULL CONSTRAINT DF_CustomerSubscriptions_StorageMb DEFAULT (0);

IF COL_LENGTH('dbo.CustomerSubscriptions','PendingStorageMb') IS NULL
    ALTER TABLE dbo.CustomerSubscriptions ADD PendingStorageMb INT NULL;
