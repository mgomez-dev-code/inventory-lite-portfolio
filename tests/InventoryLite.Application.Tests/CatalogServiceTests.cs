using InventoryLite.Application.Catalog;
using InventoryLite.Application.Repositories;
using InventoryLite.Domain.Products;
using InventoryLite.Domain.Stock;

namespace InventoryLite.Application.Tests;

public sealed class CatalogServiceTests
{
    private static CreateProductCommand Valid => new(" Pen ", " abc-1 ", " Office ", "1.25", 0, " note ");

    [Fact]
    public async Task Creates_normalized_zero_stock_product_and_forwards_token()
    {
        using var cancellation = new CancellationTokenSource();
        var repository = new FakeRepository();
        var result = await new CatalogService(repository).CreateAsync(Valid, cancellation.Token);
        Assert.Null(result.Failure);
        Assert.Equal("ABC-1", repository.CheckedSku);
        Assert.Equal("Pen", repository.Inserted!.Name);
        Assert.Equal("note", result.Product!.Description);
        Assert.Equal(125, result.Product.UnitPriceCents);
        Assert.Equal(0, result.Product.Quantity);
        Assert.Equal(StockStatus.OutOfStock, result.Product.Status);
        Assert.Equal(cancellation.Token, repository.Token);
    }

    [Theory]
    [InlineData("")]
    [InlineData("-1")]
    [InlineData("1.001")]
    [InlineData("1.000")]
    [InlineData("1e2")]
    [InlineData("1,20")]
    [InlineData("NaN")]
    [InlineData("90071992547409.92")]
    [InlineData("999999999999999999999999999999999999")]
    public async Task Invalid_prices_never_reach_repository(string price)
    {
        var repository = new FakeRepository();
        var result = await new CatalogService(repository).CreateAsync(Valid with { UnitPrice = price });
        Assert.Equal(CatalogFailure.Validation, result.Failure);
        Assert.Contains("unitPrice", result.Errors.Keys);
        Assert.Null(repository.CheckedSku);
        Assert.Null(repository.Inserted);
    }

    [Fact]
    public async Task Required_fields_and_threshold_are_reported_without_persistence()
    {
        var repository = new FakeRepository();
        var result = await new CatalogService(repository).CreateAsync(new(" ", "", null, null, null, null));
        Assert.Equal(CatalogFailure.Validation, result.Failure);
        Assert.Equal(5, result.Errors.Count);
        Assert.Null(repository.Inserted);
        result = await new CatalogService(repository).CreateAsync(Valid with { LowStockThreshold = -1 });
        Assert.Contains("lowStockThreshold", result.Errors.Keys);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Both_duplicate_precheck_and_database_race_return_conflict(bool alreadyExists)
    {
        var repository = new FakeRepository { Exists = alreadyExists, InsertResult = ProductInsertResult.DuplicateSku };
        var result = await new CatalogService(repository).CreateAsync(Valid);
        Assert.Equal(CatalogFailure.DuplicateSku, result.Failure);
        Assert.Contains("sku", result.Errors.Keys);
        Assert.Equal(!alreadyExists, repository.Inserted is not null);
    }

    [Fact]
    public async Task Busy_insert_returns_unavailable()
    {
        var result = await new CatalogService(new FakeRepository { InsertResult = ProductInsertResult.Unavailable }).CreateAsync(Valid);
        Assert.Equal(CatalogFailure.Unavailable, result.Failure);
        Assert.Null(result.Product);
    }

    [Fact]
    public async Task Unexpected_failure_propagates_to_api_boundary()
        => await Assert.ThrowsAsync<InvalidOperationException>(() => new CatalogService(new FakeRepository { Fail = true }).CreateAsync(Valid));

    private sealed class FakeRepository : IProductRepository
    {
        public Task<Product?> FindAsync(int id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ProductDetails?> GetDetailsAsync(int id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ProductUpdateResult> SaveDetailsAsync(Product product, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public bool Exists { get; init; }
        public bool Fail { get; init; }
        public ProductInsertResult InsertResult { get; init; } = ProductInsertResult.Created;
        public string? CheckedSku { get; private set; }
        public Product? Inserted { get; private set; }
        public CancellationToken Token { get; private set; }
        public Task<bool> SkuExistsAsync(string normalizedSku, CancellationToken cancellationToken = default)
        {
            if (Fail) throw new InvalidOperationException("failure");
            CheckedSku = normalizedSku; Token = cancellationToken;
            return Task.FromResult(Exists);
        }
        public Task<ProductInsertResult> CreateAsync(Product product, CancellationToken cancellationToken = default)
        {
            Inserted = product; Token = cancellationToken;
            return Task.FromResult(InsertResult);
        }
    }
}
