using InventoryLite.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InventoryLite.Infrastructure.Tests;

public abstract class PostgresTestBase : IAsyncLifetime
{
    protected InventoryLite.TestSupport.LocalPostgresDatabase Database { get; } = new(
        Environment.GetEnvironmentVariable(InventoryLite.TestSupport.LocalPostgresDatabase.ConnectionVariable)
        ?? "Host=127.0.0.1;Database=postgres;Username=unused");

    public async Task InitializeAsync()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(InventoryLite.TestSupport.LocalPostgresDatabase.ConnectionVariable))) return;
        await Database.CreateAsync();
        await using var db = Database.Open();
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync() => Database.DisposeAsync().AsTask();
}
