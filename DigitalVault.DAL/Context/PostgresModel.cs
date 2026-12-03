using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace DigitalVault.DAL.Context;

// Tuỳ biến model cho PostgreSQL. Entity và DbContext được scaffold từ SQL Server nên không sửa file đó,
// mọi điều chỉnh theo provider nằm ở đây (gọi từ OnModelCreatingPartial).
public partial class DigitalVaultDbContext
{
    // Scaffold ghi mặc định thời gian là (sysdatetime()) của SQL Server, PostgreSQL không có hàm này
    private const string SqlServerNowDefault = "(sysdatetime())";

    private static readonly ValueConverter<DateTime, DateTime> UtcConverter = new(
        value => ToUtcKind(value),
        value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private static readonly ValueConverter<DateTime?, DateTime?> NullableUtcConverter = new(
        value => value.HasValue ? ToUtcKind(value.Value) : value,
        value => value.HasValue ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc) : value);

    // Npgsql chỉ nhận DateTime kiểu Utc cho cột timestamptz: đổi giờ địa phương sang UTC, coi giờ "không rõ kiểu" là UTC
    private static DateTime ToUtcKind(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };

    private void ApplyPostgresConventions(ModelBuilder modelBuilder)
    {
        if (!Database.IsNpgsql()) return;

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entityType.GetProperties())
            {
                if (property.ClrType == typeof(DateTime))
                {
                    property.SetColumnType("timestamp with time zone");
                    property.SetValueConverter(UtcConverter);
                }
                else if (property.ClrType == typeof(DateTime?))
                {
                    property.SetColumnType("timestamp with time zone");
                    property.SetValueConverter(NullableUtcConverter);
                }

                if (property.GetDefaultValueSql() == SqlServerNowDefault)
                {
                    property.SetDefaultValueSql("CURRENT_TIMESTAMP");
                }
            }
        }
    }
}
