using System.Globalization;
using System.Text.RegularExpressions;
using InventoryLite.Application.Repositories;
using InventoryLite.Domain.Products;
using InventoryLite.Domain.Stock;

namespace InventoryLite.Application.Catalog;

public sealed class CatalogService(IProductRepository repository)
{
    // Keep integer-cent amounts exactly representable by the JavaScript client.
    private const decimal MaximumPrice = 90071992547409.91m;

    private static (Product? Product, Dictionary<string, string[]> Errors) Validate(CreateProductCommand command)
    {
        var errors = new Dictionary<string, string[]>();
        var validPrice = decimal.TryParse(command.UnitPrice?.Trim(),
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var price);
        if (!validPrice || !Regex.IsMatch(command.UnitPrice?.Trim() ?? "", @"\A[0-9]+(?:\.[0-9]{1,2})?\z", RegexOptions.CultureInvariant)
            || price < 0 || price > MaximumPrice || decimal.Round(price, 2) != price)
            errors["unitPrice"] = ["Enter a non-negative USD price with at most two decimal places, up to 90071992547409.91."];

        var result = Product.Create(command.Name, command.Sku, command.Category,
            validPrice ? price : 0, command.LowStockThreshold ?? 0, command.Description);
        foreach (var error in result.Errors)
        {
            var key = error.StartsWith("Name", StringComparison.Ordinal) ? "name"
                : error.StartsWith("SKU", StringComparison.Ordinal) ? "sku"
                : error.StartsWith("Category", StringComparison.Ordinal) ? "category"
                : error.StartsWith("Price", StringComparison.Ordinal) ? "unitPrice" : "lowStockThreshold";
            errors.TryAdd(key, [error]);
        }
        if (command.LowStockThreshold is null) errors["lowStockThreshold"] = ["Low-stock threshold is required."];
        return (errors.Count == 0 ? result.Value : null, errors);
    }

    public async Task<CatalogResult> CreateAsync(CreateProductCommand command, CancellationToken cancellationToken = default)
    {
        var (product, errors) = Validate(command);
        if (product is null) return new(null, CatalogFailure.Validation, errors);
        if (await repository.SkuExistsAsync(product.NormalizedSku, cancellationToken)) return Duplicate();
        var inserted = await repository.CreateAsync(product, cancellationToken);
        if (inserted == ProductInsertResult.DuplicateSku) return Duplicate();
        if (inserted == ProductInsertResult.Unavailable) return new(null, CatalogFailure.Unavailable, new Dictionary<string, string[]>());
        return new(new(product.Id, product.Name, product.Sku, product.Category, product.CategoryKey,
            product.UnitPriceCents, product.LowStockThreshold, product.Description, 0, StockStatus.OutOfStock), null,
            new Dictionary<string, string[]>());
    }

    public async Task<CatalogResult> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var product = await repository.GetDetailsAsync(id, cancellationToken);
        return product is null ? Missing() : new(product, null, new Dictionary<string, string[]>());
    }

    public async Task<CatalogResult> UpdateAsync(int id, UpdateProductCommand command, CancellationToken cancellationToken = default)
    {
        var product = await repository.FindAsync(id, cancellationToken);
        if (product is null) return Missing();
        var (candidate, errors) = Validate(new(command.Name, product.Sku, command.Category,
            command.UnitPrice, command.LowStockThreshold, command.Description));
        if (candidate is null) return new(null, CatalogFailure.Validation, errors);
        var applied = product.UpdateDetails(candidate.Name, candidate.Category, candidate.UnitPriceCents / 100m,
            candidate.LowStockThreshold, candidate.Description);
        if (!applied.IsSuccess) return new(null, CatalogFailure.Validation,
            new Dictionary<string, string[]> { ["product"] = applied.Errors.ToArray() });
        var saved = await repository.SaveDetailsAsync(product, cancellationToken);
        if (saved == ProductUpdateResult.NotFound) return Missing();
        if (saved == ProductUpdateResult.Unavailable) return new(null, CatalogFailure.Unavailable, new Dictionary<string, string[]>());
        return await GetAsync(id, cancellationToken);
    }

    private static CatalogResult Missing() => new(null, CatalogFailure.NotFound, new Dictionary<string, string[]>());
    private static CatalogResult Duplicate() => new(null, CatalogFailure.DuplicateSku,
        new Dictionary<string, string[]> { ["sku"] = ["A product with this SKU already exists."] });
}
