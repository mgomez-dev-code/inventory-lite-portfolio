using InventoryLite.Application;
using InventoryLite.Application.Repositories;
using InventoryLite.Application.Stock;
using InventoryLite.Domain.Products;
using InventoryLite.Domain.Stock;
using InventoryLite.Infrastructure.Persistence;
using InventoryLite.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace InventoryLite.Infrastructure.Tests;

public sealed class DemoDataLimitTests : PostgresTestBase
{
    private static IOptions<DemoDataLimits> Limits(int products = 200, int movements = 2000)
        => Options.Create(new DemoDataLimits { MaxProducts = products, MaxStockMovements = movements });
    private static Product ProductFor(string sku) => Product.Create("Pen", sku, "Office", 1, 0).Value!;

    [LocalPostgresFact]
    public async Task Concurrent_creations_share_one_persisted_product_slot()
    {
        using var barrier = new Barrier(4);
        async Task<bool> Create(int index)
        {
            await using var db = Database.Open();
            Assert.True(barrier.SignalAndWait(TimeSpan.FromSeconds(10)));
            try
            {
                Assert.Equal(ProductInsertResult.Created,
                    await new EfProductRepository(db, Limits(products: 1)).CreateAsync(ProductFor("P" + index)));
                return true;
            }
            catch (DemoCapacityException exception)
            { Assert.Equal(DemoCapacityResource.Products, exception.Resource); return false; }
        }
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(index => Task.Run(() => Create(index))));
        Assert.Single(results, accepted => accepted);
        await using var reopened = Database.Open();
        Assert.Equal(1, await reopened.Products.CountAsync());
    }

    [LocalPostgresFact]
    public async Task Product_limit_detaches_rejected_insert_and_still_allows_edits()
    {
        await using var db = Database.Open();
        var repository = new EfProductRepository(db, Limits(products: 1));
        var product = ProductFor("P1");
        Assert.Equal(ProductInsertResult.Created, await repository.CreateAsync(product));
        await Assert.ThrowsAsync<DemoCapacityException>(() => repository.CreateAsync(ProductFor("P2")));
        Assert.DoesNotContain(db.ChangeTracker.Entries<Product>(), entry => entry.State == EntityState.Added);
        Assert.True(product.UpdateDetails("Updated", "Office", 1, 0, null).IsSuccess);
        Assert.Equal(ProductUpdateResult.Updated, await repository.SaveDetailsAsync(product));
        await using var reopened = Database.Open();
        Assert.Equal("Updated", (await reopened.Products.SingleAsync()).Name);
    }

    [LocalPostgresFact]
    public async Task Concurrent_postings_share_one_persisted_movement_slot()
    {
        int id;
        await using (var setup = Database.Open())
        {
            var product = ProductFor("P1");
            await new EfProductRepository(setup).CreateAsync(product);
            id = product.Id;
        }
        using var barrier = new Barrier(4);
        async Task<bool> Post()
        {
            await using var db = Database.Open();
            await using var session = new StockPostingSession(db, Limits(movements: 1));
            var service = new StockMovementService(new EfProductRepository(db), new EfStockMovementRepository(db), session, TimeProvider.System);
            Assert.True(barrier.SignalAndWait(TimeSpan.FromSeconds(10)));
            try { Assert.Null((await service.PostAsync(id, new("StockIn", 1, null))).Failure); return true; }
            catch (DemoCapacityException exception)
            { Assert.Equal(DemoCapacityResource.StockMovements, exception.Resource); return false; }
        }
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(Post)));
        Assert.Single(results, accepted => accepted);
        await using var reopened = Database.Open();
        Assert.Equal(1, await reopened.StockMovements.CountAsync());
        Assert.Equal(1, (await new EfProductRepository(reopened).GetDetailsAsync(id))!.Quantity);
    }

    [LocalPostgresFact]
    public async Task Batch_exceeding_movement_capacity_rolls_back_without_spending_a_slot()
    {
        await using var db = Database.Open();
        var product = ProductFor("P1");
        await new EfProductRepository(db).CreateAsync(product);
        await using var session = new StockPostingSession(db, Limits(movements: 1));
        Assert.True(await session.BeginAsync());
        try
        {
            var repository = new EfStockMovementRepository(db);
            for (var index = 0; index < 2; index++)
                repository.Append(StockMovement.Create(product.Id, MovementType.StockIn, 1, 0, DateTime.UtcNow).Value!);
            await Assert.ThrowsAsync<DemoCapacityException>(() => session.CommitAsync());
        }
        finally { await session.RollbackAsync(); }
        Assert.Equal(0, await db.StockMovements.CountAsync());
        var service = new StockMovementService(new EfProductRepository(db), new EfStockMovementRepository(db), session, TimeProvider.System);
        Assert.Null((await service.PostAsync(product.Id, new("StockIn", 1, null))).Failure);
        Assert.Equal(1, await db.StockMovements.CountAsync());
    }
}
