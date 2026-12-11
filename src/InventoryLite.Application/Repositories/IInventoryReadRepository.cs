using InventoryLite.Application.Inventory;

namespace InventoryLite.Application.Repositories;

public interface IInventoryReadRepository
{
    Task<InventorySnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default);
}
