IF COL_LENGTH('dbo.FileContent','CurrentVersionCreatedBy') IS NULL ALTER TABLE dbo.FileContent ADD CurrentVersionCreatedBy NVARCHAR(256) NULL;
IF COL_LENGTH('dbo.FileContent','CurrentVersionCreatedUtc') IS NULL ALTER TABLE dbo.FileContent ADD CurrentVersionCreatedUtc DATETIME2 NULL;
GO