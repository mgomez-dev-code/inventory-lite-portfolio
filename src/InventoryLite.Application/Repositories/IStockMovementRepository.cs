using InventoryLite.Application.Stock;
using InventoryLite.Domain.Stock;

namespace InventoryLite.Application.Repositories;

public interface IStockMovementRepository
{
    Task<long> GetBalanceAsync(int productId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MovementRecord>> GetHistoryAsync(int productId, CancellationToken cancellationToken = default);
    // Stages an append within the active posting transaction; does not save or commit.
    void Append(StockMovement movement);
}
