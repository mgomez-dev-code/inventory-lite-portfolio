using InventoryLite.Domain.Products;
using InventoryLite.Domain.Stock;
using InventoryLite.Infrastructure.Persistence;
using InventoryLite.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace InventoryLite.Infrastructure.Tests;

public sealed class DatabaseTests : PostgresTestBase
{
    private InventoryDbContext Open() => Database.Open();

    [LocalPostgresFact]
    public async Task Migrations_create_empty_inventory_and_reapply_safely()
    {
        await using var db = Open();
        await db.Database.MigrateAsync();
        await db.Database.MigrateAsync();
        Assert.Single(await db.Database.GetAppliedMigrationsAsync());
        Assert.False(db.Database.HasPendingModelChanges());
        var snapshot = await new EfInventoryReadRepository(db).GetSnapshotAsync();
        Assert.Empty(snapshot.Products);
        Assert.Equal(new(0, 0, 0, 0), snapshot.Summary);
    }

    [LocalPostgresFact]
    public async Task Repository_reads_persisted_balances_statuses_categories_and_stable_order_after_reopen()
    {
        await using (var db = Open())
        {
            var products = new[] { Product.Create("A", "a", "Office", 1.25m, 5).Value!,
                Product.Create("B", "b", "office", 2, 5).Value!, Product.Create("C", "c", "Tools", 0, 0).Value! };
            db.Products.AddRange(products);
            await db.SaveChangesAsync();
            db.StockMovements.AddRange(
                StockMovement.Create(products[0].Id, MovementType.StockIn, 20, 0, DateTime.UtcNow).Value!,
                StockMovement.Create(products[0].Id, MovementType.StockOut, 6, 20, DateTime.UtcNow).Value!,
                StockMovement.Create(products[1].Id, MovementType.StockIn, 5, 0, DateTime.UtcNow).Value!);
            await db.SaveChangesAsync();
        }
        await using var reopened = Open();
        var snapshot = await new EfInventoryReadRepository(reopened).GetSnapshotAsync();
        Assert.Equal(new(3, 1, 1, 2), snapshot.Summary);
        Assert.Equal(new long[] { 14, 5, 0 }, snapshot.Products.Select(p => p.Quantity));
        Assert.Equal(new[] { StockStatus.InStock, StockStatus.LowStock, StockStatus.OutOfStock }, snapshot.Products.Select(p => p.Status));
        Assert.Equal(new[] { "A", "B", "C" }, snapshot.Products.Select(p => p.Name));
    }

    [LocalPostgresTheory]
    [InlineData("UPDATE \"Products\" SET \"Name\" = ' '", "23514")]
    [InlineData("UPDATE \"Products\" SET \"Sku\" = ' x '", "23514")]
    [InlineData("UPDATE \"Products\" SET \"UnitPriceCents\" = -1", "23514")]
    [InlineData("UPDATE \"Products\" SET \"UnitPriceCents\" = '1.5'", "22P02")]
    [InlineData("UPDATE \"Products\" SET \"LowStockThreshold\" = -1", "23514")]
    [InlineData("UPDATE \"Products\" SET \"LowStockThreshold\" = '1.5'", "22P02")]
    [InlineData("INSERT INTO \"Products\" (\"Name\",\"Sku\",\"NormalizedSku\",\"Category\",\"CategoryKey\",\"UnitPriceCents\",\"LowStockThreshold\") SELECT \"Name\",\"Sku\",\"NormalizedSku\",\"Category\",\"CategoryKey\",\"UnitPriceCents\",\"LowStockThreshold\" FROM \"Products\"", "23505")]
    [InlineData("INSERT INTO \"StockMovements\" (\"ProductId\",\"Type\",\"Quantity\",\"PostedAtUtc\") VALUES (999,1,1,'2026-01-01T00:00:00Z')", "23503")]
    [InlineData("INSERT INTO \"StockMovements\" (\"ProductId\",\"Type\",\"Quantity\",\"PostedAtUtc\") VALUES (1,3,1,'2026-01-01T00:00:00Z')", "23514")]
    [InlineData("INSERT INTO \"StockMovements\" (\"ProductId\",\"Type\",\"Quantity\",\"PostedAtUtc\") VALUES (1,1,0,'2026-01-01T00:00:00Z')", "23514")]
    [InlineData("INSERT INTO \"StockMovements\" (\"ProductId\",\"Type\",\"Quantity\",\"PostedAtUtc\") VALUES (1,1,'1.5','2026-01-01T00:00:00Z')", "22P02")]
    public async Task Database_rejects_invalid_data(string sql, string sqlState)
    {
        await using var db = Open();
        db.Products.Add(Product.Create("A", "a", "Office", 0, 0).Value!);
        await db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql));
        Assert.Equal(sqlState, error.SqlState);
        var product = Assert.Single(await db.Products.AsNoTracking().ToListAsync());
        Assert.Equal("A", product.Name);
        Assert.Equal("a", product.Sku);
        Assert.Equal(0, product.UnitPriceCents);
        Assert.Equal(0, product.LowStockThreshold);
        Assert.Empty(await db.StockMovements.ToListAsync());
    }

    [LocalPostgresTheory]
    [InlineData("UPDATE \"Products\" SET \"UnitPriceCents\" = 1.5", "SELECT \"UnitPriceCents\" FROM \"Products\"", "bigint")]
    [InlineData("UPDATE \"Products\" SET \"LowStockThreshold\" = 1.5", "SELECT \"LowStockThreshold\" FROM \"Products\"", "integer")]
    [InlineData("INSERT INTO \"StockMovements\" (\"ProductId\",\"Type\",\"Quantity\",\"PostedAtUtc\") VALUES (1,1,1.5,'2026-01-01T00:00:00Z')", "SELECT \"Quantity\" FROM \"StockMovements\"", "integer")]
    public async Task Fractional_SQL_numeric_literals_are_coerced_to_typed_integers(string write, string read, string expectedType)
    {
        // PostgreSQL rounds numeric expressions when assigning to integer columns. API tests
        // separately require rejection of fractional quantities/thresholds before persistence.
        await using var db = Open();
        db.Products.Add(Product.Create("A", "a", "Office", 0, 0).Value!);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync(write);
        await using var connection = new NpgsqlConnection(Database.ConnectionString);
        await connection.OpenAsync();
        await using var value = new NpgsqlCommand(read, connection);
        Assert.Equal(2L, Convert.ToInt64(await value.ExecuteScalarAsync()));
        await using var type = new NpgsqlCommand($"SELECT pg_typeof(value)::text FROM ({read}) AS converted(value)", connection);
        Assert.Equal(expectedType, await type.ExecuteScalarAsync());
    }

    [LocalPostgresFact]
    public async Task Relationship_restricts_delete_and_history_index_exists()
    {
        await using var db = Open();
        var product = Product.Create("A", "a", "Office", 0, 0).Value!;
        db.Products.Add(product);
        await db.SaveChangesAsync();
        db.StockMovements.Add(StockMovement.Create(product.Id, MovementType.StockIn, 1, 0, DateTime.UtcNow).Value!);
        await db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("DELETE FROM \"Products\""));
        Assert.Equal("23001", error.SqlState);
        Assert.Single(await db.Products.ToListAsync());
        Assert.Single(await db.StockMovements.ToListAsync());
        var entity = db.Model.FindEntityType(typeof(StockMovement))!;
        Assert.Contains(entity.GetIndexes(), i => i.Properties.Select(p => p.Name).SequenceEqual(new[] { "ProductId", "PostedAtUtc", "Id" }));
        await using var connection = new NpgsqlConnection(Database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT indexdef FROM pg_indexes WHERE schemaname = 'public' AND indexname = 'IX_StockMovements_ProductId_PostedAtUtc_Id'", connection);
        var definition = Assert.IsType<string>(await command.ExecuteScalarAsync());
        Assert.Contains("\"ProductId\", \"PostedAtUtc\" DESC, \"Id\" DESC", definition);
    }

    [LocalPostgresFact]
    public async Task Uncommitted_transaction_is_rolled_back_on_dispose()
    {
        await using (var db = Open())
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            db.Products.Add(Product.Create("A", "a", "Office", 0, 0).Value!);
            await db.SaveChangesAsync();
        }
        await using var reopened = Open();
        Assert.Empty(await reopened.Products.ToListAsync());
    }

    [LocalPostgresFact]
    public async Task Independent_databases_preserve_isolation()
    {
        await using var other = new LocalPostgresDatabase(Environment.GetEnvironmentVariable(LocalPostgresDatabase.ConnectionVariable)!);
        await other.CreateAsync();
        await using (var first = Open())
        {
            first.Products.Add(Product.Create("Private", "PRIVATE", "Office", 0, 0).Value!);
            await first.SaveChangesAsync();
        }
        await using var second = other.Open();
        await second.Database.MigrateAsync();
        Assert.Empty(await second.Products.ToListAsync());
        Assert.Empty(await second.StockMovements.ToListAsync());
        await using var reopened = Open();
        Assert.Single(await reopened.Products.ToListAsync());
    }
}
