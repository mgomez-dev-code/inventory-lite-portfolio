using InventoryLite.Application.Inventory;
using InventoryLite.Application.Repositories;

namespace InventoryLite.Application.Tests;

public sealed class InventoryServiceTests
{
    [Fact]
    public async Task Returns_repository_snapshot_and_forwards_cancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var repository = new StubRepository();
        var result = await new InventoryService(repository).GetSnapshotAsync(cancellation.Token);
        Assert.Same(repository.Snapshot, result);
        Assert.Equal(cancellation.Token, repository.Token);
    }

    [Fact]
    public async Task Does_not_hide_repository_failure()
        => await Assert.ThrowsAsync<InvalidOperationException>(() => new InventoryService(new FailingRepository()).GetSnapshotAsync());

    private sealed class StubRepository : IInventoryReadRepository
    {
        public InventorySnapshot Snapshot { get; } = new([], new(0, 0, 0, 0));
        public CancellationToken Token { get; private set; }
        public Task<InventorySnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default)
        {
            Token = cancellationToken;
            return Task.FromResult(Snapshot);
        }
    }
    private sealed class FailingRepository : IInventoryReadRepository
    {
        public Task<InventorySnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("failure");
    }
}
