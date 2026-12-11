using InventoryLite.Domain.Stock;

namespace InventoryLite.Domain.Tests;

public sealed class MovementBoundaryTests
{
    [Fact]
    public void Receipts_cannot_overflow_the_exact_client_quantity_limit()
    {
        Assert.Null(StockRules.ValidateMovement(MovementType.StockIn, 1, StockRules.MaximumQuantity - 1));
        Assert.NotNull(StockRules.ValidateMovement(MovementType.StockIn, 1, StockRules.MaximumQuantity));
        Assert.NotNull(StockRules.ValidateMovement(MovementType.StockIn, 1, -1));
    }

    [Fact]
    public void Movement_captures_immutable_utc_facts_and_optional_note()
    {
        var timestamp = new DateTime(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);
        var movement = StockMovement.Create(1, MovementType.StockOut, 3, 3, timestamp, " note ").Value!;
        Assert.Equal(timestamp, movement.PostedAtUtc);
        Assert.Equal("note", movement.Note);
        Assert.Equal(3, movement.Quantity);
        Assert.Equal(1, movement.ProductId);
        Assert.Null(StockMovement.Create(1, MovementType.StockIn, 1, 0, timestamp, " ").Value!.Note);
    }
}
