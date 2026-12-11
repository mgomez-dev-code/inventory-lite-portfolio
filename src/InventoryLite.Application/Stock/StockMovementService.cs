using InventoryLite.Application.Repositories;
using InventoryLite.Domain.Stock;

namespace InventoryLite.Application.Stock;

public sealed class StockMovementService(IProductRepository products, IStockMovementRepository movements,
    IStockPostingSession session, TimeProvider timeProvider)
{
    public async Task<MovementHistoryResult> GetHistoryAsync(int productId, CancellationToken cancellationToken = default)
    {
        if (await products.GetDetailsAsync(productId, cancellationToken) is null) return new(null, StockFailure.NotFound);
        return new(await movements.GetHistoryAsync(productId, cancellationToken), null);
    }

    public async Task<PostMovementResult> PostAsync(int productId, PostMovementCommand command, CancellationToken cancellationToken = default)
    {
        var errors = new Dictionary<string, string[]>();
        if (command.Type is not (nameof(MovementType.StockIn) or nameof(MovementType.StockOut)))
            errors["type"] = ["Choose StockIn or StockOut."];
        if (command.Quantity is null or <= 0) errors["quantity"] = ["Quantity must be a positive whole number."];
        if (errors.Count > 0) return new(null, StockFailure.Validation, errors);
        var type = Enum.Parse<MovementType>(command.Type!);
        var quantity = command.Quantity!.Value;

        // No product or balance reads occur until the write lock is held.
        if (!await session.BeginAsync(cancellationToken)) return Failure(StockFailure.Unavailable);
        try
        {
            var product = await products.FindAsync(productId, cancellationToken);
            if (product is null) return Failure(StockFailure.NotFound);
            var available = await movements.GetBalanceAsync(productId, cancellationToken);
            var created = StockMovement.Create(productId, type, quantity, available,
                timeProvider.GetUtcNow().UtcDateTime, command.Note);
            if (!created.IsSuccess)
            {
                var failure = type == MovementType.StockOut && quantity > available
                    ? StockFailure.InsufficientStock : StockFailure.Validation;
                return new(null, failure, new Dictionary<string, string[]> { ["quantity"] = created.Errors.ToArray() });
            }
            var movement = created.Value!;
            movements.Append(movement);
            if (!await session.CommitAsync(cancellationToken)) return Failure(StockFailure.Unavailable);
            var resulting = type == MovementType.StockIn ? available + quantity : available - quantity;
            return new(new(new(movement.Id, movement.ProductId, movement.Type, movement.Quantity,
                movement.PostedAtUtc, movement.Note), resulting, StockRules.GetStatus(resulting, product.LowStockThreshold)), null,
                new Dictionary<string, string[]>());
        }
        finally
        {
            // No-op after commit; otherwise rolls back, including when cancellation/exception occurs.
            await session.RollbackAsync();
        }
    }

    private static PostMovementResult Failure(StockFailure failure) => new(null, failure, new Dictionary<string, string[]>());
}
