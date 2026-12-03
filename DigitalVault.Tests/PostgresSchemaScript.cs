using DigitalVault.DAL.Context;
using Microsoft.EntityFrameworkCore;

// Sinh script tạo schema PostgreSQL từ model EF (không cần kết nối database). Dùng cho database/schema.postgres.sql:
//   dotnet run --project DigitalVault.Tests -- --write-postgres-schema database/schema.postgres.sql
internal static class PostgresSchemaScript
{
    public static string Generate()
    {
        using var db = new DigitalVaultDbContext(new DbContextOptionsBuilder<DigitalVaultDbContext>()
            .UseNpgsql("Host=localhost;Database=schema_only;Username=schema;Password=schema").Options);
        return db.Database.GenerateCreateScript();
    }

    public static void Write(string path)
    {
        const string header =
            "-- Schema PostgreSQL của DigitalVault, sinh tự động từ model EF. Không sửa tay.\n" +
            "-- Tái tạo: dotnet run --project DigitalVault.Tests -- --write-postgres-schema database/schema.postgres.sql\n" +
            "-- Ứng dụng tự tạo schema này khi khởi động (EnsureCreated) rồi seed vai trò, gói miễn phí và tài khoản admin.\n" +
            "-- File chỉ để tham khảo hoặc chạy tay trong SQL Editor của Supabase khi cần.\n\n";
        File.WriteAllText(path, header + Generate().Replace("\r\n", "\n"));
        Console.WriteLine("Wrote " + path);
    }
}
