-- Member 1 migration: Configurable Asset Types, System Configs, Asset Co-Owners, and remove Allocation (%)
-- Idempotent script for SQL Server (DigitalVaultDB)

IF OBJECT_ID('dbo.ASSET_TYPES', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.ASSET_TYPES (
        AssetTypeId        int IDENTITY(1,1) NOT NULL,
        TypeCode           varchar(50) NOT NULL,
        TypeName           nvarchar(100) NOT NULL,
        Description        nvarchar(500) NULL,
        AllowedExtensions  varchar(500) NOT NULL,
        AllowedMimeTypes   varchar(500) NOT NULL,
        MaxFileSizeBytes   bigint NULL,
        MetadataSchemaJson nvarchar(max) NULL,
        IsActive           bit NOT NULL CONSTRAINT DF_ASSET_TYPES_IsActive DEFAULT (1),
        CreatedAt          datetime2(7) NOT NULL CONSTRAINT DF_ASSET_TYPES_CreatedAt DEFAULT (sysdatetime()),
        UpdatedAt          datetime2(7) NOT NULL CONSTRAINT DF_ASSET_TYPES_UpdatedAt DEFAULT (sysdatetime()),
        CONSTRAINT PK_ASSET_TYPES PRIMARY KEY CLUSTERED (AssetTypeId ASC),
        CONSTRAINT UQ_ASSET_TYPES_TypeCode UNIQUE (TypeCode)
    );
END
GO

IF OBJECT_ID('dbo.SYSTEM_CONFIGS', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SYSTEM_CONFIGS (
        ConfigKey   varchar(100) NOT NULL,
        ConfigValue nvarchar(1000) NOT NULL,
        ValueType   varchar(20) NOT NULL CONSTRAINT DF_SYSTEM_CONFIGS_ValueType DEFAULT ('String'),
        Category    varchar(50) NOT NULL CONSTRAINT DF_SYSTEM_CONFIGS_Category DEFAULT ('General'),
        Description nvarchar(500) NULL,
        UpdatedBy   int NULL,
        UpdatedAt   datetime2(7) NOT NULL CONSTRAINT DF_SYSTEM_CONFIGS_UpdatedAt DEFAULT (sysdatetime()),
        CONSTRAINT PK_SYSTEM_CONFIGS PRIMARY KEY CLUSTERED (ConfigKey ASC),
        CONSTRAINT FK_SystemConfigs_Users FOREIGN KEY (UpdatedBy) REFERENCES dbo.USERS (UserId) ON DELETE SET NULL
    );
END
GO

IF OBJECT_ID('dbo.ASSET_CO_OWNERS', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.ASSET_CO_OWNERS (
        CoOwnerId       int IDENTITY(1,1) NOT NULL,
        AssetId         int NOT NULL,
        UserId          int NOT NULL,
        Role            varchar(30) NOT NULL CONSTRAINT DF_ASSET_CO_OWNERS_Role DEFAULT ('CoOwner'),
        PermissionLevel varchar(30) NOT NULL CONSTRAINT DF_ASSET_CO_OWNERS_PermissionLevel DEFAULT ('Read'),
        Status          varchar(20) NOT NULL CONSTRAINT DF_ASSET_CO_OWNERS_Status DEFAULT ('Active'),
        Note            nvarchar(500) NULL,
        AddedBy         int NOT NULL,
        CreatedAt       datetime2(7) NOT NULL CONSTRAINT DF_ASSET_CO_OWNERS_CreatedAt DEFAULT (sysdatetime()),
        UpdatedAt       datetime2(7) NOT NULL CONSTRAINT DF_ASSET_CO_OWNERS_UpdatedAt DEFAULT (sysdatetime()),
        CONSTRAINT PK_ASSET_CO_OWNERS PRIMARY KEY CLUSTERED (CoOwnerId ASC),
        CONSTRAINT FK_AssetCoOwners_Assets FOREIGN KEY (AssetId) REFERENCES dbo.DIGITAL_ASSETS (AssetId) ON DELETE CASCADE,
        CONSTRAINT FK_AssetCoOwners_Users FOREIGN KEY (UserId) REFERENCES dbo.USERS (UserId),
        CONSTRAINT FK_AssetCoOwners_AddedBy FOREIGN KEY (AddedBy) REFERENCES dbo.USERS (UserId)
    );
    CREATE INDEX IX_ASSET_CO_OWNERS_AssetId ON dbo.ASSET_CO_OWNERS (AssetId);
    CREATE INDEX IX_ASSET_CO_OWNERS_UserId ON dbo.ASSET_CO_OWNERS (UserId);
END
GO

IF COL_LENGTH('dbo.DIGITAL_ASSETS', 'AssetTypeId') IS NULL
BEGIN
    ALTER TABLE dbo.DIGITAL_ASSETS
        ADD AssetTypeId int NULL;
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_Assets_AssetTypes')
BEGIN
    ALTER TABLE dbo.DIGITAL_ASSETS
        ADD CONSTRAINT FK_Assets_AssetTypes FOREIGN KEY (AssetTypeId) REFERENCES dbo.ASSET_TYPES (AssetTypeId) ON DELETE SET NULL;
END
GO

IF COL_LENGTH('dbo.DIGITAL_ASSETS', 'MetadataJson') IS NULL
BEGIN
    ALTER TABLE dbo.DIGITAL_ASSETS
        ADD MetadataJson nvarchar(max) NULL;
END
GO

IF COL_LENGTH('dbo.ASSET_DOCUMENTS', 'FileSizeBytes') IS NULL
BEGIN
    ALTER TABLE dbo.ASSET_DOCUMENTS
        ADD FileSizeBytes bigint NOT NULL CONSTRAINT DF_AssetDocs_FileSizeBytes DEFAULT (0);
END
GO

IF COL_LENGTH('dbo.BENEFICIARY_ASSIGNMENTS', 'Allocation') IS NOT NULL
BEGIN
    DECLARE @ConstraintName nvarchar(200);
    SELECT @ConstraintName = dc.name
    FROM sys.default_constraints dc
    INNER JOIN sys.columns c ON dc.parent_object_id = c.object_id AND dc.parent_column_id = c.column_id
    WHERE dc.parent_object_id = OBJECT_ID('dbo.BENEFICIARY_ASSIGNMENTS')
      AND c.name = 'Allocation';

    IF @ConstraintName IS NOT NULL
        EXEC('ALTER TABLE dbo.BENEFICIARY_ASSIGNMENTS DROP CONSTRAINT [' + @ConstraintName + ']');

    ALTER TABLE dbo.BENEFICIARY_ASSIGNMENTS DROP COLUMN Allocation;
END
GO

-- Seed default Asset Types (spiritual & information assets)
IF NOT EXISTS (SELECT 1 FROM dbo.ASSET_TYPES WHERE TypeCode = 'DOCUMENT')
    INSERT INTO dbo.ASSET_TYPES (TypeCode, TypeName, Description, AllowedExtensions, AllowedMimeTypes, MaxFileSizeBytes, MetadataSchemaJson, IsActive)
    VALUES ('DOCUMENT', N'Tài liệu / Di chúc / Hợp đồng', N'Tài liệu số, bản scan di chúc, thư ủy thác', '.pdf,.doc,.docx,.txt', 'application/pdf,application/msword,application/vnd.openxmlformats-officedocument.wordprocessingml.document,text/plain', 26214400, N'{"fields":["documentTitle","notes"]}', 1);

IF NOT EXISTS (SELECT 1 FROM dbo.ASSET_TYPES WHERE TypeCode = 'IMAGE')
    INSERT INTO dbo.ASSET_TYPES (TypeCode, TypeName, Description, AllowedExtensions, AllowedMimeTypes, MaxFileSizeBytes, MetadataSchemaJson, IsActive)
    VALUES ('IMAGE', N'Hình ảnh kỷ niệm', N'Ảnh gia đình, ảnh kỷ vật tinh thần', '.png,.jpg,.jpeg,.webp,.gif', 'image/png,image/jpeg,image/webp,image/gif', 15728640, N'{"fields":["albumName","capturedDate","caption"]}', 1);

IF NOT EXISTS (SELECT 1 FROM dbo.ASSET_TYPES WHERE TypeCode = 'DIARY')
    INSERT INTO dbo.ASSET_TYPES (TypeCode, TypeName, Description, AllowedExtensions, AllowedMimeTypes, MaxFileSizeBytes, MetadataSchemaJson, IsActive)
    VALUES ('DIARY', N'Nhật ký / Thư nhắn', N'Nhật ký cá nhân, lời nhắn gửi người thân', '.txt,.md,.pdf,.docx', 'text/plain,text/markdown,application/pdf,application/vnd.openxmlformats-officedocument.wordprocessingml.document', 10485760, N'{"fields":["writtenDate","recipientNote"]}', 1);

IF NOT EXISTS (SELECT 1 FROM dbo.ASSET_TYPES WHERE TypeCode = 'SOCIAL_ACCOUNT')
    INSERT INTO dbo.ASSET_TYPES (TypeCode, TypeName, Description, AllowedExtensions, AllowedMimeTypes, MaxFileSizeBytes, MetadataSchemaJson, IsActive)
    VALUES ('SOCIAL_ACCOUNT', N'Tài khoản mạng xã hội / Email', N'Thông tin đăng nhập, hướng dẫn xử lý tài khoản MXH/Email', '.txt,.json,.pdf,.png,.jpg', 'text/plain,application/json,application/pdf,image/png,image/jpeg', 10485760, N'{"fields":["platform","username","recoveryHint"]}', 1);

IF NOT EXISTS (SELECT 1 FROM dbo.ASSET_TYPES WHERE TypeCode = 'SAFE_CODE')
    INSERT INTO dbo.ASSET_TYPES (TypeCode, TypeName, Description, AllowedExtensions, AllowedMimeTypes, MaxFileSizeBytes, MetadataSchemaJson, IsActive)
    VALUES ('SAFE_CODE', N'Mã khóa két sắt / Khóa số', N'Mã PIN, tổ hợp khóa két sắt, hướng dẫn mở khóa', '.txt,.json,.pdf,.png,.jpg', 'text/plain,application/json,application/pdf,image/png,image/jpeg', 10485760, N'{"fields":["location","lockType","hint"]}', 1);

IF NOT EXISTS (SELECT 1 FROM dbo.ASSET_TYPES WHERE TypeCode = 'DIGITAL_KEY')
    INSERT INTO dbo.ASSET_TYPES (TypeCode, TypeName, Description, AllowedExtensions, AllowedMimeTypes, MaxFileSizeBytes, MetadataSchemaJson, IsActive)
    VALUES ('DIGITAL_KEY', N'Khóa số / Recovery Key', N'Khóa phục hồi, SSH/PGP key, mật mã thiết bị', '.txt,.json,.key,.pem,.pdf', 'text/plain,application/json,application/octet-stream,application/pdf', 10485760, N'{"fields":["keyPurpose","backupLocation"]}', 1);
GO

-- Seed default System Configs
IF NOT EXISTS (SELECT 1 FROM dbo.SYSTEM_CONFIGS WHERE ConfigKey = 'Storage.DefaultMaxBytes')
    INSERT INTO dbo.SYSTEM_CONFIGS (ConfigKey, ConfigValue, ValueType, Category, Description)
    VALUES ('Storage.DefaultMaxBytes', N'1073741824', 'Long', 'Storage', N'Dung lượng lưu trữ mặc định tối đa mỗi chủ sở hữu (bytes, mặc định 1 GB)');

IF NOT EXISTS (SELECT 1 FROM dbo.SYSTEM_CONFIGS WHERE ConfigKey = 'Upload.MaxFileSizeBytes')
    INSERT INTO dbo.SYSTEM_CONFIGS (ConfigKey, ConfigValue, ValueType, Category, Description)
    VALUES ('Upload.MaxFileSizeBytes', N'26214400', 'Long', 'Upload', N'Kích thước tối đa mặc định cho mỗi tệp tải lên (bytes, mặc định 25 MB)');

IF NOT EXISTS (SELECT 1 FROM dbo.SYSTEM_CONFIGS WHERE ConfigKey = 'Upload.DefaultAllowedExtensions')
    INSERT INTO dbo.SYSTEM_CONFIGS (ConfigKey, ConfigValue, ValueType, Category, Description)
    VALUES ('Upload.DefaultAllowedExtensions', N'.pdf,.png,.jpg,.jpeg,.txt,.docx,.json', 'Csv', 'Upload', N'Danh sách đuôi tệp mặc định được phép tải lên khi tài sản không gắn AssetType');

IF NOT EXISTS (SELECT 1 FROM dbo.SYSTEM_CONFIGS WHERE ConfigKey = 'Upload.DefaultAllowedMimeTypes')
    INSERT INTO dbo.SYSTEM_CONFIGS (ConfigKey, ConfigValue, ValueType, Category, Description)
    VALUES ('Upload.DefaultAllowedMimeTypes', N'application/pdf,image/png,image/jpeg,text/plain,application/vnd.openxmlformats-officedocument.wordprocessingml.document,application/json', 'Csv', 'Upload', N'Danh sách MIME type mặc định được phép tải lên');

IF NOT EXISTS (SELECT 1 FROM dbo.SYSTEM_CONFIGS WHERE ConfigKey = 'CheckIn.DefaultFrequencyDays')
    INSERT INTO dbo.SYSTEM_CONFIGS (ConfigKey, ConfigValue, ValueType, Category, Description)
    VALUES ('CheckIn.DefaultFrequencyDays', N'30', 'Int', 'CheckIn', N'Số ngày check-in hoạt động mặc định');

IF NOT EXISTS (SELECT 1 FROM dbo.SYSTEM_CONFIGS WHERE ConfigKey = 'CheckIn.DefaultGracePeriodDays')
    INSERT INTO dbo.SYSTEM_CONFIGS (ConfigKey, ConfigValue, ValueType, Category, Description)
    VALUES ('CheckIn.DefaultGracePeriodDays', N'14', 'Int', 'CheckIn', N'Số ngày ân hạn mặc định sau khi quá hạn check-in');

IF NOT EXISTS (SELECT 1 FROM dbo.SYSTEM_CONFIGS WHERE ConfigKey = 'CheckIn.MinFrequencyDays')
    INSERT INTO dbo.SYSTEM_CONFIGS (ConfigKey, ConfigValue, ValueType, Category, Description)
    VALUES ('CheckIn.MinFrequencyDays', N'1', 'Int', 'CheckIn', N'Chu kỳ check-in tối thiểu (ngày)');

IF NOT EXISTS (SELECT 1 FROM dbo.SYSTEM_CONFIGS WHERE ConfigKey = 'CheckIn.MaxFrequencyDays')
    INSERT INTO dbo.SYSTEM_CONFIGS (ConfigKey, ConfigValue, ValueType, Category, Description)
    VALUES ('CheckIn.MaxFrequencyDays', N'365', 'Int', 'CheckIn', N'Chu kỳ check-in tối đa (ngày)');

IF NOT EXISTS (SELECT 1 FROM dbo.SYSTEM_CONFIGS WHERE ConfigKey = 'Handover.MaxVaultsDefault')
    INSERT INTO dbo.SYSTEM_CONFIGS (ConfigKey, ConfigValue, ValueType, Category, Description)
    VALUES ('Handover.MaxVaultsDefault', N'1', 'Int', 'Handover', N'Số lượng kho tối đa mặc định khi người dùng chưa có gói');
GO
