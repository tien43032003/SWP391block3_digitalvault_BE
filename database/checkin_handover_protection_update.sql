-- Member 2 migration: Activity Check-In / Inactivity Auto-Handover, FileHash (SHA-256) & Integrity Protection
-- Idempotent script for SQL Server (DigitalVaultDB)

IF COL_LENGTH('dbo.ASSET_DOCUMENTS', 'FileHash') IS NULL
BEGIN
    ALTER TABLE dbo.ASSET_DOCUMENTS
        ADD FileHash varchar(64) NULL;
END
GO

IF COL_LENGTH('dbo.HANDOVER_DOCUMENTS', 'FileHash') IS NULL
BEGIN
    ALTER TABLE dbo.HANDOVER_DOCUMENTS
        ADD FileHash varchar(64) NULL;
END
GO

IF COL_LENGTH('dbo.HANDOVER_REQUESTS', 'TriggeredByCheckId') IS NULL
BEGIN
    ALTER TABLE dbo.HANDOVER_REQUESTS
        ADD TriggeredByCheckId int NULL;
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_HandoverReq_ProofOfLife')
BEGIN
    ALTER TABLE dbo.HANDOVER_REQUESTS
        ADD CONSTRAINT FK_HandoverReq_ProofOfLife
        FOREIGN KEY (TriggeredByCheckId) REFERENCES dbo.PROOF_OF_LIFE (CheckId) ON DELETE SET NULL;
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_PROOF_OF_LIFE_UserId' AND object_id = OBJECT_ID('dbo.PROOF_OF_LIFE'))
BEGIN
    CREATE INDEX IX_PROOF_OF_LIFE_UserId ON dbo.PROOF_OF_LIFE (UserId);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_PROOF_OF_LIFE_Status_NextPingDue' AND object_id = OBJECT_ID('dbo.PROOF_OF_LIFE'))
BEGIN
    CREATE INDEX IX_PROOF_OF_LIFE_Status_NextPingDue ON dbo.PROOF_OF_LIFE (Status, NextPingDue);
END
GO
