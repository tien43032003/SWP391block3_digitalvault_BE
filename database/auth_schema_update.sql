-- Cập nhật database cho chức năng 1 (Auth): refresh token + số định danh.
-- Chạy trên DigitalVaultDB sau khi đã chạy DigitalVault_Script.sql.

IF COL_LENGTH('dbo.USERS', 'IdentityNumber') IS NULL
    ALTER TABLE dbo.USERS ADD IdentityNumber nvarchar(20) NULL;
GO

IF OBJECT_ID('dbo.REFRESH_TOKENS', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.REFRESH_TOKENS (
        Id              int IDENTITY(1,1) NOT NULL,
        UserId          int NOT NULL,
        Token           nvarchar(500) NOT NULL,
        ExpiresAt       datetime2 NOT NULL,
        IsRevoked       bit NOT NULL,
        CreatedAt       datetime2 NOT NULL CONSTRAINT DF_REFRESH_TOKENS_CreatedAt DEFAULT (sysdatetime()),
        ReplacedByToken nvarchar(max) NULL,
        UpdatedAt       datetime2 NULL,
        CONSTRAINT PK_REFRESH_TOKENS PRIMARY KEY (Id),
        CONSTRAINT FK_RefreshTokens_Users FOREIGN KEY (UserId) REFERENCES dbo.USERS (UserId) ON DELETE CASCADE,
        CONSTRAINT UQ_REFRESH_TOKENS_Token UNIQUE (Token)
    );
    CREATE INDEX IX_REFRESH_TOKENS_UserId ON dbo.REFRESH_TOKENS (UserId);
END
GO
