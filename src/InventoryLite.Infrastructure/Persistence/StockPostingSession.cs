using System.Data;
using InventoryLite.Application.Stock;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using InventoryLite.Application;
using InventoryLite.Domain.Stock;
using Microsoft.Extensions.Options;

namespace InventoryLite.Infrastructure.Persistence;

public sealed class StockPostingSession(InventoryDbContext db, IOptions<DemoDataLimits>? limits = null) : IStockPostingSession
{
    private IDbContextTransaction? transaction;
    private bool committed;

    public async Task<bool> BeginAsync(CancellationToken cancellationToken = default)
    {
        if (transaction is not null || db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("A posting transaction is already active.");
        committed = false;
        try
        {
            transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'", cancellationToken);
            // Acquire both locks before any product/balance read. All sessions use this order.
            await db.Database.ExecuteSqlRawAsync(
                "LOCK TABLE \"Products\", \"StockMovements\" IN SHARE ROW EXCLUSIVE MODE", cancellationToken);
            return true;
        }
        catch (Exception exception) when (PostgresErrors.IsContention(exception))
        {
            await RollbackAsync();
            return false;
        }
        catch
        {
            await RollbackAsync();
            throw;
        }
    }

    public async Task<bool> CommitAsync(CancellationToken cancellationToken = default)
    {
        if (transaction is null) throw new InvalidOperationException("No posting transaction is active.");
        try
        {
            // BeginAsync holds both writer locks until commit/rollback; persisted counts cannot race API writers.
            var added = db.ChangeTracker.Entries<StockMovement>().Count(entry => entry.State == EntityState.Added);
            if (added > 0 && (long)await db.StockMovements.CountAsync(cancellationToken) + added
                > (limits?.Value ?? new()).MaxStockMovements)
                throw new DemoCapacityException(DemoCapacityResource.StockMovements);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            committed = true;
            return true;
        }
        catch (Exception exception) when (PostgresErrors.IsContention(exception))
        { return false; }
    }

    public async Task RollbackAsync()
    {
        // Unused scoped sessions must not initialize EF during request-scope disposal.
        if (transaction is null) return;
        var active = transaction;
        try
        {
            if (!committed) await active.RollbackAsync(CancellationToken.None);
        }
        finally
        {
            transaction = null;
            try { await active.DisposeAsync(); }
            finally { db.ChangeTracker.Clear(); }
        }
    }

    public async ValueTask DisposeAsync() => await RollbackAsync();
}
