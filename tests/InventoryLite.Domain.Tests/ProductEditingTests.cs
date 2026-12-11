using InventoryLite.Domain.Products;

namespace InventoryLite.Domain.Tests;

public sealed class ProductEditingTests
{
    [Fact]
    public void Valid_edit_preserves_identity_and_sku_and_normalizes_descriptive_values()
    {
        var product = Product.Create("Pen", "AbC", "Office", 1.25m, 5).Value!;
        var id = product.Id;
        var result = product.UpdateDetails(" New name ", " tools ", 0, 0, " description ");
        Assert.True(result.IsSuccess);
        Assert.Same(product, result.Value);
        Assert.Equal(id, product.Id);
        Assert.Equal("AbC", product.Sku);
        Assert.Equal("ABC", product.NormalizedSku);
        Assert.Equal("New name", product.Name);
        Assert.Equal("tools", product.Category);
        Assert.Equal("TOOLS", product.CategoryKey);
        Assert.Equal(0, product.UnitPriceCents);
        Assert.Equal("description", product.Description);
    }

    [Theory]
    [InlineData(" ", "Office", "1", 5)]
    [InlineData("Pen", " ", "1", 5)]
    [InlineData("Pen", "Office", "-1", 5)]
    [InlineData("Pen", "Office", "1.001", 5)]
    [InlineData("Pen", "Office", "1", -1)]
    public void Invalid_edit_leaves_all_values_unchanged(string name, string category, string price, int threshold)
    {
        var product = Product.Create("Pen", "AbC", "Office", 1.25m, 5, "original").Value!;
        var result = product.UpdateDetails(name, category, decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture), threshold, "changed");
        Assert.False(result.IsSuccess);
        Assert.Equal("Pen", product.Name);
        Assert.Equal("Office", product.Category);
        Assert.Equal("OFFICE", product.CategoryKey);
        Assert.Equal(125, product.UnitPriceCents);
        Assert.Equal(5, product.LowStockThreshold);
        Assert.Equal("original", product.Description);
    }

    [Fact]
    public void Optional_description_can_be_cleared()
    {
        var product = Product.Create("Pen", "A", "Office", 0, 0, "old").Value!;
        product.UpdateDetails("Pen", "Office", 0, 0, " ");
        Assert.Null(product.Description);
    }
}
