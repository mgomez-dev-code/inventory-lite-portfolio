using InventoryLite.Application.Repositories;
using InventoryLite.Domain.Products;
using InventoryLite.Domain.Stock;
using InventoryLite.Infrastructure.Persistence;
using InventoryLite.Infrastructure.Repositories;
using Npgsql;
using Microsoft.EntityFrameworkCore;

namespace InventoryLite.Infrastructure.Tests;

public sealed class ProductRepositoryTests : PostgresTestBase
{
    private InventoryDbContext Open() => Database.Open();
    private static Product ProductFor(string sku) => Product.Create("Pen", sku, "Office", 1.25m, 0).Value!;

    [LocalPostgresFact]
    public async Task Created_product_survives_reopen_with_zero_stock_and_duplicate_is_rejected()
    {
        await using (var db = Open())
        {
            await db.Database.MigrateAsync();
            var repository = new EfProductRepository(db);
            Assert.False(await repository.SkuExistsAsync("ABC"));
            Assert.Equal(ProductInsertResult.Created, await repository.CreateAsync(ProductFor(" abc ")));
            Assert.True(await repository.SkuExistsAsync("ABC"));
            Assert.Equal(ProductInsertResult.DuplicateSku, await repository.CreateAsync(ProductFor("ABC")));
            Assert.DoesNotContain(db.ChangeTracker.Entries(), e => e.State == EntityState.Added);
        }
        await using var reopened = Open();
        var snapshot = await new EfInventoryReadRepository(reopened).GetSnapshotAsync();
        Assert.Single(snapshot.Products);
        Assert.Equal("abc", snapshot.Products[0].Sku);
        Assert.Equal(0, snapshot.Products[0].Quantity);
        Assert.Empty(await reopened.StockMovements.ToListAsync());
    }

    [LocalPostgresFact]
    public async Task Concurrent_creations_that_pass_both_prechecks_insert_exactly_once()
    {
        await using (var db = Open()) await db.Database.MigrateAsync();
        using var barrier = new Barrier(2);
        async Task<ProductInsertResult> Create(string sku)
        {
            await using var db = Open();
            var repository = new EfProductRepository(db);
            Assert.False(await repository.SkuExistsAsync("RACE"));
            Assert.True(barrier.SignalAndWait(TimeSpan.FromSeconds(10)));
            return await repository.CreateAsync(ProductFor(sku));
        }
        var results = await Task.WhenAll(Task.Run(() => Create("race")), Task.Run(() => Create(" RACE ")));
        Assert.Single(results, value => value == ProductInsertResult.Created);
        Assert.Single(results, value => value == ProductInsertResult.DuplicateSku);
        await using var check = Open();
        Assert.Single(await check.Products.ToListAsync());
    }

    [LocalPostgresFact]
    public async Task Busy_write_returns_unavailable_without_partial_product()
    {
        await using (var setup = Open()) await setup.Database.MigrateAsync();
        await using (var connection = new NpgsqlConnection(Database.ConnectionString))
        {
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            await using var lockCommand = new NpgsqlCommand("LOCK TABLE \"Products\", \"StockMovements\" IN SHARE ROW EXCLUSIVE MODE", connection, transaction);
            await lockCommand.ExecuteNonQueryAsync();
            await using var db = Open();
            Assert.Equal(ProductInsertResult.Unavailable, await new EfProductRepository(db).CreateAsync(ProductFor("busy")));
        }
        await using var reopened = Open();
        Assert.Empty(await reopened.Products.ToListAsync());
    }

    [LocalPostgresFact]
    public async Task Unexpected_constraint_failure_is_not_mislabeled_as_duplicate()
    {
        await using var db = Open();
        await db.Database.MigrateAsync();
        var product = ProductFor("valid");
        db.Entry(product).Property(p => p.Name).CurrentValue = " ";
        await Assert.ThrowsAsync<DbUpdateException>(() => new EfProductRepository(db).CreateAsync(product));
    }

    [LocalPostgresFact]
    public async Task Other_unique_constraint_failures_are_not_mislabeled_as_duplicate_SKU()
    {
        await using var db = Open();
        var original = ProductFor("original");
        await new EfProductRepository(db).CreateAsync(original);
        var id = original.Id;
        db.ChangeTracker.Clear();
        var conflicting = ProductFor("different");
        db.Entry(conflicting).Property(p => p.Id).CurrentValue = id;
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => new EfProductRepository(db).CreateAsync(conflicting));
        Assert.Equal("PK_Products", Assert.IsType<PostgresException>(error.InnerException).ConstraintName);
    }
    [LocalPostgresTheory]
    [InlineData(5, StockStatus.LowStock)]
    [InlineData(2, StockStatus.InStock)]
    public async Task Details_and_edits_preserve_identity_quantity_and_persist_after_reopening(int threshold, StockStatus expected)
    {
        int id;
        await using (var db = Open())
        {
            await db.Database.MigrateAsync();
            var repository = new EfProductRepository(db);
            var product = ProductFor("AbC");
            await repository.CreateAsync(product);
            id = product.Id;
            // Persistence fixture only; stock posting workflows remain Slice 4.
            db.StockMovements.Add(StockMovement.Create(id, MovementType.StockIn, 3, 0, DateTime.UtcNow, "fixture").Value!);
            await db.SaveChangesAsync();
            var original = await repository.GetDetailsAsync(id);
            Assert.Equal(3, original!.Quantity);
            product.UpdateDetails(" Revised ", " tools ", 2.50m, threshold, "new description");
            Assert.Equal(ProductUpdateResult.Updated, await repository.SaveDetailsAsync(product));
        }
        await using var reopened = Open();
        var details = await new EfProductRepository(reopened).GetDetailsAsync(id);
        Assert.Equal(id, details!.Id);
        Assert.Equal("AbC", details.Sku);
        Assert.Equal("Revised", details.Name);
        Assert.Equal("TOOLS", details.CategoryKey);
        Assert.Equal(250, details.UnitPriceCents);
        Assert.Equal(3, details.Quantity);
        Assert.Equal(expected, details.Status);
        Assert.Equal("new description", details.Description);
        var snapshot = await new EfInventoryReadRepository(reopened).GetSnapshotAsync();
        Assert.Equal(expected == StockStatus.LowStock ? 1 : 0, snapshot.Summary.LowStockProducts);
        Assert.Equal(details.Status, snapshot.Products[0].Status);
        Assert.Single(await reopened.StockMovements.ToListAsync());
    }

    [LocalPostgresFact]
    public async Task Missing_details_and_deleted_update_return_not_found()
    {
        await using var db = Open();
        await db.Database.MigrateAsync();
        var repository = new EfProductRepository(db);
        Assert.Null(await repository.GetDetailsAsync(999));
        Assert.Null(await repository.FindAsync(999));
        var product = ProductFor("A");
        await repository.CreateAsync(product);
        await db.Database.ExecuteSqlRawAsync("DELETE FROM \"Products\"");
        product.UpdateDetails("New", "Tools", 0, 0, null);
        Assert.Equal(ProductUpdateResult.NotFound, await repository.SaveDetailsAsync(product));
    }

    [LocalPostgresFact]
    public async Task Busy_edit_rolls_back_and_retains_original_persisted_details()
    {
        int id;
        await using (var setup = Open())
        {
            await setup.Database.MigrateAsync();
            var product = ProductFor("A");
            await new EfProductRepository(setup).CreateAsync(product);
            id = product.Id;
        }
        await using (var writer = Open())
        await using (var connection = new NpgsqlConnection(Database.ConnectionString))
        {
            var repository = new EfProductRepository(writer);
            var product = (await repository.FindAsync(id))!;
            product.UpdateDetails("Unsaved", "Tools", 0, 0, null);
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            await using var lockCommand = new NpgsqlCommand("LOCK TABLE \"Products\", \"StockMovements\" IN SHARE ROW EXCLUSIVE MODE", connection, transaction);
            await lockCommand.ExecuteNonQueryAsync();
            Assert.Equal(ProductUpdateResult.Unavailable, await repository.SaveDetailsAsync(product));
        }
        await using var reopened = Open();
        Assert.Equal("Pen", (await new EfProductRepository(reopened).GetDetailsAsync(id))!.Name);
    }
}
