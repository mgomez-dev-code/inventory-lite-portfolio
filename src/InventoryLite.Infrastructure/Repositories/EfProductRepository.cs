using InventoryLite.Application.Repositories;
using InventoryLite.Application.Catalog;
using InventoryLite.Domain.Products;
using InventoryLite.Domain.Stock;
using InventoryLite.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using InventoryLite.Application;
using Microsoft.Extensions.Options;
using System.Data;

namespace InventoryLite.Infrastructure.Repositories;

public sealed class EfProductRepository(InventoryDbContext db, IOptions<DemoDataLimits>? limits = null) : IProductRepository
{
    public Task<Product?> FindAsync(int id, CancellationToken cancellationToken = default)
        => db.Products.SingleOrDefaultAsync(p => p.Id == id, cancellationToken);

    public async Task<ProductDetails?> GetDetailsAsync(int id, CancellationToken cancellationToken = default)
    {
        var value = await db.Products.AsNoTracking().Where(p => p.Id == id).Select(p => new
        {
            p.Id, p.Name, p.Sku, p.Category, p.CategoryKey, p.UnitPriceCents, p.LowStockThreshold, p.Description,
            Quantity = db.StockMovements.Where(m => m.ProductId == p.Id)
                .Sum(m => (long?)(m.Type == MovementType.StockIn ? m.Quantity : -m.Quantity)) ?? 0L
        }).SingleOrDefaultAsync(cancellationToken);
        return value is null ? null : new(value.Id, value.Name, value.Sku, value.Category, value.CategoryKey,
            value.UnitPriceCents, value.LowStockThreshold, value.Description, value.Quantity,
            StockRules.GetStatus(value.Quantity, value.LowStockThreshold));
    }

    public async Task<ProductUpdateResult> SaveDetailsAsync(Product product, CancellationToken cancellationToken = default)
    {
        // An explicit allowlist prevents replacement of identity/SKU or unrelated persisted state.
        var entry = db.Entry(product);
        if (entry.State == EntityState.Detached) db.Products.Attach(product);
        foreach (var property in new[] { nameof(Product.Name), nameof(Product.Category), nameof(Product.CategoryKey),
            nameof(Product.UnitPriceCents), nameof(Product.LowStockThreshold), nameof(Product.Description) })
            entry.Property(property).IsModified = true;
        try
        {
            await SaveCatalogChangesAsync(cancellationToken);
            return ProductUpdateResult.Updated;
        }
        catch (DbUpdateConcurrencyException)
        {
            entry.State = EntityState.Detached;
            return ProductUpdateResult.NotFound;
        }
        catch (Exception exception) when (PostgresErrors.IsContention(exception))
        {
            entry.State = EntityState.Detached;
            return ProductUpdateResult.Unavailable;
        }
    }

    private async Task SaveCatalogChangesAsync(CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is not null)
        {
            await SaveWithCapacityCheckAsync(cancellationToken);
            return;
        }
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'", cancellationToken);
        await SaveWithCapacityCheckAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task SaveWithCapacityCheckAsync(CancellationToken cancellationToken)
    {
        var added = db.ChangeTracker.Entries<Product>().Count(entry => entry.State == EntityState.Added);
        if (added > 0)
        {
            // Same lock order as stock posting and demo seeding; count after the lock is acquired.
            await db.Database.ExecuteSqlRawAsync(
                "LOCK TABLE \"Products\", \"StockMovements\" IN SHARE ROW EXCLUSIVE MODE", cancellationToken);
            if ((long)await db.Products.CountAsync(cancellationToken) + added > (limits?.Value ?? new()).MaxProducts)
                throw new DemoCapacityException(DemoCapacityResource.Products);
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    public Task<bool> SkuExistsAsync(string normalizedSku, CancellationToken cancellationToken = default)
        => db.Products.AsNoTracking().AnyAsync(p => p.NormalizedSku == normalizedSku, cancellationToken);

    public async Task<ProductInsertResult> CreateAsync(Product product, CancellationToken cancellationToken = default)
    {
        db.Products.Add(product);
        try
        {
            await SaveCatalogChangesAsync(cancellationToken);
            return ProductInsertResult.Created;
        }
        catch (Exception exception) when (PostgresErrors.Find(exception) is { SqlState: "23505", ConstraintName: "IX_Products_NormalizedSku" })
        {
            db.Entry(product).State = EntityState.Detached;
            return ProductInsertResult.DuplicateSku;
        }
        catch (DemoCapacityException)
        {
            db.Entry(product).State = EntityState.Detached;
            throw;
        }
        catch (Exception exception) when (PostgresErrors.IsContention(exception))
        {
            db.Entry(product).State = EntityState.Detached;
            return ProductInsertResult.Unavailable;
        }
    }
}
