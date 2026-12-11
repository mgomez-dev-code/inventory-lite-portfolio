using System.Diagnostics;
using System.Net;
using System.Text.Json;
using InventoryLite.Infrastructure.Persistence;
using InventoryLite.Infrastructure.Repositories;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace InventoryLite.Api.Tests;

public sealed class DemoCommandTests : IAsyncLifetime
{
    private readonly LocalPostgresDatabase database = new(
        Environment.GetEnvironmentVariable(LocalPostgresDatabase.ConnectionVariable)
        ?? "Host=127.0.0.1;Database=postgres;Username=unused");
    public Task InitializeAsync() => string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(LocalPostgresDatabase.ConnectionVariable))
        ? Task.CompletedTask : database.CreateAsync();
    public Task DisposeAsync() => database.DisposeAsync().AsTask();

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task Nondevelopment_command_refuses_before_connecting_to_database(string environment)
    {
        // Repeated immediate exits cover queued console-log draining without adding delays.
        // Unreachable loopback port proves the environment guard does not require a live database.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var result = await Run(environment, "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Timeout=1", "--seed-demo");
            Assert.Equal(2, result.Code);
            Assert.Contains("requires the Development environment", result.Output);
        }
    }

    [Fact]
    public async Task Initialization_and_seeding_together_are_refused_before_connecting()
    {
        var result = await Run("Development", "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Timeout=1",
            "--initialize-database", "--seed-demo");
        Assert.Equal(2, result.Code);
        Assert.Contains("separate commands", result.Output);
    }

    [Fact]
    public async Task Test_host_configuration_bootstraps_without_database_access()
    {
        using var host = new Factory("Host=127.0.0.1;Port=1;Database=unused;Username=unused;Timeout=1");
        using var client = host.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/not-an-endpoint")).StatusCode);
    }

    [LocalPostgresFact]
    public async Task Explicit_commands_migrate_seed_and_refuse_repeated_seed()
    {
        Assert.Equal(2, (await Run("Development", database.ConnectionString, "--seed-demo")).Code);
        await using (var uninitialized = database.Open())
            Assert.Empty(await uninitialized.Database.GetAppliedMigrationsAsync());
        Assert.Equal(0, (await Run("Development", database.ConnectionString, "--initialize-database")).Code);
        Assert.Equal(0, (await Run("Development", database.ConnectionString, "--initialize-database")).Code);
        var seeded = await Run("Development", database.ConnectionString, "--seed-demo");
        Assert.Equal(0, seeded.Code);
        Assert.Contains("9 products and 14 movements", seeded.Output);
        Assert.Equal(2, (await Run("Development", database.ConnectionString, "--seed-demo")).Code);
        Assert.Equal(2, (await Run("Production", database.ConnectionString, "--seed-demo")).Code);
        await using var db = database.Open();
        var snapshot = await new EfInventoryReadRepository(db).GetSnapshotAsync();
        Assert.Equal(9, snapshot.Summary.TotalProducts);
        Assert.Equal(3, snapshot.Summary.LowStockProducts);
        Assert.Equal(3, snapshot.Summary.OutOfStockProducts);
        Assert.Equal(4, snapshot.Summary.DistinctCategories);
        Assert.Equal(14, await db.StockMovements.CountAsync());
    }

    [LocalPostgresFact]
    public async Task Missing_database_seed_is_refused_without_implicit_initialization()
    {
        await using var missing = new LocalPostgresDatabase(Environment.GetEnvironmentVariable(LocalPostgresDatabase.ConnectionVariable)!);
        Assert.Equal(2, (await Run("Development", missing.ConnectionString, "--seed-demo")).Code);
        await using var connection = new Npgsql.NpgsqlConnection(missing.ConnectionString);
        var error = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => connection.OpenAsync());
        Assert.Equal("3D000", error.SqlState);
    }

    [LocalPostgresFact]
    public async Task Development_startup_does_not_initialize_or_seed_and_demo_survives_host_restart()
    {
        using (var uninitializedHost = new Factory(database.ConnectionString))
        using (var client = uninitializedHost.CreateClient())
        {
            await using var db = database.Open();
            Assert.Empty(await db.Database.GetAppliedMigrationsAsync());
        }
        Assert.Equal(0, (await Run("Development", database.ConnectionString, "--initialize-database")).Code);
        using (var emptyHost = new Factory(database.ConnectionString))
        using (var client = emptyHost.CreateClient())
        {
            using var snapshot = JsonDocument.Parse(await client.GetStringAsync("/api/inventory"));
            Assert.Equal(0, snapshot.RootElement.GetProperty("products").GetArrayLength());
        }
        Assert.Equal(0, (await Run("Development", database.ConnectionString, "--seed-demo")).Code);
        string inventory; string history;
        using (var host = new Factory(database.ConnectionString))
        using (var client = host.CreateClient())
        {
            inventory = await client.GetStringAsync("/api/inventory");
            history = await client.GetStringAsync("/api/products/1/movements");
        }
        using var restarted = new Factory(database.ConnectionString);
        using var reader = restarted.CreateClient();
        Assert.Equal(inventory, await reader.GetStringAsync("/api/inventory"));
        Assert.Equal(history, await reader.GetStringAsync("/api/products/1/movements"));
        using var persisted = JsonDocument.Parse(inventory);
        Assert.Equal(9, persisted.RootElement.GetProperty("products").GetArrayLength());
        Assert.Equal(14, persisted.RootElement.GetProperty("products")[0].GetProperty("quantity").GetInt64());
    }

    [LocalPostgresFact]
    public async Task Locked_seed_exits_two_without_partial_data()
    {
        Assert.Equal(0, (await Run("Development", database.ConnectionString, "--initialize-database")).Code);
        await using var ownerDb = database.Open();
        await using (var owner = new StockPostingSession(ownerDb))
        {
            Assert.True(await owner.BeginAsync());
            var result = await Run("Development", database.ConnectionString, "--seed-demo");
            Assert.Equal(2, result.Code);
            Assert.Contains("could not acquire or complete its transaction", result.Output);
        }
        await using var db = database.Open();
        Assert.Empty(await db.Products.ToListAsync());
        Assert.Empty(await db.StockMovements.ToListAsync());
    }

    [LocalPostgresFact]
    public async Task Unexpected_seed_failure_exits_one_without_partial_data()
    {
        Assert.Equal(0, (await Run("Development", database.ConnectionString, "--initialize-database")).Code);
        await using var db = database.Open();
        // Corrupt only this test's disposable database to exercise the real CLI failure boundary.
        await db.Database.ExecuteSqlRawAsync("DROP TABLE \"StockMovements\"");
        var result = await Run("Development", database.ConnectionString, "--seed-demo");
        Assert.Equal(1, result.Code);
        Assert.Contains("Demo seeding failed", result.Output);
        Assert.Empty(await db.Products.ToListAsync());
    }

    private static async Task<(int Code, string Output)> Run(string environment, string connectionString, params string[] commands)
    {
        var tests = typeof(DemoCommandTests).Assembly.Location;
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            RedirectStandardError = true, WorkingDirectory = AppContext.BaseDirectory
        };
        // Credentials belong only to this child process, never command arguments or persisted settings.
        start.Environment["ConnectionStrings__Inventory"] = connectionString;
        foreach (var argument in new[] { "exec", "--runtimeconfig", Path.ChangeExtension(tests, ".runtimeconfig.json"),
            "--depsfile", Path.ChangeExtension(tests, ".deps.json"), typeof(Program).Assembly.Location,
            "--environment", environment }.Concat(commands)) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            throw;
        }
        return (process.ExitCode, await output + await errors);
    }

    private sealed class Factory(string connectionString) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:Inventory", connectionString);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<InventoryDbContext>>();
                services.AddDbContext<InventoryDbContext>(options => options.UseNpgsql(connectionString));
            });
        }
    }
}
