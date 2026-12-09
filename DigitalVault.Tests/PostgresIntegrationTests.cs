using DigitalVault.BLL.Services;
using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;
using DigitalVault.DAL.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

// Kiểm tra trên PostgreSQL thật. Chạy từ thư mục solution:
//   $env:DV_TEST_PG = "Host=localhost;Port=5433;Username=postgres;Password=...;Database=postgres"
//   dotnet run --project DigitalVault.Tests -- --postgres
// Mỗi lần chạy tạo hai database tạm (dv_test_...) rồi xoá đi, không đụng database nào khác.
static class PostgresIntegrationTests
{
    private const int Parallel = 8;

    public static async Task Run(Action<bool, string> check)
    {
        var adminConnection = Environment.GetEnvironmentVariable("DV_TEST_PG");
        if (string.IsNullOrWhiteSpace(adminConnection))
        {
            Console.WriteLine("PostgreSQL tests unavailable: set DV_TEST_PG to a connection string that can CREATE DATABASE.");
            Environment.ExitCode = 2;
            return;
        }

        var seeded = await CreateDatabase(adminConnection);
        var unseeded = await CreateDatabase(adminConnection);
        var scripted = await CreateDatabase(adminConnection);
        try
        {
            await SchemaAndSeed(check, seeded);
            await DatabaseDefaultsAndTimestamps(check, seeded);
            await DuplicateEmail(check, seeded);
            await ConcurrentConfirmLife(check, seeded);
            await AdminUserSearchIgnoresCase(check, seeded);
            await ConcurrentGatewayResult(check, seeded);
            await ConcurrentFirstRegistrations(check, unseeded);
            await DocumentStoreInPostgres(check, seeded);
            await GeneratedScriptCreatesSchema(check, scripted);
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await DropDatabase(adminConnection, seeded.Name);
            await DropDatabase(adminConnection, unseeded.Name);
            await DropDatabase(adminConnection, scripted.Name);
        }
    }

    private sealed record TempDatabase(string Name, string ConnectionString);

    private static async Task<TempDatabase> CreateDatabase(string adminConnection)
    {
        var name = "dv_test_" + Guid.NewGuid().ToString("N")[..12];
        await using var connection = new NpgsqlConnection(adminConnection);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection);
        await command.ExecuteNonQueryAsync();
        return new(name, new NpgsqlConnectionStringBuilder(adminConnection) { Database = name }.ConnectionString);
    }

    private static async Task DropDatabase(string adminConnection, string name)
    {
        await using var connection = new NpgsqlConnection(adminConnection);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)", connection);
        await command.ExecuteNonQueryAsync();
    }

    private static DigitalVaultDbContext Context(TempDatabase database) =>
        new(new DbContextOptionsBuilder<DigitalVaultDbContext>().UseNpgsql(database.ConnectionString).Options);

    private static async Task<long> Scalar(TempDatabase database, string sql)
    {
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private static User NewUser(string email)
    {
        var now = DateTime.UtcNow;
        var user = new User { FullName = "Test " + email, Email = email, Status = "Active", CreatedAt = now, UpdatedAt = now };
        user.Authentications.Add(new Authentication { PasswordHash = "test-hash", CreatedAt = now, UpdatedAt = now });
        return user;
    }

    private static async Task SchemaAndSeed(Action<bool, string> check, TempDatabase database)
    {
        await using var db = Context(database);
        check(await db.Database.EnsureCreatedAsync(), "postgres creates the schema from the model");
        await DbInitializer.SeedAsync(db, "TestAdminPassword123!");

        var tables = await Scalar(database, "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public'");
        check(tables == db.Model.GetEntityTypes().Count(), "postgres has one table per mapped entity (including join tables)");
        var roles = await Scalar(database, "SELECT count(*) FROM \"ROLES\" WHERE \"RoleName\" IN ('Admin','Owner','Executor','Beneficiary','LegalVerifier')");
        check(roles == 5, "postgres seeds the five system roles");
        check(await Scalar(database, "SELECT count(*) FROM \"USERS\" WHERE \"Email\" = 'admin@DigitalVault.com'") == 1, "postgres seeds the bootstrap admin");
        check(await Scalar(database, "SELECT count(*) FROM \"SUBSCRIPTION_PLANS\" WHERE \"Price\" = 0") == 1, "postgres seeds the free plan");
        check(await Scalar(database, "SELECT count(*) FROM \"ASSET_TYPES\" WHERE \"IsActive\" = true") == 7, "postgres seeds the 7 active asset types");
        check(await Scalar(database, "SELECT count(*) FROM \"SYSTEM_SETTINGS\"") == 5, "postgres seeds the 5 default system settings");
    }

    private static async Task DatabaseDefaultsAndTimestamps(Action<bool, string> check, TempDatabase database)
    {
        check(await Scalar(database, "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'public' AND column_default ILIKE '%sysdatetime%'") == 0,
            "postgres columns carry no SQL Server sysdatetime default");
        check(await Scalar(database, "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'public' AND data_type = 'timestamp without time zone'") == 0,
            "every postgres date column is timestamp with time zone");

        // Không gán Timestamp: EF bỏ cột này nên database phải tự điền bằng giá trị mặc định
        int logId;
        await using (var db = Context(database))
        {
            var log = new AuditLog { Action = "DefaultTimestampCheck", Result = "Success" };
            db.AuditLogs.Add(log);
            await db.SaveChangesAsync();
            logId = (int)log.LogId;
        }
        await using (var db = Context(database))
        {
            var stored = await db.AuditLogs.AsNoTracking().SingleAsync(x => x.LogId == logId);
            check(Math.Abs((DateTime.UtcNow - stored.Timestamp).TotalMinutes) < 2, "database default fills the audit timestamp with the current time");
            check(stored.Timestamp.Kind == DateTimeKind.Utc, "timestamp read back from postgres is UTC");
        }

        // Ghi giờ không rõ kiểu (Unspecified) và giờ địa phương: đều phải lưu thành đúng thời điểm UTC
        var unspecified = DateTime.SpecifyKind(new DateTime(2026, 12, 2, 10, 0, 0), DateTimeKind.Unspecified);
        var local = DateTime.SpecifyKind(new DateTime(2026, 12, 2, 10, 0, 0), DateTimeKind.Utc).ToLocalTime();
        await using (var db = Context(database))
        {
            await new VaultRepository(db).Register(NewUser("unspecified@example.test"), "Owner", default);
            await new VaultRepository(db).Register(NewUser("local@example.test"), "Owner", default);
        }
        await using (var db = Context(database))
        {
            var first = await db.Users.SingleAsync(x => x.Email == "unspecified@example.test");
            var second = await db.Users.SingleAsync(x => x.Email == "local@example.test");
            first.CreatedAt = unspecified;
            second.CreatedAt = local;
            await db.SaveChangesAsync();
        }
        await using (var db = Context(database))
        {
            var first = await db.Users.AsNoTracking().SingleAsync(x => x.Email == "unspecified@example.test");
            var second = await db.Users.AsNoTracking().SingleAsync(x => x.Email == "local@example.test");
            var expected = new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);
            check(first.CreatedAt == expected && first.CreatedAt.Kind == DateTimeKind.Utc, "unspecified DateTime is stored as the same UTC instant");
            check(second.CreatedAt == expected && second.CreatedAt.Kind == DateTimeKind.Utc, "local DateTime is converted to the same UTC instant");
        }
    }

    private static async Task DuplicateEmail(Action<bool, string> check, TempDatabase database)
    {
        await using (var db = Context(database)) await new VaultRepository(db).Register(NewUser("duplicate@example.test"), "Owner", default);
        var duplicate = false;
        try
        {
            await using var db = Context(database);
            await new VaultRepository(db).Register(NewUser("duplicate@example.test"), "Owner", default);
        }
        catch (RepositoryDuplicateException) { duplicate = true; }
        check(duplicate, "postgres unique violation maps to a duplicate resource error");
    }

    private static async Task ConcurrentConfirmLife(Action<bool, string> check, TempDatabase database)
    {
        int ownerId;
        await using (var db = Context(database))
        {
            await new VaultRepository(db).Register(NewUser("life@example.test"), "Owner", default);
            ownerId = (await db.Users.AsNoTracking().SingleAsync(x => x.Email == "life@example.test")).UserId;
        }

        var results = await Task.WhenAll(Enumerable.Range(0, Parallel).Select(async _ =>
        {
            await using var db = Context(database);
            return await new WorkflowRepository(db).ConfirmLife(ownerId, DateTime.UtcNow, default);
        }));
        check(results.Length == Parallel, "concurrent life confirmations all succeed on postgres");
        check(await Scalar(database, $"SELECT count(*) FROM \"PROOF_OF_LIFE\" WHERE \"UserId\" = {ownerId}") == 1, "concurrent life confirmations create exactly one proof-of-life row");
    }

    // SQL Server so khớp chuỗi không phân biệt hoa thường theo collation, PostgreSQL thì có: tìm kiếm phải tự chuẩn hoá
    private static async Task AdminUserSearchIgnoresCase(Action<bool, string> check, TempDatabase database)
    {
        await using var db = Context(database);
        var admin = await db.Users.AsNoTracking().SingleAsync(x => x.Email == "admin@DigitalVault.com");
        var service = new AdminService(new VaultRepository(db));

        var byName = await service.GetUsersAsync(admin.UserId, 1, 20, null, null, default, null, "TEST LIFE@EXAMPLE");
        check(byName.Items.Any(u => u.Email == "life@example.test"), "admin user search matches full names ignoring case");
        var byEmail = await service.GetUsersAsync(admin.UserId, 1, 20, null, null, default, null, "LIFE@EXAMPLE.TEST");
        check(byEmail.Items.Any(u => u.Email == "life@example.test"), "admin user search matches emails ignoring case");
        var none = await service.GetUsersAsync(admin.UserId, 1, 20, null, null, default, null, "no-such-person-xyz");
        check(!none.Items.Any(), "admin user search returns nothing for an unknown keyword");
    }

    private static async Task ConcurrentGatewayResult(Action<bool, string> check, TempDatabase database)
    {
        int userId;
        await using (var db = Context(database))
        {
            await new VaultRepository(db).Register(NewUser("payer@example.test"), "Owner", default);
            userId = (await db.Users.AsNoTracking().SingleAsync(x => x.Email == "payer@example.test")).UserId;
            var now = DateTime.UtcNow;
            var plan = new SubscriptionPlan { PlanName = "Paid", MaxVaults = 3, MaxStorageBytes = 1_000_000, Price = 100000m, DurationDays = 30, IsActive = true, CreatedAt = now };
            var subscription = new UserSubscription { UserId = userId, Plan = plan, StartDate = now.AddMinutes(-1), EndDate = now.AddDays(30), Status = "Pending" };
            db.PaymentTransactions.Add(new PaymentTransaction { UserId = userId, Subscription = subscription, Amount = 100000m, PaymentMethod = "VNPay", TransactionCode = "RACE-1", Status = "Pending", CreatedAt = now });
            await db.SaveChangesAsync();
        }

        // VNPay có thể gọi return và IPN cùng lúc: đúng một lần xử lý, các lần còn lại báo đã xử lý, không lỗi
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            await using var db = Context(database);
            return await new PaymentRepository(db).ApplyGatewayResult("RACE-1", true, default);
        }));
        check(outcomes.Count(alreadyProcessed => !alreadyProcessed) == 1 && outcomes.Count(alreadyProcessed => alreadyProcessed) == 3, "concurrent gateway callbacks are applied exactly once");
        check(await Scalar(database, "SELECT count(*) FROM \"PAYMENT_TRANSACTIONS\" WHERE \"TransactionCode\" = 'RACE-1' AND \"Status\" = 'Success'") == 1, "gateway result leaves the payment as Success");
        check(await Scalar(database, $"SELECT count(*) FROM \"USER_SUBSCRIPTIONS\" WHERE \"UserId\" = {userId} AND \"Status\" = 'Active' AND \"PlanId\" IN (SELECT \"PlanId\" FROM \"SUBSCRIPTION_PLANS\" WHERE \"Price\" > 0)") == 1, "gateway result activates exactly one paid subscription");
    }

    // Tài liệu lưu trong PostgreSQL (Render không giữ được ổ đĩa): cùng hợp đồng với kho tệp, dữ liệu nằm trong bảng STORED_DOCUMENTS
    private static async Task DocumentStoreInPostgres(Action<bool, string> check, TempDatabase database)
    {
        var services = new ServiceCollection();
        services.AddDbContext<DigitalVaultDbContext>(options => options.UseNpgsql(database.ConnectionString));
        await using var provider = services.BuildServiceProvider();
        var store = new DbDocumentStore(provider.GetRequiredService<IServiceScopeFactory>());

        await DocumentStoreContractTests.Run(check, store, "postgres store");

        var id = await store.Write(new byte[] { 9, 8, 7 }, default);
        check(await Scalar(database, $"SELECT count(*) FROM \"STORED_DOCUMENTS\" WHERE \"DocumentId\" = '{id}'") == 1, "postgres store keeps the document in the STORED_DOCUMENTS table");
        var freshStore = new DbDocumentStore(provider.GetRequiredService<IServiceScopeFactory>());
        check((await freshStore.Read(id, default)).SequenceEqual(new byte[] { 9, 8, 7 }), "postgres store documents survive a new store instance (a restart)");
        await store.Delete(id);
    }

    // database/schema.postgres.sql được sinh từ model bằng PostgresSchemaScript.Generate: script đó phải tự tạo đủ bảng
    private static async Task GeneratedScriptCreatesSchema(Action<bool, string> check, TempDatabase database)
    {
        var script = PostgresSchemaScript.Generate();
        check(script.Contains("CREATE TABLE") && !script.Contains("sysdatetime"), "generated postgres script contains tables and no SQL Server defaults");

        await using (var connection = new NpgsqlConnection(database.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(script, connection);
            await command.ExecuteNonQueryAsync();
        }

        await using var db = Context(database);
        var tables = await Scalar(database, "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public'");
        check(tables == db.Model.GetEntityTypes().Count(), "generated postgres script creates one table per mapped entity");
    }

    private static async Task ConcurrentFirstRegistrations(Action<bool, string> check, TempDatabase database)
    {
        await using (var db = Context(database)) await db.Database.EnsureCreatedAsync();
        check(await Scalar(database, "SELECT count(*) FROM \"ROLES\"") == 0, "second database starts without any role");

        var results = await Task.WhenAll(Enumerable.Range(0, Parallel).Select(async index =>
        {
            await using var db = Context(database);
            await new VaultRepository(db).Register(NewUser($"first{index}@example.test"), "Owner", default);
            return true;
        }));
        check(results.Length == Parallel, "simultaneous first registrations all succeed on postgres");
        check(await Scalar(database, "SELECT count(*) FROM \"ROLES\" WHERE \"RoleName\" = 'Owner'") == 1, "simultaneous first registrations create the Owner role once");
        check(await Scalar(database, "SELECT count(*) FROM \"USERS\" WHERE \"Email\" LIKE 'first%@example.test'") == Parallel, "every simultaneous registration is saved");
    }
}
