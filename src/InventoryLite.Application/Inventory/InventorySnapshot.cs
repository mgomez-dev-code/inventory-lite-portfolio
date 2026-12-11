using InventoryLite.Domain.Stock;

namespace InventoryLite.Application.Inventory;

public sealed record InventoryProduct(int Id, string Name, string Sku, string Category, string CategoryKey,
    long UnitPriceCents, int LowStockThreshold, long Quantity, StockStatus Status);
public sealed record InventorySummary(int TotalProducts, int LowStockProducts, int OutOfStockProducts, int DistinctCategories);
public sealed record InventorySnapshot(IReadOnlyList<InventoryProduct> Products, InventorySummary Summary);
