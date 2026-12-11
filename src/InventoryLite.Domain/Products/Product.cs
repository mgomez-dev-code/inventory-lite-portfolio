using InventoryLite.Domain.Common;

namespace InventoryLite.Domain.Products;

public sealed class Product
{
    private Product() { }
    public int Id { get; private set; }
    public string Name { get; private set; } = "";
    public string Sku { get; private set; } = "";
    public string NormalizedSku { get; private set; } = "";
    public string Category { get; private set; } = "";
    public string CategoryKey { get; private set; } = "";
    public long UnitPriceCents { get; private set; }
    public int LowStockThreshold { get; private set; }
    public string? Description { get; private set; }

    public static string NormalizeKey(string text) => text.Trim().ToUpperInvariant();

    public RuleResult<Product> UpdateDetails(string? name, string? category, decimal unitPrice,
        int lowStockThreshold, string? description)
    {
        // Validate before mutation; identity and SKU have no edit path.
        var candidate = Create(name, Sku, category, unitPrice, lowStockThreshold, description);
        if (!candidate.IsSuccess) return candidate;
        var values = candidate.Value!;
        Name = values.Name;
        Category = values.Category;
        CategoryKey = values.CategoryKey;
        UnitPriceCents = values.UnitPriceCents;
        LowStockThreshold = values.LowStockThreshold;
        Description = values.Description;
        return RuleResult<Product>.Success(this);
    }

    public static RuleResult<Product> Create(string? name, string? sku, string? category,
        decimal unitPrice, int lowStockThreshold, string? description = null)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(name)) errors.Add("Name is required.");
        if (string.IsNullOrWhiteSpace(sku)) errors.Add("SKU is required.");
        if (string.IsNullOrWhiteSpace(category)) errors.Add("Category is required.");
        if (unitPrice < 0 || unitPrice > long.MaxValue / 100m || decimal.Round(unitPrice, 2) != unitPrice)
            errors.Add("Price must be non-negative, representable in cents, and have at most two decimal places.");
        if (lowStockThreshold < 0) errors.Add("Low-stock threshold must be non-negative.");
        if (errors.Count > 0) return RuleResult<Product>.Failure(errors.ToArray());
        return RuleResult<Product>.Success(new Product
        {
            Name = name!.Trim(), Sku = sku!.Trim(), NormalizedSku = NormalizeKey(sku),
            Category = category!.Trim(), CategoryKey = NormalizeKey(category),
            UnitPriceCents = (long)(unitPrice * 100), LowStockThreshold = lowStockThreshold,
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim()
        });
    }
}
