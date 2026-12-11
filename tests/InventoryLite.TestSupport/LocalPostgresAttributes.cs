using Xunit;

namespace InventoryLite.TestSupport;

public sealed class LocalPostgresFactAttribute : FactAttribute
{
    public LocalPostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(LocalPostgresDatabase.ConnectionVariable)))
            Skip = "Set INVENTORY_TEST_POSTGRES to a loopback PostgreSQL maintenance connection with CREATEDB permission.";
    }
}

public sealed class LocalPostgresTheoryAttribute : TheoryAttribute
{
    public LocalPostgresTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(LocalPostgresDatabase.ConnectionVariable)))
            Skip = "Set INVENTORY_TEST_POSTGRES to a loopback PostgreSQL maintenance connection with CREATEDB permission.";
    }
}
