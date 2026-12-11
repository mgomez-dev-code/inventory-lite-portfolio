using InventoryLite.Application.Repositories;
using InventoryLite.Application.Stock;
using InventoryLite.Domain.Stock;
using InventoryLite.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace InventoryLite.Infrastructure.Repositories;

public sealed class EfStockMovementRepository(InventoryDbContext db) : IStockMovementRepository
{
    public async Task<long> GetBalanceAsync(int productId, CancellationToken cancellationToken = default)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Balance checks require an active posting transaction.");
        return await db.StockMovements.Where(m => m.ProductId == productId)
            .SumAsync(m => (long?)(m.Type == MovementType.StockIn ? m.Quantity : -m.Quantity), cancellationToken) ?? 0L;
    }

    public async Task<IReadOnlyList<MovementRecord>> GetHistoryAsync(int productId, CancellationToken cancellationToken = default)
        => await db.StockMovements.AsNoTracking().Where(m => m.ProductId == productId)
            .OrderByDescending(m => m.PostedAtUtc).ThenByDescending(m => m.Id)
            .Select(m => new MovementRecord(m.Id, m.ProductId, m.Type, m.Quantity,
                DateTime.SpecifyKind(m.PostedAtUtc, DateTimeKind.Utc), m.Note)).ToListAsync(cancellationToken);

    public void Append(StockMovement movement)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Posting requires an active transaction.");
        db.StockMovements.Add(movement);
    }
}
