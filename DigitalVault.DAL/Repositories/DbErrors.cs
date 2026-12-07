using Npgsql;

namespace DigitalVault.DAL.Repositories;

// Phân loại lỗi PostgreSQL theo SQLSTATE để repository quyết định thử lại hay báo trùng
public static class DbErrors
{
    private const string DeadlockDetected = "40P01";
    private const string SerializationFailure = "40001";
    private const string UniqueViolation = "23505";

    // Deadlock hoặc xung đột serializable: giao dịch bị huỷ và an toàn để thử lại
    public static bool IsRetryableConflict(Exception? exception) =>
        Find(exception) is { SqlState: DeadlockDetected or SerializationFailure };

    // Vi phạm ràng buộc duy nhất (trùng email, số điện thoại, số CCCD...)
    public static bool IsUniqueViolation(Exception? exception) =>
        Find(exception) is { SqlState: UniqueViolation };

    // EF thường bọc lỗi gốc trong DbUpdateException nên phải đi xuống các InnerException
    private static PostgresException? Find(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres) return postgres;
        }
        return null;
    }
}
