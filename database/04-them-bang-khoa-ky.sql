-- Tạo bảng USER_SIGNING_KEYS cho hệ thống khóa ký riêng
CREATE TABLE USER_SIGNING_KEYS (
    KEY_ID INT IDENTITY(1,1) PRIMARY KEY,
    USER_ID INT NOT NULL,
    PUBLIC_KEY_PEM NVARCHAR(MAX) NOT NULL,
    STATUS NVARCHAR(20) NOT NULL DEFAULT 'Active',
    CREATED_AT DATETIME2 NOT NULL DEFAULT GETUTCDATE(),
    REVOKED_AT DATETIME2 NULL,
    
    -- Foreign key constraint
    CONSTRAINT FK_USER_SIGNING_KEYS_USERS FOREIGN KEY (USER_ID) 
        REFERENCES USERS(USER_ID) ON DELETE CASCADE,
    
    -- Check constraint for status
    CONSTRAINT CHK_USER_SIGNING_KEYS_STATUS 
        CHECK (STATUS IN ('Active', 'Revoked')),
    
    -- Unique constraint: chỉ một khóa Active per user
    CONSTRAINT UQ_USER_SIGNING_KEYS_USER_ACTIVE UNIQUE (USER_ID, STATUS)
        WHERE STATUS = 'Active'
);

-- Indexes for performance
CREATE INDEX IX_USER_SIGNING_KEYS_USER_ID 
    ON USER_SIGNING_KEYS(USER_ID);

CREATE INDEX IX_USER_SIGNING_KEYS_STATUS 
    ON USER_SIGNING_KEYS(STATUS);

CREATE INDEX IX_USER_SIGNING_KEYS_CREATED_AT 
    ON USER_SIGNING_KEYS(CREATED_AT);

-- Thêm comment cho bảng
EXEC sp_addextendedproperty 
    @name = N'MS_Description', 
    @value = N'Bảng lưu khóa công khai RSA của người dùng dùng để xác thực chữ ký số',
    @level0type = N'SCHEMA', @level0name = N'dbo',
    @level1type = N'TABLE', @level1name = N'USER_SIGNING_KEYS';

-- Thêm comment cho các cột
EXEC sp_addextendedproperty 
    @name = N'MS_Description', 
    @value = N'ID khóa',
    @level0type = N'SCHEMA', @level0name = N'dbo',
    @level1type = N'TABLE', @level1name = N'USER_SIGNING_KEYS',
    @level2type = N'COLUMN', @level2name = N'KEY_ID';

EXEC sp_addextendedproperty 
    @name = N'MS_Description', 
    @value = N'ID người dùng sở hữu khóa',
    @level0type = N'SCHEMA', @level0name = N'dbo',
    @level1type = N'TABLE', @level1name = N'USER_SIGNING_KEYS',
    @level2type = N'COLUMN', @level2name = N'USER_ID';

EXEC sp_addextendedproperty 
    @name = N'MS_Description', 
    @value = N'Khóa công khai dạng PEM (Privacy-Enhanced Mail)',
    @level0type = N'SCHEMA', @level0name = N'dbo',
    @level1type = N'TABLE', @level1name = N'USER_SIGNING_KEYS',
    @level2type = N'COLUMN', @level2name = N'PUBLIC_KEY_PEM';

EXEC sp_addextendedproperty 
    @name = N'MS_Description', 
    @value = N'Trạng thái khóa: Active (đang dùng), Revoked (đã thu hồi)',
    @level0type = N'SCHEMA', @level0name = N'dbo',
    @level1type = N'TABLE', @level1name = N'USER_SIGNING_KEYS',
    @level2type = N'COLUMN', @level2name = N'STATUS';

EXEC sp_addextendedproperty 
    @name = N'MS_Description', 
    @value = N'Thời gian tạo khóa (UTC)',
    @level0type = N'SCHEMA', @level0name = N'dbo',
    @level1type = N'TABLE', @level1name = N'USER_SIGNING_KEYS',
    @level2type = N'COLUMN', @level2name = N'CREATED_AT';

EXEC sp_addextendedproperty 
    @name = N'MS_Description', 
    @value = N'Thời gian thu hồi khóa (nếu có)',
    @level0type = N'SCHEMA', @level0name = N'dbo',
    @level1type = N'TABLE', @level1name = N'USER_SIGNING_KEYS',
    @level2type = N'COLUMN', @level2name = N'REVOKED_AT';

-- Audit log trigger (tùy chọn - có thể thêm nếu cần)
GO
CREATE TRIGGER TR_USER_SIGNING_KEYS_AUDIT
ON USER_SIGNING_KEYS
AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    
    -- Log khi tạo khóa mới
    IF EXISTS (SELECT * FROM inserted) AND NOT EXISTS (SELECT * FROM deleted)
    BEGIN
        INSERT INTO AUDIT_LOGS (USER_ID, ACTION, ENTITY_TYPE, ENTITY_ID, DETAILS)
        SELECT 
            i.USER_ID,
            'CREATE_SIGNING_KEY',
            'UserSigningKey',
            i.KEY_ID,
            'Created new signing key: ' + CAST(i.KEY_ID AS NVARCHAR(10))
        FROM inserted i;
    END
    
    -- Log khi thu hồi khóa
    IF EXISTS (SELECT * FROM inserted i JOIN deleted d ON i.KEY_ID = d.KEY_ID 
               WHERE i.STATUS = 'Revoked' AND d.STATUS = 'Active')
    BEGIN
        INSERT INTO AUDIT_LOGS (USER_ID, ACTION, ENTITY_TYPE, ENTITY_ID, DETAILS)
        SELECT 
            i.USER_ID,
            'REVOKE_SIGNING_KEY',
            'UserSigningKey',
            i.KEY_ID,
            'Revoked signing key: ' + CAST(i.KEY_ID AS NVARCHAR(10))
        FROM inserted i
        JOIN deleted d ON i.KEY_ID = d.KEY_ID
        WHERE i.STATUS = 'Revoked' AND d.STATUS = 'Active';
    END
    
    -- Log khi update khóa
    IF EXISTS (SELECT * FROM inserted i JOIN deleted d ON i.KEY_ID = d.KEY_ID 
               WHERE i.PUBLIC_KEY_PEM <> d.PUBLIC_KEY_PEM)
    BEGIN
        INSERT INTO AUDIT_LOGS (USER_ID, ACTION, ENTITY_TYPE, ENTITY_ID, DETAILS)
        SELECT 
            i.USER_ID,
            'UPDATE_SIGNING_KEY',
            'UserSigningKey',
            i.KEY_ID,
            'Updated signing key: ' + CAST(i.KEY_ID AS NVARCHAR(10))
        FROM inserted i
        JOIN deleted d ON i.KEY_ID = d.KEY_ID
        WHERE i.PUBLIC_KEY_PEM <> d.PUBLIC_KEY_PEM;
    END
END
GO

-- Thêm comment cho trigger
EXEC sp_addextendedproperty 
    @name = N'MS_Description', 
    @value = N'Trigger ghi audit log cho các thao tác với bảng USER_SIGNING_KEYS',
    @level0type = N'SCHEMA', @level0name = N'dbo',
    @level1type = N'TABLE', @level1name = N'USER_SIGNING_KEYS',
    @level2type = N'TRIGGER', @level2name = N'TR_USER_SIGNING_KEYS_AUDIT';

-- Row Level Security cho PostgreSQL (để tham khảo, SQL Server dùng schema khác)
/*
-- PostgreSQL version:
CREATE TABLE user_signing_keys (
    key_id SERIAL PRIMARY KEY,
    user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    public_key_pem TEXT NOT NULL,
    status VARCHAR(20) NOT NULL DEFAULT 'Active' CHECK (status IN ('Active', 'Revoked')),
    created_at TIMESTAMP WITH TIME ZONE NOT NULL DEFAULT CURRENT_TIMESTAMP,
    revoked_at TIMESTAMP WITH TIME ZONE NULL,
    
    -- Unique constraint for active keys per user
    UNIQUE (user_id, status) WHERE status = 'Active'
);

-- Enable Row Level Security
ALTER TABLE user_signing_keys ENABLE ROW LEVEL SECURITY;

-- Policy: users can only see their own keys
CREATE POLICY user_signing_keys_policy ON user_signing_keys
    FOR ALL USING (user_id = current_user_id());
*/