using InventoryLite.Application.Stock;
using InventoryLite.Application.Repositories;
using InventoryLite.Domain.Products;
using InventoryLite.Domain.Stock;
using InventoryLite.Infrastructure.Persistence;
using InventoryLite.Infrastructure.Repositories;
using Npgsql;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using InventoryLite.Infrastructure;

namespace InventoryLite.Infrastructure.Tests;

public sealed class StockPostingTests : PostgresTestBase
{
    private static readonly DateTimeOffset Now = new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);
    private InventoryDbContext Open(IInterceptor? interceptor = null)
    {
        var options = new DbContextOptionsBuilder<InventoryDbContext>().UseNpgsql(Database.ConnectionString);
        if (interceptor is not null) options.AddInterceptors(interceptor);
        return new(options.Options);
    }
    private StockMovementService Service(InventoryDbContext db, IStockPostingSession session)
        => new(new EfProductRepository(db), new EfStockMovementRepository(db), session, new FixedTime());
    private async Task<int> Initialize(int quantity = 0)
    {
        await using var db = Open();
        await db.Database.MigrateAsync();
        var product = Product.Create("Pen", "A", "Office", 1.25m, 5).Value!;
        await new EfProductRepository(db).CreateAsync(product);
        if (quantity > 0)
        {
            await using var session = new StockPostingSession(db);
            Assert.Null((await Service(db, session).PostAsync(product.Id, new("StockIn", quantity, "opening"))).Failure);
        }
        return product.Id;
    }

    [LocalPostgresFact]
    public async Task Concurrent_issues_accept_one_record_one_issue_and_leave_four()
    {
        var id = await Initialize(10);
        var results = await Concurrent(id, "StockOut", 6, 2);
        Assert.Single(results, result => result.Failure is null);
        Assert.Single(results, result => result.Failure == StockFailure.InsufficientStock);
        await using var reopened = Open();
        var details = await new EfProductRepository(reopened).GetDetailsAsync(id);
        Assert.Equal(4, details!.Quantity);
        Assert.Equal(1, await reopened.StockMovements.CountAsync(m => m.Type == MovementType.StockOut));
        Assert.Equal(2, await reopened.StockMovements.CountAsync());
    }

    [LocalPostgresFact]
    public async Task Accepted_concurrent_receipts_are_not_lost()
    {
        var id = await Initialize();
        var results = await Concurrent(id, "StockIn", 7, 4);
        Assert.All(results, result => Assert.Null(result.Failure));
        await using var reopened = Open();
        Assert.Equal(28, (await new EfProductRepository(reopened).GetDetailsAsync(id))!.Quantity);
        Assert.Equal(4, await reopened.StockMovements.CountAsync());
    }

    private async Task<PostMovementResult[]> Concurrent(int id, string type, int quantity, int count)
    {
        var pause = new PauseBeforeSave();
        async Task<PostMovementResult> Post(IInterceptor? interceptor = null)
        {
            await using var db = Open(interceptor);
            await using var session = new StockPostingSession(db);
            return await Service(db, session).PostAsync(id, new(type, quantity, null));
        }
        var first = Post(pause);
        var others = Array.Empty<Task<PostMovementResult>>();
        try
        {
            await pause.LockHeld.Task.WaitAsync(TimeSpan.FromSeconds(10));
            others = Enumerable.Range(1, count - 1).Select(_ => Post()).ToArray();
            await using var observer = new NpgsqlConnection(Database.ConnectionString);
            await observer.OpenAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await using var command = new NpgsqlCommand(
                "SELECT count(*) FROM pg_locks WHERE database = (SELECT oid FROM pg_database WHERE datname = current_database()) AND NOT granted AND mode = 'ShareRowExclusiveLock'", observer);
            // Wait for actual server-side contention, not an arbitrary sleep or task-start signal.
            while ((long)(await command.ExecuteScalarAsync(timeout.Token))! < count - 1)
                await Task.Yield();
        }
        finally
        {
            pause.Release.TrySetResult();
            // Always drain requests before the owning test database is disposed.
            await Task.WhenAll(others.Prepend(first));
        }
        return await Task.WhenAll(others.Prepend(first));
    }

    private sealed class PauseBeforeSave : SaveChangesInterceptor
    {
        public TaskCompletionSource LockHeld { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            LockHeld.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            return result;
        }
    }
    [Fact]
    public async Task Unused_scoped_session_disposal_does_not_initialize_EF_or_open_a_connection()
    {
        var services = new ServiceCollection().AddInfrastructure("Host=127.0.0.1;Database=unused;Username=unused");
        var noConnection = new RejectConnection();
        services.AddDbContext<InventoryDbContext>(options => options.AddInterceptors(noConnection));
        await using var provider = services.BuildServiceProvider();
        await using (var scope = provider.CreateAsyncScope())
            _ = scope.ServiceProvider.GetRequiredService<IStockPostingSession>();
        Assert.Equal(0, noConnection.Attempts);
    }

    private sealed class RejectConnection : DbConnectionInterceptor
    {
        public int Attempts { get; private set; }
        public override InterceptionResult ConnectionOpening(System.Data.Common.DbConnection connection,
            ConnectionEventData eventData, InterceptionResult result)
        {
            Attempts++;
            throw new InvalidOperationException("An unused session must not open a connection.");
        }
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(System.Data.Common.DbConnection connection,
            ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            Attempts++;
            throw new InvalidOperationException("An unused session must not open a connection.");
        }
    }
    [LocalPostgresFact]
    public async Task DI_repositories_and_session_share_the_same_scoped_context_and_transaction()
    {
        var id = await Initialize();
        var services = new ServiceCollection().AddInfrastructure(Database.ConnectionString);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var products = scope.ServiceProvider.GetRequiredService<IProductRepository>();
        var movements = scope.ServiceProvider.GetRequiredService<IStockMovementRepository>();
        var session = scope.ServiceProvider.GetRequiredService<IStockPostingSession>();
        Assert.True(await session.BeginAsync());
        var product = await products.FindAsync(id);
        Assert.Same(product, db.ChangeTracker.Entries<Product>().Single().Entity);
        Assert.Equal(0, await movements.GetBalanceAsync(id));
        var movement = StockMovement.Create(id, MovementType.StockIn, 2, 0, Now.UtcDateTime).Value!;
        movements.Append(movement);
        Assert.Same(movement, db.ChangeTracker.Entries<StockMovement>().Single().Entity);
        Assert.True(await session.CommitAsync());
        await session.RollbackAsync();
        await using var reopened = Open();
        Assert.Equal(2, (await new EfProductRepository(reopened).GetDetailsAsync(id))!.Quantity);

    }

    [LocalPostgresFact]
    public async Task Write_lock_exists_before_any_read_and_repository_uses_that_transaction()
    {
        var id = await Initialize(10);
        await using var db = Open();
        await using var session = new StockPostingSession(db);
        Assert.True(await session.BeginAsync());
        Assert.Empty(db.ChangeTracker.Entries());
        Assert.NotNull(db.Database.CurrentTransaction);
        var own = db.Database.CurrentTransaction!.GetDbTransaction();
        Assert.Same(db.Database.GetDbConnection(), own.Connection);
        await using var independent = new NpgsqlConnection(Database.ConnectionString);
        await independent.OpenAsync();
        await using var contender = await independent.BeginTransactionAsync();
        await using var lockCommand = new NpgsqlCommand("LOCK TABLE \"Products\", \"StockMovements\" IN SHARE ROW EXCLUSIVE MODE NOWAIT", independent, contender);
        var error = await Assert.ThrowsAsync<PostgresException>(() => lockCommand.ExecuteNonQueryAsync());
        Assert.Equal("55P03", error.SqlState);
        await contender.RollbackAsync();
        var repository = new EfStockMovementRepository(db);
        Assert.Equal(10, await repository.GetBalanceAsync(id));
        repository.Append(StockMovement.Create(id, MovementType.StockOut, 6, 10, Now.UtcDateTime).Value!);
        Assert.Equal(1, await db.StockMovements.CountAsync()); // staged append does not commit independently
        Assert.True(await session.CommitAsync());
        await session.RollbackAsync();
        await using var check = Open();
        Assert.Equal(4, (await new EfProductRepository(check).GetDetailsAsync(id))!.Quantity);
    }

    [LocalPostgresFact]
    public async Task Contention_returns_unavailable_without_new_movement()
    {
        var id = await Initialize(10);
        await using var independent = new NpgsqlConnection(Database.ConnectionString);
        await independent.OpenAsync();
        await using var lockOwner = await independent.BeginTransactionAsync();
        await using var lockCommand = new NpgsqlCommand("LOCK TABLE \"Products\", \"StockMovements\" IN SHARE ROW EXCLUSIVE MODE", independent, lockOwner);
        await lockCommand.ExecuteNonQueryAsync();
        await using var db = Open(); await using var session = new StockPostingSession(db);
        Assert.Equal(StockFailure.Unavailable, (await Service(db, session).PostAsync(id, new("StockOut", 6, null))).Failure);
        Assert.Empty(db.ChangeTracker.Entries());
        Assert.Equal(1, await db.StockMovements.CountAsync());
    }

    [LocalPostgresFact]
    public async Task Failure_after_insert_rolls_back_and_connection_can_post_again()
    {
        var id = await Initialize();
        var failure = new ThrowAfterSave();
        await using var db = Open(failure);
        await using var session = new StockPostingSession(db);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, session).PostAsync(id, new("StockIn", 20, null)));
        Assert.Null(db.Database.CurrentTransaction);
        Assert.Empty(db.ChangeTracker.Entries());
        await using (var reopened = Open()) Assert.Empty(await reopened.StockMovements.ToListAsync());
        failure.Enabled = false;
        Assert.Null((await Service(db, session).PostAsync(id, new("StockIn", 1, null))).Failure);
    }

    [LocalPostgresFact]
    public async Task History_ties_timestamps_persistence_edits_and_immutability()
    {
        var id = await Initialize();
        await using (var db = Open())
        {
            await using var session = new StockPostingSession(db);
            var service = Service(db, session);
            Assert.Null((await service.PostAsync(id, new("StockIn", 20, " receipt "))).Failure);
            Assert.Null((await service.PostAsync(id, new("StockOut", 6, "issue"))).Failure);
            Assert.Equal(StockFailure.InsufficientStock, (await service.PostAsync(id, new("StockOut", 15, null))).Failure);
        }
        await using var restarted = Open();
        var repository = new EfStockMovementRepository(restarted);
        var before = await repository.GetHistoryAsync(id);
        Assert.Equal(new[] { MovementType.StockOut, MovementType.StockIn }, before.Select(m => m.Type));
        Assert.True(before[0].Id > before[1].Id);
        Assert.All(before, m => { Assert.Equal(Now.UtcDateTime, m.PostedAtUtc); Assert.Equal(DateTimeKind.Utc, m.PostedAtUtc.Kind); });
        Assert.Equal("receipt", before[1].Note);
        var products = new EfProductRepository(restarted);
        var product = (await products.FindAsync(id))!;
        product.UpdateDetails("Renamed", "Tools", 0, 20, "new");
        Assert.Equal(ProductUpdateResult.Updated, await products.SaveDetailsAsync(product));
        Assert.Equal(before, await repository.GetHistoryAsync(id));
        Assert.Equal(14, (await products.GetDetailsAsync(id))!.Quantity);
        var entity = await restarted.StockMovements.FirstAsync();
        restarted.Entry(entity).Property(m => m.Note).CurrentValue = "changed";
        await Assert.ThrowsAsync<InvalidOperationException>(() => restarted.SaveChangesAsync());
        restarted.ChangeTracker.Clear();
        restarted.StockMovements.Remove(await restarted.StockMovements.FirstAsync());
        Assert.Throws<InvalidOperationException>(() => restarted.SaveChanges());
    }

    [LocalPostgresFact]
    public async Task Uncommitted_disposal_and_cancellation_leave_no_posted_movement()
    {
        var id = await Initialize();
        await using (var db = Open())
        {
            await using var session = new StockPostingSession(db);
            Assert.True(await session.BeginAsync());
            new EfStockMovementRepository(db).Append(StockMovement.Create(id, MovementType.StockIn, 2, 0, Now.UtcDateTime).Value!);
            await db.SaveChangesAsync();
        }
        await using var check = Open();
        Assert.Empty(await check.StockMovements.ToListAsync());
        await using var canceled = new StockPostingSession(check);
        using var token = new CancellationTokenSource(); token.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service(check, canceled).PostAsync(id, new("StockIn", 1, null), token.Token));
        Assert.Empty(await check.StockMovements.ToListAsync());
    }

    [LocalPostgresFact]
    public async Task Cancellation_after_SQL_insert_before_commit_rolls_back()
    {
        var id = await Initialize();
        using var cancellation = new CancellationTokenSource();
        await using (var db = Open(new CancelAfterSave(cancellation)))
        {
            await using var session = new StockPostingSession(db);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service(db, session).PostAsync(id, new("StockIn", 20, null), cancellation.Token));
            Assert.Null(db.Database.CurrentTransaction);
        }
        await using var reopened = Open();
        Assert.Empty(await reopened.StockMovements.ToListAsync());
    }
    [LocalPostgresFact]
    public async Task Cancellation_while_waiting_for_lock_cleans_up_and_allows_reuse()
    {
        var id = await Initialize(10);
        await using var ownerDb = Open();
        await using var owner = new StockPostingSession(ownerDb);
        Assert.True(await owner.BeginAsync());
        await using var db = Open();
        await using var session = new StockPostingSession(db);
        using var cancellation = new CancellationTokenSource();
        var posting = Service(db, session).PostAsync(id, new("StockOut", 6, null), cancellation.Token);
        await using var observer = new NpgsqlConnection(Database.ConnectionString);
        await observer.OpenAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM pg_locks WHERE database = (SELECT oid FROM pg_database WHERE datname = current_database()) AND NOT granted", observer);
        try
        {
            while ((long)(await command.ExecuteScalarAsync(timeout.Token))! == 0) await Task.Yield();
        }
        finally
        {
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => posting);
        }
        Assert.Null(db.Database.CurrentTransaction);
        Assert.Empty(db.ChangeTracker.Entries());
        await owner.RollbackAsync();
        Assert.Null((await Service(db, session).PostAsync(id, new("StockOut", 6, null))).Failure);
        Assert.Equal(4, (await new EfProductRepository(db).GetDetailsAsync(id))!.Quantity);
    }

    [LocalPostgresTheory]
    [InlineData("55P03")]
    [InlineData("40P01")]
    public async Task Server_contention_after_SQL_insert_rolls_back_without_replaying(string sqlState)
    {
        var id = await Initialize();
        await using var db = Open(new RaiseServerContention(sqlState));
        await using var session = new StockPostingSession(db);
        Assert.Equal(StockFailure.Unavailable,
            (await Service(db, session).PostAsync(id, new("StockIn", 2, null))).Failure);
        Assert.Null(db.Database.CurrentTransaction);
        Assert.Empty(db.ChangeTracker.Entries());
        await using var reopened = Open();
        Assert.Empty(await reopened.StockMovements.ToListAsync());
    }

    private sealed class RaiseServerContention(string sqlState) : SaveChangesInterceptor
    {
        public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData,
            int result, CancellationToken cancellationToken = default)
        {
            // Inject a real server SQLSTATE after insertion, including the provider's transient wrapper.
            try
            {
                var sql = sqlState == "55P03"
                    ? "DO $$ BEGIN RAISE EXCEPTION 'injected lock contention' USING ERRCODE = '55P03'; END $$"
                    : "DO $$ BEGIN RAISE EXCEPTION 'injected deadlock' USING ERRCODE = '40P01'; END $$";
                await eventData.Context!.Database.ExecuteSqlRawAsync(sql, cancellationToken);
            }
            catch (PostgresException error)
            {
                throw new InvalidOperationException("Injected provider wrapper.", new DbUpdateException("Injected EF wrapper.", error));
            }
            return result;
        }
    }
    private sealed class CancelAfterSave(CancellationTokenSource cancellation) : SaveChangesInterceptor
    {
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        { cancellation.Cancel(); return ValueTask.FromResult(result); }
    }
    private sealed class FixedTime : TimeProvider { public override DateTimeOffset GetUtcNow() => Now; }
    private sealed class ThrowAfterSave : SaveChangesInterceptor
    {
        public bool Enabled { get; set; } = true;
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
            => Enabled ? throw new InvalidOperationException("Injected failure after SQL insert, before commit.") : ValueTask.FromResult(result);
    }
}
