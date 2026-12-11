using InventoryLite.Application.Catalog;
using InventoryLite.Application.Repositories;
using InventoryLite.Domain.Products;
using InventoryLite.Domain.Stock;

namespace InventoryLite.Application.Tests;

public sealed class CatalogEditingTests
{
    private static UpdateProductCommand Valid => new(" New pen ", " tools ", "2.50", 5, " updated ");

    [Fact]
    public async Task Get_returns_details_and_missing_is_explicit()
    {
        var service = new CatalogService(new Fake());
        Assert.Equal("AbC", (await service.GetAsync(7)).Product!.Sku);
        Assert.Equal(CatalogFailure.NotFound, (await service.GetAsync(999)).Failure);
    }

    [Fact]
    public async Task Edit_applies_domain_behavior_preserves_sku_and_returns_recalculated_status()
    {
        using var cancellation = new CancellationTokenSource();
        var repository = new Fake();
        var result = await new CatalogService(repository).UpdateAsync(7, Valid, cancellation.Token);
        Assert.Null(result.Failure);
        Assert.Equal(7, result.Product!.Id);
        Assert.Equal("AbC", result.Product.Sku);
        Assert.Equal("New pen", result.Product.Name);
        Assert.Equal("TOOLS", result.Product.CategoryKey);
        Assert.Equal(250, result.Product.UnitPriceCents);
        Assert.Equal(3, result.Product.Quantity);
        Assert.Equal(StockStatus.LowStock, result.Product.Status);
        Assert.Equal(cancellation.Token, repository.Token);
        Assert.Equal(1, repository.Saves);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("1.001")]
    [InlineData("1.000")]
    [InlineData("90071992547409.92")]
    [InlineData("NaN")]
    public async Task Invalid_price_never_mutates_or_saves(string price)
    {
        var repository = new Fake();
        var result = await new CatalogService(repository).UpdateAsync(7, Valid with { UnitPrice = price });
        Assert.Equal(CatalogFailure.Validation, result.Failure);
        Assert.Equal("Pen", repository.Entity!.Name);
        Assert.Equal(0, repository.Saves);
    }

    [Fact]
    public async Task Missing_and_invalid_edits_do_not_save()
    {
        var repository = new Fake();
        var service = new CatalogService(repository);
        Assert.Equal(CatalogFailure.NotFound, (await service.UpdateAsync(999, Valid)).Failure);
        var invalid = await service.UpdateAsync(7, new(" ", " ", "0", null, null));
        Assert.Equal(CatalogFailure.Validation, invalid.Failure);
        Assert.Equal(3, invalid.Errors.Count);
        Assert.Equal(0, repository.Saves);
    }

    [Theory]
    [InlineData(ProductUpdateResult.NotFound, CatalogFailure.NotFound)]
    [InlineData(ProductUpdateResult.Unavailable, CatalogFailure.Unavailable)]
    public async Task Save_failures_are_typed(ProductUpdateResult saveResult, CatalogFailure failure)
    {
        var result = await new CatalogService(new Fake { SaveResult = saveResult }).UpdateAsync(7, Valid);
        Assert.Equal(failure, result.Failure);
        Assert.Null(result.Product);
    }

    [Fact]
    public async Task Unexpected_save_error_reaches_api_boundary()
        => await Assert.ThrowsAsync<InvalidOperationException>(() => new CatalogService(new Fake { Fail = true }).UpdateAsync(7, Valid));

    private sealed class Fake : IProductRepository
    {
        public Product Entity { get; } = Product.Create("Pen", "AbC", "Office", 1.25m, 0).Value!;
        public int Saves { get; private set; }
        public CancellationToken Token { get; private set; }
        public ProductUpdateResult SaveResult { get; init; } = ProductUpdateResult.Updated;
        public bool Fail { get; init; }
        public Task<Product?> FindAsync(int id, CancellationToken cancellationToken = default)
        { Token = cancellationToken; return Task.FromResult(id == 7 ? Entity : null); }
        public Task<ProductDetails?> GetDetailsAsync(int id, CancellationToken cancellationToken = default)
        {
            Token = cancellationToken;
            return Task.FromResult<ProductDetails?>(id == 7 ? new(7, Entity.Name, Entity.Sku, Entity.Category, Entity.CategoryKey,
                Entity.UnitPriceCents, Entity.LowStockThreshold, Entity.Description, 3, StockRules.GetStatus(3, Entity.LowStockThreshold)) : null);
        }
        public Task<ProductUpdateResult> SaveDetailsAsync(Product product, CancellationToken cancellationToken = default)
        {
            if (Fail) throw new InvalidOperationException("failure");
            Token = cancellationToken; Saves++; return Task.FromResult(SaveResult);
        }
        public Task<bool> SkuExistsAsync(string normalizedSku, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ProductInsertResult> CreateAsync(Product product, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
