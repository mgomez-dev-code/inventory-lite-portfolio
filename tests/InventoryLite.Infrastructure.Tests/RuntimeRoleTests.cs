using InventoryLite.Application.Stock;
using InventoryLite.Domain.Products;
using InventoryLite.Infrastructure.Persistence;
using InventoryLite.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace InventoryLite.Infrastructure.Tests;

// Separate opt-in: ordinary local suites only require CREATEDB. These checks also
// need CREATEROLE and an administrator able to SET ROLE, on a disposable server.
public sealed class LocalRuntimeRoleFactAttribute : FactAttribute
{
    public LocalRuntimeRoleFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("INVENTORY_ROLE_TEST_POSTGRES")))
            Skip = "Set INVENTORY_ROLE_TEST_POSTGRES to a disposable loopback PostgreSQL 18 administrator connection.";
    }
}

public sealed class RuntimeRoleTests
{
    private static string Script(string name)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "InventoryLite.sln")))
            directory = directory.Parent;
        return File.ReadAllText(Path.Combine(directory!.FullName, "scripts", "runtime-role", name + ".sql"));
    }

    private static async Task Execute(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task Denied(NpgsqlConnection connection, string sql)
    {
        // A regression must not persist even when an expected denial stops occurring.
        await Execute(connection, "BEGIN");
        try
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => Execute(connection, sql));
            Assert.Equal("42501", error.SqlState);
        }
        finally { await Execute(connection, "ROLLBACK"); }
    }

    private static async Task WithDatabase(Func<LocalPostgresDatabase, NpgsqlConnection, string, Task> action)
    {
        var setting = Environment.GetEnvironmentVariable("INVENTORY_ROLE_TEST_POSTGRES")!;
        // Reuse the existing single-loopback-host + postgres maintenance DB guard.
        await using var database = new LocalPostgresDatabase(setting);
        await database.CreateAsync();
        var role = "inventory_runtime_test_" + Guid.NewGuid().ToString("N");
        await using var admin = new NpgsqlConnection(database.ConnectionString);
        await admin.OpenAsync();
        Assert.Equal(18, admin.PostgreSqlVersion.Major);
        try
        {
            await using (var db = database.Open()) await db.Database.MigrateAsync();
            await Execute(admin, $"SET inventory_runtime.role_name = '{role}'");
            await action(database, admin, role);
        }
        finally
        {
            await Execute(admin, "ROLLBACK");
            // Only generated test identities and grants in this owned database.
            await Execute(admin, $"DROP OWNED BY \"{role}\"", ignoreMissingRole: true);
            await Execute(admin, $"DROP ROLE IF EXISTS \"{role}\"");
        }
    }

    private static async Task Execute(NpgsqlConnection connection, string sql, bool ignoreMissingRole)
    {
        try { await Execute(connection, sql); }
        catch (PostgresException error) when (ignoreMissingRole && error.SqlState == "42704") { }
    }

    [LocalRuntimeRoleFact]
    public async Task Provisioning_allows_real_repositories_and_denies_unneeded_operations()
    {
        await WithDatabase(async (database, admin, role) =>
        {
            await Execute(admin, Script("audit"));
            await Execute(admin, "SET inventory_runtime.public_acl_reviewed = 'true'");
            await Execute(admin, Script("provision"));
            await Execute(admin, Script("verify")); // NOLOGIN before credential provisioning.
            // Neon administrators are not PostgreSQL superusers. A creating
            // CREATEROLE administrator may hold ADMIN OPTION on this role.
            using var identifiers = new NpgsqlCommandBuilder();
            var administrator = identifiers.QuoteIdentifier(new NpgsqlConnectionStringBuilder(database.ConnectionString).Username!);
            await Execute(admin, $"GRANT \"{role}\" TO {administrator} WITH ADMIN TRUE, INHERIT FALSE, SET FALSE");
            await Execute(admin, Script("verify"));
            // No test passwords: isolated local cluster uses loopback trust authentication.
            await Execute(admin, $"ALTER ROLE \"{role}\" LOGIN");
            await Execute(admin, "SET inventory_runtime.expected_login = 'true'");
            await Execute(admin, Script("verify"));
            var connection = new NpgsqlConnectionStringBuilder(database.ConnectionString)
            { Username = role, Password = null, Pooling = false };
            await using var runtime = new NpgsqlConnection(connection.ConnectionString);
            await runtime.OpenAsync();
            await using (var command = new NpgsqlCommand("SELECT session_user", runtime))
                Assert.Equal(role, await command.ExecuteScalarAsync());
            await using var db = new InventoryDbContext(new DbContextOptionsBuilder<InventoryDbContext>()
                .UseNpgsql(connection.ConnectionString).Options);
            var products = new EfProductRepository(db);
            var product = Product.Create("Runtime pen", "RUNTIME-PEN", "Office", 1.25m, 2).Value!;
            await products.CreateAsync(product); // Includes both SHARE ROW EXCLUSIVE locks.
            Assert.True(product.Id > 0); // Identity INSERT + RETURNING without sequence grants.
            Assert.True(product.UpdateDetails("Edited pen", "Tools", 2.50m, 3, "Updated").IsSuccess);
            await products.SaveDetailsAsync(product);
            Assert.Equal("Edited pen", (await products.GetDetailsAsync(product.Id))!.Name);
            Assert.True(await products.SkuExistsAsync("RUNTIME-PEN"));
            await using var session = new StockPostingSession(db);
            var movements = new EfStockMovementRepository(db);
            var service = new StockMovementService(products, movements, session, TimeProvider.System);
            var incoming = await service.PostAsync(product.Id, new("StockIn", 10, "Received"));
            Assert.Null(incoming.Failure);
            var outgoing = await service.PostAsync(product.Id, new("StockOut", 3, "Sold"));
            Assert.Null(outgoing.Failure);
            Assert.Equal(2, (await movements.GetHistoryAsync(product.Id)).Count);
            Assert.Single((await new EfInventoryReadRepository(db).GetSnapshotAsync()).Products);

            var forbidden = new[]
            {
                "UPDATE public.\"Products\" SET \"Id\" = \"Id\"",
                "UPDATE public.\"Products\" SET \"Sku\" = 'changed'",
                "UPDATE public.\"Products\" SET \"NormalizedSku\" = 'CHANGED'",
                "INSERT INTO public.\"Products\" (\"Id\") VALUES (999)",
                "INSERT INTO public.\"StockMovements\" (\"Id\") VALUES (999)",
                "UPDATE public.\"StockMovements\" SET \"Quantity\" = 5",
                "DELETE FROM public.\"StockMovements\"",
                "DELETE FROM public.\"Products\"",
                "TRUNCATE public.\"StockMovements\"",
                "TRUNCATE public.\"Products\" CASCADE",
                "ALTER TABLE public.\"Products\" ADD COLUMN forbidden text",
                "DROP TABLE public.\"StockMovements\"",
                "CREATE TABLE public.forbidden (id int)",
                "CREATE SCHEMA forbidden",
                "CREATE TEMP TABLE forbidden (id int)",
                "SELECT * FROM public.\"__EFMigrationsHistory\"",
                "UPDATE public.\"__EFMigrationsHistory\" SET \"ProductVersion\" = 'bad'",
                "SELECT nextval(pg_get_serial_sequence('public.\"Products\"', 'Id'))",
                "SELECT setval(pg_get_serial_sequence('public.\"StockMovements\"', 'Id'), 1)",
                $"ALTER ROLE \"{role}\" CREATEDB",
                "SET ROLE pg_read_all_data"
            };
            foreach (var sql in forbidden) await Denied(runtime, sql);
            await Execute(admin, Script("verify"));
        });
    }

    [LocalRuntimeRoleFact]
    public async Task Non_superuser_database_owner_can_provision_and_verify_without_elevating_runtime()
    {
        await WithDatabase(async (database, admin, role) =>
        {
            var manager = "inventory_manager_test_" + Guid.NewGuid().ToString("N");
            using var identifiers = new NpgsqlCommandBuilder();
            var databaseIdentifier = identifiers.QuoteIdentifier(new NpgsqlConnectionStringBuilder(database.ConnectionString).Database!);
            await Execute(admin, $"CREATE ROLE \"{manager}\" LOGIN CREATEROLE");
            try
            {
                await Execute(admin, $"ALTER DATABASE {databaseIdentifier} OWNER TO \"{manager}\"; ALTER SCHEMA public OWNER TO \"{manager}\"; ALTER TABLE public.\"Products\" OWNER TO \"{manager}\"; ALTER TABLE public.\"StockMovements\" OWNER TO \"{manager}\"; ALTER TABLE public.\"__EFMigrationsHistory\" OWNER TO \"{manager}\"");
                var ownerConnection = new NpgsqlConnectionStringBuilder(database.ConnectionString)
                { Username = manager, Password = null, Pooling = false };
                await using var owner = new NpgsqlConnection(ownerConnection.ConnectionString);
                await owner.OpenAsync();
                await Execute(owner, $"SET inventory_runtime.role_name = '{role}'");
                await Execute(owner, Script("audit"));
                await Execute(owner, "SET inventory_runtime.public_acl_reviewed = 'true'");
                await Execute(owner, Script("provision"));
                await Execute(owner, Script("verify"));
            }
            finally
            {
                // Restore only this fixture's known objects before dropping its manager.
                var originalOwner = identifiers.QuoteIdentifier(new NpgsqlConnectionStringBuilder(database.ConnectionString).Username!);
                await Execute(admin, $"ALTER DATABASE {databaseIdentifier} OWNER TO {originalOwner}; ALTER SCHEMA public OWNER TO {originalOwner}; ALTER TABLE public.\"Products\" OWNER TO {originalOwner}; ALTER TABLE public.\"StockMovements\" OWNER TO {originalOwner}; ALTER TABLE public.\"__EFMigrationsHistory\" OWNER TO {originalOwner}; DROP OWNED BY \"{manager}\"; DROP ROLE \"{manager}\"");
            }
        });
    }

    [LocalRuntimeRoleFact]
    public async Task Audit_gate_existing_role_and_unexpected_effective_grants_fail_closed()
    {
        await WithDatabase(async (_, admin, role) =>
        {
            // Dirty pre-existing PUBLIC rights, including separate column ACLs.
            await Execute(admin, "GRANT UPDATE (\"Sku\") ON public.\"Products\" TO PUBLIC; GRANT DELETE ON public.\"StockMovements\" TO PUBLIC; GRANT USAGE ON SEQUENCE public.\"Products_Id_seq\" TO PUBLIC");
            await Execute(admin, Script("audit"));
            await Assert.ThrowsAsync<PostgresException>(() => Execute(admin, Script("provision")));
            await Execute(admin, "ROLLBACK");
            await Execute(admin, "SET inventory_runtime.public_acl_reviewed = 'true'");
            await Execute(admin, Script("provision"));
            await Execute(admin, Script("verify"));
            await Execute(admin, "SET inventory_runtime.public_acl_reviewed = 'true'");
            var duplicate = await Assert.ThrowsAsync<PostgresException>(() => Execute(admin, Script("provision")));
            Assert.Equal("42710", duplicate.SqlState);
            await Execute(admin, "ROLLBACK");
            // Effective privilege verification catches PUBLIC, direct and membership drift.
            foreach (var grant in new[]
            {
                "GRANT UPDATE (\"Sku\") ON public.\"Products\" TO PUBLIC",
                $"GRANT DELETE ON public.\"StockMovements\" TO \"{role}\"",
                $"GRANT pg_read_all_data TO \"{role}\"",
                $"GRANT SELECT ON public.\"Products\" TO \"{role}\" WITH GRANT OPTION",
                "CREATE FUNCTION public.unexpected() RETURNS int LANGUAGE sql AS 'SELECT 1'",
                "GRANT CREATE ON SCHEMA public TO PUBLIC"
            })
            {
                await Execute(admin, "BEGIN");
                await Execute(admin, grant);
                // verify.sql owns its transaction, so test the DO assertion in our rollback scope.
                var verify = Script("verify");
                verify = verify[(verify.IndexOf("DO $verify$", StringComparison.Ordinal))..verify.IndexOf("SELECT 'Runtime", StringComparison.Ordinal)];
                await Assert.ThrowsAsync<PostgresException>(() => Execute(admin, verify));
                await Execute(admin, "ROLLBACK");
            }
            await Execute(admin, Script("verify"));
        });
    }
}
