namespace InventoryLite.Application;

public enum DemoCapacityResource { Products, StockMovements }

public sealed class DemoCapacityException(DemoCapacityResource resource)
    : Exception("The shared demo has reached its data capacity.")
{
    public DemoCapacityResource Resource { get; } = resource;
}
