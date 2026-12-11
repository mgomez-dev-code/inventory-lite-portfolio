using InventoryLite.Domain.Products;
using InventoryLite.Domain.Stock;
using Microsoft.EntityFrameworkCore;

namespace InventoryLite.Infrastructure.Persistence;

public sealed class InventoryDbContext(DbContextOptions<InventoryDbContext> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    private void ProtectPostedMovements()
    {
        ChangeTracker.DetectChanges();
        if (ChangeTracker.Entries<StockMovement>().Any(entry => entry.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Posted movements cannot be edited or deleted.");
    }
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ProtectPostedMovements();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ProtectPostedMovements();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }
    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.ApplyConfigurationsFromAssembly(typeof(InventoryDbContext).Assembly);
}
