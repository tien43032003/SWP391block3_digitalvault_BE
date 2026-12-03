using DigitalVault.DAL.Repositories;
using Microsoft.EntityFrameworkCore;
using Npgsql;

// Kiểm tra bộ phân loại lỗi PostgreSQL (không cần kết nối database)
static class PostgresErrorTests
{
    private static PostgresException Pg(string sqlState) => new("test error", "ERROR", "ERROR", sqlState);

    public static void Run(Action<bool, string> check)
    {
        check(DbErrors.IsRetryableConflict(Pg("40P01")), "postgres deadlock is retryable");
        check(DbErrors.IsRetryableConflict(Pg("40001")), "postgres serialization failure is retryable");
        check(!DbErrors.IsRetryableConflict(Pg("23505")), "postgres unique violation is not retryable");
        check(DbErrors.IsRetryableConflict(new DbUpdateException("save failed", Pg("40P01"))), "deadlock wrapped by DbUpdateException is retryable");
        check(!DbErrors.IsRetryableConflict(new InvalidOperationException("other")), "unrelated exception is not retryable");
        check(!DbErrors.IsRetryableConflict(null), "null is not retryable");

        check(DbErrors.IsUniqueViolation(Pg("23505")), "postgres unique violation is detected");
        check(DbErrors.IsUniqueViolation(new DbUpdateException("save failed", Pg("23505"))), "unique violation wrapped by DbUpdateException is detected");
        check(!DbErrors.IsUniqueViolation(Pg("23503")), "postgres foreign key violation is not a duplicate");
        check(!DbErrors.IsUniqueViolation(new DbUpdateException("save failed", new InvalidOperationException("x"))), "non-postgres inner exception is not a duplicate");
        check(!DbErrors.IsUniqueViolation(null), "null is not a duplicate");
    }
}
