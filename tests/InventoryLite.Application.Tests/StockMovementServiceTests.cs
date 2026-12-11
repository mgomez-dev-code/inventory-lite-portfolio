using InventoryLite.Application.Catalog;
using InventoryLite.Application.Repositories;
using InventoryLite.Application.Stock;
using InventoryLite.Domain.Products;
using InventoryLite.Domain.Stock;

namespace InventoryLite.Application.Tests;

public sealed class StockMovementServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Posting_locks_before_reads_uses_time_provider_and_commits_once()
    {
        var fake = new Dependencies { Balance = 10 };
        var result = await fake.Service.PostAsync(1, new("StockOut", 6, " note "));
        Assert.Null(result.Failure);
        Assert.Equal(new[] { "begin", "product", "balance", "append", "commit", "cleanup" }, fake.Calls);
        Assert.Equal(4, result.Posted!.Quantity);
        Assert.Equal(StockStatus.LowStock, result.Posted.Status);
        Assert.Equal(Now.UtcDateTime, result.Posted.Movement.PostedAtUtc);
        Assert.Equal(DateTimeKind.Utc, result.Posted.Movement.PostedAtUtc.Kind);
        Assert.Equal("note", result.Posted.Movement.Note);
    }

    [Theory]
    [InlineData("StockIn", 0)]
    [InlineData("StockOut", -1)]
    [InlineData("Other", 1)]
    [InlineData(null, 1)]
    [InlineData("StockIn", null)]
    public async Task Invalid_requests_do_not_start_transactions(string? type, int? quantity)
    {
        var fake = new Dependencies();
        Assert.Equal(StockFailure.Validation, (await fake.Service.PostAsync(1, new(type, quantity, null))).Failure);
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public async Task Insufficient_stock_and_missing_products_roll_back_without_appending()
    {
        var fake = new Dependencies { Balance = 14 };
        Assert.Equal(StockFailure.InsufficientStock, (await fake.Service.PostAsync(1, new("StockOut", 15, null))).Failure);
        Assert.Equal(new[] { "begin", "product", "balance", "cleanup" }, fake.Calls);
        fake = new Dependencies { Missing = true };
        Assert.Equal(StockFailure.NotFound, (await fake.Service.PostAsync(1, new("StockIn", 1, null))).Failure);
        Assert.Equal(new[] { "begin", "product", "cleanup" }, fake.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Known_contention_never_reports_success(bool beginFails)
    {
        var fake = new Dependencies { BeginFails = beginFails, CommitFails = !beginFails };
        Assert.Equal(StockFailure.Unavailable, (await fake.Service.PostAsync(1, new("StockIn", 1, null))).Failure);
        Assert.Equal(beginFails ? new[] { "begin" } : new[] { "begin", "product", "balance", "append", "commit", "cleanup" }, fake.Calls);
    }

    [Fact]
    public async Task Unexpected_commit_failure_is_cleaned_up_and_propagated()
    {
        var fake = new Dependencies { ThrowCommit = true };
        await Assert.ThrowsAsync<InvalidOperationException>(() => fake.Service.PostAsync(1, new("StockIn", 1, null)));
        Assert.Equal("cleanup", fake.Calls.Last());
    }

    [Fact]
    public async Task History_distinguishes_missing_from_empty_without_starting_a_write()
    {
        var fake = new Dependencies();
        var result = await fake.Service.GetHistoryAsync(1);
        Assert.Null(result.Failure); Assert.Empty(result.Movements!);
        Assert.DoesNotContain("begin", fake.Calls);
        fake = new Dependencies { Missing = true };
        Assert.Equal(StockFailure.NotFound, (await fake.Service.GetHistoryAsync(1)).Failure);
    }

    private sealed class FixedTime : TimeProvider { public override DateTimeOffset GetUtcNow() => Now; }
    private sealed class Dependencies : IProductRepository, IStockMovementRepository, IStockPostingSession
    {
        public List<string> Calls { get; } = [];
        public long Balance { get; init; }
        public bool Missing { get; init; }
        public bool BeginFails { get; init; }
        public bool CommitFails { get; init; }
        public bool ThrowCommit { get; init; }
        public StockMovementService Service => new(this, this, this, new FixedTime());
        public Task<bool> BeginAsync(CancellationToken cancellationToken = default) { Calls.Add("begin"); return Task.FromResult(!BeginFails); }
        public Task<bool> CommitAsync(CancellationToken cancellationToken = default)
        { Calls.Add("commit"); if (ThrowCommit) throw new InvalidOperationException("failure"); return Task.FromResult(!CommitFails); }
        public Task RollbackAsync() { Calls.Add("cleanup"); return Task.CompletedTask; }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public Task<Product?> FindAsync(int id, CancellationToken cancellationToken = default)
        { Calls.Add("product"); return Task.FromResult(Missing ? null : Product.Create("Pen", "A", "Office", 0, 5).Value); }
        public Task<ProductDetails?> GetDetailsAsync(int id, CancellationToken cancellationToken = default)
            => Task.FromResult<ProductDetails?>(Missing ? null : new(id, "Pen", "A", "Office", "OFFICE", 0, 5, null, Balance, StockRules.GetStatus(Balance, 5)));
        public Task<long> GetBalanceAsync(int productId, CancellationToken cancellationToken = default) { Calls.Add("balance"); return Task.FromResult(Balance); }
        public void Append(StockMovement movement) => Calls.Add("append");
        public Task<IReadOnlyList<MovementRecord>> GetHistoryAsync(int productId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<MovementRecord>>([]);
        public Task<bool> SkuExistsAsync(string sku, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ProductInsertResult> CreateAsync(Product product, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ProductUpdateResult> SaveDetailsAsync(Product product, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
