using InventoryLite.Application.Inventory;
using InventoryLite.Application.Repositories;
using InventoryLite.Domain.Stock;
using InventoryLite.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace InventoryLite.Infrastructure.Repositories;

public sealed class EfInventoryReadRepository(InventoryDbContext db) : IInventoryReadRepository
{
    public async Task<InventorySnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default)
    {
        // One SQL statement provides a single consistent snapshot; cards use these same rows.
        var projected = await db.Products.AsNoTracking().OrderBy(p => p.Id).Select(p => new
        {
            p.Id, p.Name, p.Sku, p.Category, p.CategoryKey, p.UnitPriceCents, p.LowStockThreshold,
            Quantity = db.StockMovements.Where(m => m.ProductId == p.Id)
                .Sum(m => (long?)(m.Type == MovementType.StockIn ? m.Quantity : -m.Quantity)) ?? 0L
        }).ToListAsync(cancellationToken);
        var rows = projected.Select(p => new InventoryProduct(p.Id, p.Name, p.Sku, p.Category,
            p.CategoryKey, p.UnitPriceCents, p.LowStockThreshold, p.Quantity,
            StockRules.GetStatus(p.Quantity, p.LowStockThreshold))).ToArray();
        return new(rows, new(rows.Length, rows.Count(p => p.Status == StockStatus.LowStock),
            rows.Count(p => p.Status == StockStatus.OutOfStock), rows.Select(p => p.CategoryKey).Distinct().Count()));
    }
}
