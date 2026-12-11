using InventoryLite.Domain.Products;
using InventoryLite.Application.Catalog;

namespace InventoryLite.Application.Repositories;

public enum ProductInsertResult { Created, DuplicateSku, Unavailable }
public enum ProductUpdateResult { Updated, NotFound, Unavailable }

public interface IProductRepository
{
    Task<bool> SkuExistsAsync(string normalizedSku, CancellationToken cancellationToken = default);
    // Persists creation as one operation; the database resolves uniqueness races.
    Task<ProductInsertResult> CreateAsync(Product product, CancellationToken cancellationToken = default);
    Task<Product?> FindAsync(int id, CancellationToken cancellationToken = default);
    Task<ProductDetails?> GetDetailsAsync(int id, CancellationToken cancellationToken = default);
    Task<ProductUpdateResult> SaveDetailsAsync(Product product, CancellationToken cancellationToken = default);
}
