using InventoryLite.Domain.Products;
using InventoryLite.Domain.Stock;

namespace InventoryLite.Domain.Tests;

public sealed class BusinessRulesTests
{
    [Theory]
    [InlineData(0, 5, StockStatus.OutOfStock)]
    [InlineData(3, 5, StockStatus.LowStock)]
    [InlineData(5, 5, StockStatus.LowStock)]
    [InlineData(6, 5, StockStatus.InStock)]
    [InlineData(1, 0, StockStatus.InStock)]
    public void Status_boundaries(long quantity, int threshold, StockStatus expected)
        => Assert.Equal(expected, StockRules.GetStatus(quantity, threshold));

    [Fact]
    public void Product_trims_and_normalizes_without_losing_display_case()
    {
        var product = Product.Create(" Pen ", " ab-1 ", " Office ", 1.25m, 0, " note ").Value!;
        Assert.Equal("Pen", product.Name);
        Assert.Equal("ab-1", product.Sku);
        Assert.Equal("AB-1", product.NormalizedSku);
        Assert.Equal("Office", product.Category);
        Assert.Equal("OFFICE", product.CategoryKey);
        Assert.Equal(125, product.UnitPriceCents);
        Assert.Equal("note", product.Description);
    }

    [Theory]
    [InlineData("", "s", "c", "1", 0)]
    [InlineData("p", " ", "c", "1", 0)]
    [InlineData("p", "s", " ", "1", 0)]
    [InlineData("p", "s", "c", "-1", 0)]
    [InlineData("p", "s", "c", "1.001", 0)]
    [InlineData("p", "s", "c", "1", -1)]
    public void Invalid_product_returns_rules(string name, string sku, string category, string price, int threshold)
    {
        var result = Product.Create(name, sku, category, decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture), threshold);
        Assert.False(result.IsSuccess);
        Assert.Null(result.Value);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void Zero_price_and_threshold_are_valid() => Assert.True(Product.Create("p", "s", "c", 0, 0).IsSuccess);

    [Theory]
    [InlineData(MovementType.StockIn, 0, 0, false)]
    [InlineData(MovementType.StockIn, -1, 0, false)]
    [InlineData(MovementType.StockOut, 15, 14, false)]
    [InlineData(MovementType.StockOut, 14, 14, true)]
    [InlineData(MovementType.StockIn, 20, 0, true)]
    [InlineData((MovementType)99, 1, 0, false)]
    public void Movement_rules(MovementType type, int quantity, long available, bool valid)
        => Assert.Equal(valid, StockMovement.Create(1, type, quantity, available, DateTime.UtcNow).IsSuccess);

    [Fact]
    public void Movement_requires_product_and_utc_time()
    {
        Assert.False(StockMovement.Create(0, MovementType.StockIn, 1, 0, DateTime.UtcNow).IsSuccess);
        Assert.False(StockMovement.Create(1, MovementType.StockIn, 1, 0, DateTime.SpecifyKind(DateTime.Now, DateTimeKind.Unspecified)).IsSuccess);
    }
}
