using InventoryLite.Domain.Common;

namespace InventoryLite.Domain.Stock;

public sealed class StockMovement
{
    private StockMovement() { }
    public int Id { get; private set; }
    public int ProductId { get; private set; }
    public MovementType Type { get; private set; }
    public int Quantity { get; private set; }
    public DateTime PostedAtUtc { get; private set; }
    public string? Note { get; private set; }

    public static RuleResult<StockMovement> Create(int productId, MovementType type, int quantity,
        long available, DateTime postedAtUtc, string? note = null)
    {
        var error = StockRules.ValidateMovement(type, quantity, available);
        if (productId <= 0) return RuleResult<StockMovement>.Failure("An existing product is required.");
        if (error is not null) return RuleResult<StockMovement>.Failure(error);
        if (postedAtUtc.Kind != DateTimeKind.Utc) return RuleResult<StockMovement>.Failure("Posting time must be UTC.");
        return RuleResult<StockMovement>.Success(new StockMovement
        {
            ProductId = productId, Type = type, Quantity = quantity, PostedAtUtc = postedAtUtc,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim()
        });
    }
}
