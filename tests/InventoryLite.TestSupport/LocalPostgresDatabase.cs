using InventoryLite.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace InventoryLite.TestSupport;

/// <summary>Owns one randomly named database on an explicitly configured loopback test server.</summary>
public sealed class LocalPostgresDatabase : IAsyncDisposable
{
    public const string ConnectionVariable = "INVENTORY_TEST_POSTGRES";
    private readonly string adminConnectionString;
    private readonly string databaseName = $"inventory_test_{Guid.NewGuid():N}";
    private bool created;
    public string ConnectionString { get; }

    public LocalPostgresDatabase(string adminConnectionString)
    {
        var connection = new NpgsqlConnectionStringBuilder(adminConnectionString);
        if (connection.Host is not ("localhost" or "127.0.0.1" or "::1")
            || connection.Database != "postgres" || connection.Multiplexing)
            throw new ArgumentException("Tests require a single loopback PostgreSQL host, the postgres maintenance database, and multiplexing disabled.");
        // Never keep pooled sessions open when dropping an owned test database.
        connection.Pooling = false;
        connection.Timeout = 5;
        connection.CommandTimeout = 15;
        this.adminConnectionString = connection.ConnectionString;
        connection.Database = databaseName;
        ConnectionString = connection.ConnectionString;
    }

    public InventoryDbContext Open() => new(new DbContextOptionsBuilder<InventoryDbContext>()
        .UseNpgsql(ConnectionString).Options);

    public async Task CreateAsync()
    {
        if (created) throw new InvalidOperationException("The test database has already been created.");
        await using var connection = new NpgsqlConnection(adminConnectionString);
        await connection.OpenAsync();
        // Identifier consists only of a fixed prefix and a generated GUID, never caller input.
        await using var command = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", connection);
        await command.ExecuteNonQueryAsync();
        created = true;
    }

    public async ValueTask DisposeAsync()
    {
        if (!created) return;
        await using var connection = new NpgsqlConnection(adminConnectionString);
        await connection.OpenAsync();
        // Drop only the database created by this instance; do not force-close other sessions.
        await using var command = new NpgsqlCommand($"DROP DATABASE \"{databaseName}\"", connection);
        await command.ExecuteNonQueryAsync();
        created = false;
    }
}
