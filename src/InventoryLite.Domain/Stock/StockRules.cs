namespace InventoryLite.Domain.Stock;

public enum StockStatus { OutOfStock, LowStock, InStock }
public enum MovementType { StockIn = 1, StockOut = 2 }

public static class StockRules
{
    public const long MaximumQuantity = 9007199254740991L;
    public static StockStatus GetStatus(long quantity, int threshold) => quantity == 0
        ? StockStatus.OutOfStock : quantity <= threshold ? StockStatus.LowStock : StockStatus.InStock;

    public static string? ValidateMovement(MovementType type, int quantity, long available)
    {
        if (type is not (MovementType.StockIn or MovementType.StockOut)) return "Invalid movement type.";
        if (quantity <= 0) return "Quantity must be a positive whole number.";
        if (available < 0) return "The available stock balance is invalid.";
        if (type == MovementType.StockIn && available > MaximumQuantity - quantity) return "Receipt exceeds the supported inventory quantity.";
        if (type == MovementType.StockOut && quantity > available) return "Insufficient stock.";
        return null;
    }
}
