using InventoryLite.Application.Repositories;

namespace InventoryLite.Application.Inventory;

public sealed class InventoryService(IInventoryReadRepository repository)
{
    public Task<InventorySnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default)
        => repository.GetSnapshotAsync(cancellationToken);
}
