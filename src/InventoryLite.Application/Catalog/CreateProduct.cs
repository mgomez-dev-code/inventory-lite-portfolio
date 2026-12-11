using InventoryLite.Domain.Stock;

namespace InventoryLite.Application.Catalog;

public sealed record CreateProductCommand(string? Name, string? Sku, string? Category,
    string? UnitPrice, int? LowStockThreshold, string? Description);

public sealed record UpdateProductCommand(string? Name, string? Category,
    string? UnitPrice, int? LowStockThreshold, string? Description);

public sealed record ProductDetails(int Id, string Name, string Sku, string Category, string CategoryKey,
    long UnitPriceCents, int LowStockThreshold, string? Description, long Quantity, StockStatus Status);

public enum CatalogFailure { Validation, DuplicateSku, Unavailable, NotFound }

public sealed record CatalogResult(ProductDetails? Product, CatalogFailure? Failure,
    IReadOnlyDictionary<string, string[]> Errors);
