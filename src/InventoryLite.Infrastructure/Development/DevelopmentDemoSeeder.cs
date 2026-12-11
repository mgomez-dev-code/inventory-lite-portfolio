using InventoryLite.Application.Repositories;
using InventoryLite.Application.Stock;
using InventoryLite.Domain.Products;
using InventoryLite.Domain.Stock;
using InventoryLite.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace InventoryLite.Infrastructure.Development;

public enum DemoSeedStatus { Seeded, RequiresDevelopment, DatabaseNotInitialized, NotEmpty, DatabaseBusy }
public sealed record DemoSeedResult(DemoSeedStatus Status, int Products = 0, int Movements = 0);

// An explicit Infrastructure maintenance command, never called by HTTP or normal startup.
public sealed class DevelopmentDemoSeeder(InventoryDbContext db, IStockPostingSession session, IStockMovementRepository movements)
{
    public async Task<DemoSeedResult> SeedAsync(string? environmentName, CancellationToken cancellationToken = default)
    {
        // Check before even initializing EF or opening a database connection.
        if (!string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase))
            return new(DemoSeedStatus.RequiresDevelopment);
        try
        {
            if ((await db.Database.GetPendingMigrationsAsync(cancellationToken)).Any())
                return new(DemoSeedStatus.DatabaseNotInitialized);
        }
        catch (PostgresException exception) when (exception.SqlState == "3D000")
        {
            // A missing database is an expected refusal, not permission to create it.
            return new(DemoSeedStatus.DatabaseNotInitialized);
        }
        if (!await session.BeginAsync(cancellationToken)) return new(DemoSeedStatus.DatabaseBusy);
        try
        {
            // Check under the writer lock: overlapping seeds or product creation cannot race this guard.
            if (await db.Products.AnyAsync(cancellationToken) || await db.StockMovements.AnyAsync(cancellationToken))
                return new(DemoSeedStatus.NotEmpty);

            var products = Definitions.Select(definition => Product.Create(definition.Name, definition.Sku,
                definition.Category, definition.Price, definition.Threshold, definition.Description).Value
                ?? throw new InvalidOperationException("Invalid development demo product.")).ToArray();
            db.Products.AddRange(products);
            // Obtain generated IDs inside the same transaction; this does not commit.
            await db.SaveChangesAsync(cancellationToken);
            var movementCount = 0;
            for (var index = 0; index < Definitions.Length; index++)
            {
                var definition = Definitions[index];
                long available = 0;
                foreach (var (type, quantity) in new[] { (MovementType.StockIn, definition.Received), (MovementType.StockOut, definition.Issued) })
                {
                    if (quantity == 0) continue;
                    // Fixed server-owned UTC fixture times make fresh demo databases reproducible.
                    var timestamp = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc).AddMinutes(movementCount);
                    var created = StockMovement.Create(products[index].Id, type, quantity, available, timestamp,
                        type == MovementType.StockIn ? "Development demo receipt" : "Development demo issue");
                    if (!created.IsSuccess) throw new InvalidOperationException("Invalid development demo movement.");
                    movements.Append(created.Value!);
                    available += type == MovementType.StockIn ? quantity : -quantity;
                    movementCount++;
                }
            }
            if (!await session.CommitAsync(cancellationToken)) return new(DemoSeedStatus.DatabaseBusy);
            return new(DemoSeedStatus.Seeded, products.Length, movementCount);
        }
        catch (Exception exception) when (PostgresErrors.IsContention(exception))
        {
            return new(DemoSeedStatus.DatabaseBusy);
        }
        finally { await session.RollbackAsync(); }
    }

    private sealed record DemoProduct(string Name, string Sku, string Category, decimal Price, int Threshold,
        int Received, int Issued, string Description);
    private static readonly DemoProduct[] Definitions =
    [
        new("Blue Ballpoint Pen", "DEMO-PEN-BLUE", "Office", 1.25m, 5, 20, 6, "A stocked everyday pen."),
        new("Red Ballpoint Pen", "DEMO-PEN-RED", "office", 1.25m, 5, 5, 3, "Low stock; category case variants share a key."),
        new("Pocket Notebook", "DEMO-NOTEBOOK", "Office", 2.50m, 5, 0, 0, "New product with no movement history."),
        new("Claw Hammer", "DEMO-HAMMER", "Tools", 10m, 5, 12, 2, "Ten available units."),
        new("Metric Bolts", "DEMO-BOLTS", "Tools", 0.20m, 5, 10, 5, "Exactly at the low-stock threshold."),
        new("Measuring Tape", "DEMO-TAPE", "Tools", 10m, 2, 2, 2, "Out of stock after its last units were issued."),
        new("Cotton Gloves", "DEMO-GLOVES", "Safety", 2m, 10, 120, 20, "One hundred units for numeric sorting."),
        new("Safety Glasses", "DEMO-GLASSES", "safety", 10m, 5, 4, 3, "One unit remains."),
        new("Reusable Bottle", "DEMO-BOTTLE", "Home", 12.50m, 0, 0, 0, "A zero-threshold product awaiting its first receipt."),
    ];
}
