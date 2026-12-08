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

IF OBJECT_ID('dbo.HANDOVER_DISPUTES', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.HANDOVER_DISPUTES (
        DisputeId       int IDENTITY(1,1) NOT NULL,
        RequestId       int NOT NULL,
        HandoverId      int NULL,
        RaisedBy        int NOT NULL,
        DisputeType     varchar(30) NOT NULL CONSTRAINT DF_HandoverDisputes_DisputeType DEFAULT ('Other'),
        Reason          nvarchar(1000) NOT NULL,
        Status          varchar(20) NOT NULL CONSTRAINT DF_HandoverDisputes_Status DEFAULT ('Open'),
        ResolutionNote  nvarchar(1000) NULL,
        ResolvedBy      int NULL,
        CreatedAt       datetime2(7) NOT NULL CONSTRAINT DF_HandoverDisputes_CreatedAt DEFAULT (sysdatetime()),
        ResolvedAt      datetime2(7) NULL,
        CONSTRAINT PK_HANDOVER_DISPUTES PRIMARY KEY CLUSTERED (DisputeId ASC),
        CONSTRAINT FK_Disputes_Requests FOREIGN KEY (RequestId) REFERENCES dbo.HANDOVER_REQUESTS (RequestId) ON DELETE CASCADE,
        CONSTRAINT FK_Disputes_HandoverCases FOREIGN KEY (HandoverId) REFERENCES dbo.HANDOVER_CASES (HandoverId),
        CONSTRAINT FK_Disputes_RaisedBy FOREIGN KEY (RaisedBy) REFERENCES dbo.USERS (UserId),
        CONSTRAINT FK_Disputes_ResolvedBy FOREIGN KEY (ResolvedBy) REFERENCES dbo.USERS (UserId)
    );
    CREATE INDEX IX_HANDOVER_DISPUTES_RequestId ON dbo.HANDOVER_DISPUTES (RequestId);
END
GO

IF OBJECT_ID('dbo.DISPUTE_VOTES', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.DISPUTE_VOTES (
        VoteId      int IDENTITY(1,1) NOT NULL,
        DisputeId   int NOT NULL,
        VoterId     int NOT NULL,
        Decision    varchar(20) NOT NULL,
        Comment     nvarchar(500) NULL,
        VotedAt     datetime2(7) NOT NULL CONSTRAINT DF_DisputeVotes_VotedAt DEFAULT (sysdatetime()),
        CONSTRAINT PK_DISPUTE_VOTES PRIMARY KEY CLUSTERED (VoteId ASC),
        CONSTRAINT FK_DisputeVotes_Disputes FOREIGN KEY (DisputeId) REFERENCES dbo.HANDOVER_DISPUTES (DisputeId) ON DELETE CASCADE,
        CONSTRAINT FK_DisputeVotes_Users FOREIGN KEY (VoterId) REFERENCES dbo.USERS (UserId),
        CONSTRAINT UQ_DisputeVotes_Dispute_Voter UNIQUE (DisputeId, VoterId)
    );
END
GO
