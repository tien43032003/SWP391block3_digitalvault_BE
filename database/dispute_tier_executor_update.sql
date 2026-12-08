-- Member 3 migration: Beneficiary Tier, Handover Disputes & Votes, Executor Permissions & Rewards
-- Idempotent script for SQL Server (DigitalVaultDB)

IF COL_LENGTH('dbo.BENEFICIARY_ASSIGNMENTS', 'RelationshipType') IS NULL
    ALTER TABLE dbo.BENEFICIARY_ASSIGNMENTS
        ADD RelationshipType nvarchar(50) NOT NULL CONSTRAINT DF_BenAssign_RelationshipType DEFAULT (N'Other');
GO

IF COL_LENGTH('dbo.BENEFICIARY_ASSIGNMENTS', 'Tier') IS NULL
    ALTER TABLE dbo.BENEFICIARY_ASSIGNMENTS
        ADD Tier int NOT NULL CONSTRAINT DF_BenAssign_Tier DEFAULT (4);
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'CK_BenAssign_Tier')
    ALTER TABLE dbo.BENEFICIARY_ASSIGNMENTS
        ADD CONSTRAINT CK_BenAssign_Tier CHECK (Tier BETWEEN 1 AND 4);
GO
