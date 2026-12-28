/*
  DocFlexly subscription plan configuration.
  Run once against the same database used by the API.
  Prices are stored in paise: ₹999 = 99900.
*/
IF OBJECT_ID('dbo.SubscriptionPlans', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SubscriptionPlans
    (
        Code NVARCHAR(40) NOT NULL CONSTRAINT PK_SubscriptionPlans PRIMARY KEY,
        Name NVARCHAR(100) NOT NULL,
        StorageGb INT NOT NULL CONSTRAINT DF_SubscriptionPlans_StorageGb DEFAULT (0),
        StorageMb INT NOT NULL CONSTRAINT DF_SubscriptionPlans_StorageMb DEFAULT (0),
        AmountPaise BIGINT NOT NULL,
        Currency NVARCHAR(3) NOT NULL CONSTRAINT DF_SubscriptionPlans_Currency DEFAULT ('INR'),
        IsActive BIT NOT NULL CONSTRAINT DF_SubscriptionPlans_IsActive DEFAULT (1),
        IsDevelopmentOnly BIT NOT NULL CONSTRAINT DF_SubscriptionPlans_IsDevelopmentOnly DEFAULT (0),
        DisplayOrder INT NOT NULL CONSTRAINT DF_SubscriptionPlans_DisplayOrder DEFAULT (0),
        CONSTRAINT CK_SubscriptionPlans_Storage CHECK (StorageGb >= 0 AND StorageMb >= 0),
        CONSTRAINT CK_SubscriptionPlans_Amount CHECK (AmountPaise >= 0)
    );
END;

-- Seed the current public plans only when they do not already exist.
-- Existing rows are intentionally not overwritten, so later price changes
-- made directly in this table survive a re-run of this script.
IF NOT EXISTS (SELECT 1 FROM dbo.SubscriptionPlans WHERE Code = 'STARTER5')
    INSERT dbo.SubscriptionPlans (Code, Name, StorageGb, StorageMb, AmountPaise, Currency, IsActive, IsDevelopmentOnly, DisplayOrder)
    VALUES ('STARTER5', 'Starter', 5, 0, 99900, 'INR', 1, 0, 1);

IF NOT EXISTS (SELECT 1 FROM dbo.SubscriptionPlans WHERE Code = 'GROWTH10')
    INSERT dbo.SubscriptionPlans (Code, Name, StorageGb, StorageMb, AmountPaise, Currency, IsActive, IsDevelopmentOnly, DisplayOrder)
    VALUES ('GROWTH10', 'Growth', 10, 0, 199900, 'INR', 1, 0, 2);

IF NOT EXISTS (SELECT 1 FROM dbo.SubscriptionPlans WHERE Code = 'BUSINESS15')
    INSERT dbo.SubscriptionPlans (Code, Name, StorageGb, StorageMb, AmountPaise, Currency, IsActive, IsDevelopmentOnly, DisplayOrder)
    VALUES ('BUSINESS15', 'Business', 15, 0, 299900, 'INR', 1, 0, 3);

IF NOT EXISTS (SELECT 1 FROM dbo.SubscriptionPlans WHERE Code = 'DEV10MB')
    INSERT dbo.SubscriptionPlans (Code, Name, StorageGb, StorageMb, AmountPaise, Currency, IsActive, IsDevelopmentOnly, DisplayOrder)
    VALUES ('DEV10MB', 'Developer Test', 0, 10, 100, 'INR', 1, 1, 99);
