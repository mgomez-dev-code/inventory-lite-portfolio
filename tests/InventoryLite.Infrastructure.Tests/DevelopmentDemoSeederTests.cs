using System.Data.Common;
using InventoryLite.Application.Inventory;
using InventoryLite.Domain.Products;
using InventoryLite.Infrastructure.Development;
using InventoryLite.Infrastructure.Persistence;
using InventoryLite.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace InventoryLite.Infrastructure.Tests;

public sealed class DevelopmentDemoSeederTests : IAsyncLifetime
{
    private readonly LocalPostgresDatabase database = NewDatabase();
    private static LocalPostgresDatabase NewDatabase() => new(
        Environment.GetEnvironmentVariable(LocalPostgresDatabase.ConnectionVariable)
        ?? "Host=127.0.0.1;Database=postgres;Username=unused");
    public Task InitializeAsync() => string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(LocalPostgresDatabase.ConnectionVariable))
        ? Task.CompletedTask : database.CreateAsync();
    public Task DisposeAsync() => database.DisposeAsync().AsTask();

    private InventoryDbContext Open(IInterceptor? interceptor = null)
    {
        var options = new DbContextOptionsBuilder<InventoryDbContext>().UseNpgsql(database.ConnectionString);
        if (interceptor is not null) options.AddInterceptors(interceptor);
        return new(options.Options);
    }
    private static async Task<DemoSeedResult> Seed(InventoryDbContext db, string? environment = "Development",
        CancellationToken cancellationToken = default)
    {
        await using var session = new StockPostingSession(db);
        return await new DevelopmentDemoSeeder(db, session, new EfStockMovementRepository(db)).SeedAsync(environment, cancellationToken);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("Test")]
    [InlineData("")]
    [InlineData(null)]
    public async Task Environment_guard_refuses_before_creating_or_opening_database(string? environment)
    {
        var guard = new RejectConnection();
        await using var db = Open(guard);
        Assert.Equal(DemoSeedStatus.RequiresDevelopment, (await Seed(db, environment)).Status);
        Assert.Equal(0, guard.Attempts);
    }

    [LocalPostgresFact]
    public async Task Seed_requires_explicit_migrations_and_does_not_initialize_automatically()
    {
        await using var db = Open();
        Assert.Equal(DemoSeedStatus.DatabaseNotInitialized, (await Seed(db)).Status);
        Assert.Empty(await db.Database.GetAppliedMigrationsAsync());
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public'", connection);
        Assert.Equal(0L, await command.ExecuteScalarAsync());
    }

    [LocalPostgresFact]
    public async Task Missing_database_is_refused_without_being_created()
    {
        await using var missing = NewDatabase(); // Deliberately never call CreateAsync.
        await using var db = missing.Open();
        Assert.Equal(DemoSeedStatus.DatabaseNotInitialized, (await Seed(db)).Status);
        await using var connection = new NpgsqlConnection(missing.ConnectionString);
        var error = await Assert.ThrowsAsync<PostgresException>(() => connection.OpenAsync());
        Assert.Equal("3D000", error.SqlState);
    }

    [LocalPostgresFact]
    public async Task Fresh_demo_has_deterministic_persisted_totals_and_valid_ledger_after_reopen()
    {
        await using (var db = Open())
        {
            await db.Database.MigrateAsync();
            Assert.Equal(new(DemoSeedStatus.Seeded, 9, 14), await Seed(db));
            Assert.Equal(DemoSeedStatus.NotEmpty, (await Seed(db)).Status);
        }
        await using var reopened = Open();
        var snapshot = await new EfInventoryReadRepository(reopened).GetSnapshotAsync();
        Assert.Equal(new InventorySummary(9, 3, 3, 4), snapshot.Summary);
        Assert.Equal(new long[] { 14, 2, 0, 10, 5, 0, 100, 1, 0 }, snapshot.Products.Select(product => product.Quantity));
        Assert.Equal(14, await reopened.StockMovements.CountAsync());
        Assert.Single(await reopened.Database.GetAppliedMigrationsAsync());
        Assert.False(reopened.Database.HasPendingModelChanges());
        await using var otherDatabase = NewDatabase();
        await otherDatabase.CreateAsync();
        await using var other = otherDatabase.Open();
        await other.Database.MigrateAsync();
        await Seed(other);
        Assert.Equal(snapshot.Products, (await new EfInventoryReadRepository(other).GetSnapshotAsync()).Products);
        var movements = new EfStockMovementRepository(reopened);
        var otherMovements = new EfStockMovementRepository(other);
        foreach (var product in snapshot.Products)
            Assert.Equal(await movements.GetHistoryAsync(product.Id), await otherMovements.GetHistoryAsync(product.Id));
    }

    [LocalPostgresFact]
    public async Task Existing_product_is_preserved_and_seeding_is_refused()
    {
        await using var db = Open();
        await db.Database.MigrateAsync();
        var product = Product.Create("Existing", "EXISTING", "Custom", 3, 5).Value!;
        await new EfProductRepository(db).CreateAsync(product);
        Assert.Equal(DemoSeedStatus.NotEmpty, (await Seed(db)).Status);
        var saved = Assert.Single(await db.Products.ToListAsync());
        Assert.Equal(product.Id, saved.Id);
        Assert.Equal("Existing", saved.Name);
        Assert.Empty(await db.StockMovements.ToListAsync());
    }

    [LocalPostgresTheory]
    [InlineData(1, 9)]
    [InlineData(2, 14)]
    public async Task Failure_after_SQL_insert_rolls_back_every_product_and_movement(int failAt, int inserted)
    {
        var failure = new FailAfterSave(failAt);
        await using (var db = Open(failure))
        {
            await db.Database.MigrateAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => Seed(db));
            Assert.Equal(inserted, failure.InsertedAtFailure);
            Assert.Null(db.Database.CurrentTransaction);
            Assert.Empty(db.ChangeTracker.Entries());
        }
        await using var reopened = Open();
        Assert.Empty(await reopened.Products.ToListAsync());
        Assert.Empty(await reopened.StockMovements.ToListAsync());
        Assert.Equal(DemoSeedStatus.Seeded, (await Seed(reopened)).Status);
    }

    [LocalPostgresFact]
    public async Task Competing_seed_commands_cannot_duplicate_the_demo()
    {
        await using (var db = Open()) await db.Database.MigrateAsync();
        var pause = new PauseBeforeSave();
        await using var firstDb = Open(pause);
        await using var secondDb = Open();
        var first = Seed(firstDb);
        Task<DemoSeedResult>? second = null;
        try
        {
            await pause.LockHeld.Task.WaitAsync(TimeSpan.FromSeconds(10));
            second = Seed(secondDb);
            await WaitForBlockedWriter();
        }
        finally
        {
            pause.Release.TrySetResult();
            await first;
            if (second is not null) await second;
        }
        Assert.Equal(DemoSeedStatus.Seeded, (await first).Status);
        Assert.Equal(DemoSeedStatus.NotEmpty, (await second!).Status);
        Assert.Equal(9, await secondDb.Products.CountAsync());
        Assert.Equal(14, await secondDb.StockMovements.CountAsync());
    }

    [LocalPostgresFact]
    public async Task Concurrent_catalog_insert_committed_first_prevents_seeding()
    {
        await using var catalogDb = Open();
        await catalogDb.Database.MigrateAsync();
        await using var transaction = await catalogDb.Database.BeginTransactionAsync();
        catalogDb.Products.Add(Product.Create("Existing", "EXISTING", "Custom", 3, 5).Value!);
        await catalogDb.SaveChangesAsync();
        await using var seedDb = Open();
        var seeding = Seed(seedDb);
        try { await WaitForBlockedWriter(); }
        finally { await transaction.CommitAsync(); await seeding; }
        Assert.Equal(DemoSeedStatus.NotEmpty, (await seeding).Status);
        Assert.Equal("EXISTING", (await seedDb.Products.SingleAsync()).Sku);
        Assert.Empty(await seedDb.StockMovements.ToListAsync());
    }

    [LocalPostgresFact]
    public async Task Catalog_insert_waits_until_the_complete_seed_commits()
    {
        await using (var db = Open()) await db.Database.MigrateAsync();
        var pause = new PauseBeforeSave();
        await using var seedDb = Open(pause);
        await using var catalogDb = Open();
        var seeding = Seed(seedDb);
        Task<InventoryLite.Application.Repositories.ProductInsertResult>? creating = null;
        try
        {
            await pause.LockHeld.Task.WaitAsync(TimeSpan.FromSeconds(10));
            creating = new EfProductRepository(catalogDb).CreateAsync(Product.Create("Extra", "EXTRA", "Custom", 1, 0).Value!);
            await WaitForBlockedWriter();
        }
        finally
        {
            pause.Release.TrySetResult();
            await seeding;
            if (creating is not null) await creating;
        }
        Assert.Equal(DemoSeedStatus.Seeded, (await seeding).Status);
        Assert.Equal(InventoryLite.Application.Repositories.ProductInsertResult.Created, await creating!);
        Assert.Equal(10, await catalogDb.Products.CountAsync());
        Assert.Equal(14, await catalogDb.StockMovements.CountAsync());
    }

    [LocalPostgresFact]
    public async Task Contention_after_product_insertion_returns_busy_and_rolls_back()
    {
        await using (var setup = Open()) await setup.Database.MigrateAsync();
        await using (var db = Open(new RaiseContentionAfterSave()))
        {
            Assert.Equal(DemoSeedStatus.DatabaseBusy, (await Seed(db)).Status);
            Assert.Null(db.Database.CurrentTransaction);
            Assert.Empty(db.ChangeTracker.Entries());
        }
        await using var reopened = Open();
        Assert.Empty(await reopened.Products.ToListAsync());
        Assert.Empty(await reopened.StockMovements.ToListAsync());
    }

    [LocalPostgresTheory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Cancellation_after_SQL_insertion_rolls_back_the_complete_seed(int cancelAt)
    {
        await using (var setup = Open()) await setup.Database.MigrateAsync();
        using var cancellation = new CancellationTokenSource();
        await using (var db = Open(new CancelAfterSave(cancelAt, cancellation)))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Seed(db, cancellationToken: cancellation.Token));
            Assert.Null(db.Database.CurrentTransaction);
            Assert.Empty(db.ChangeTracker.Entries());
        }
        await using var reopened = Open();
        Assert.Empty(await reopened.Products.ToListAsync());
        Assert.Empty(await reopened.StockMovements.ToListAsync());
    }

    private sealed class RaiseContentionAfterSave : SaveChangesInterceptor
    {
        public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData,
            int result, CancellationToken cancellationToken = default)
        {
            await eventData.Context!.Database.ExecuteSqlRawAsync(
                "DO $$ BEGIN RAISE EXCEPTION 'injected contention' USING ERRCODE = '55P03'; END $$", cancellationToken);
            return result;
        }
    }

    private sealed class CancelAfterSave(int cancelAt, CancellationTokenSource cancellation) : SaveChangesInterceptor
    {
        private int calls;
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData,
            int result, CancellationToken cancellationToken = default)
        {
            if (++calls == cancelAt) cancellation.Cancel();
            return ValueTask.FromResult(result);
        }
    }

    private async Task WaitForBlockedWriter()
    {
        await using var observer = new NpgsqlConnection(database.ConnectionString);
        await observer.OpenAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM pg_locks WHERE database = (SELECT oid FROM pg_database WHERE datname = current_database()) AND NOT granted", observer);
        while ((long)(await command.ExecuteScalarAsync(timeout.Token))! == 0) await Task.Yield();
    }

    private sealed class PauseBeforeSave : SaveChangesInterceptor
    {
        public TaskCompletionSource LockHeld { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            LockHeld.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            return result;
        }
    }

    private sealed class FailAfterSave(int failAt) : SaveChangesInterceptor
    {
        private int calls;
        public int InsertedAtFailure { get; private set; }
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            if (++calls == failAt) { InsertedAtFailure = result; throw new InvalidOperationException("Injected seed failure after SQL insertion."); }
            return ValueTask.FromResult(result);
        }
    }

    private sealed class RejectConnection : DbConnectionInterceptor
    {
        public int Attempts { get; private set; }
        public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
        {
            Attempts++;
            throw new InvalidOperationException("The environment guard must run before opening a connection.");
        }
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData,
            InterceptionResult result, CancellationToken cancellationToken = default)
        {
            Attempts++;
            throw new InvalidOperationException("The environment guard must run before opening a connection.");
        }
    }
}
