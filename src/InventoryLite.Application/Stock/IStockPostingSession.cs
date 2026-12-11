namespace InventoryLite.Application.Stock;

// Scoped to the same context as participating repositories; not a general Unit of Work.
public interface IStockPostingSession : IAsyncDisposable
{
    Task<bool> BeginAsync(CancellationToken cancellationToken = default);
    Task<bool> CommitAsync(CancellationToken cancellationToken = default);
    Task RollbackAsync();
}
