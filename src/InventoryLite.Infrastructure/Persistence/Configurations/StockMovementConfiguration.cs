using InventoryLite.Domain.Products;
using InventoryLite.Domain.Stock;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace InventoryLite.Infrastructure.Persistence.Configurations;

public sealed class StockMovementConfiguration : IEntityTypeConfiguration<StockMovement>
{
    public void Configure(EntityTypeBuilder<StockMovement> builder)
    {
        builder.ToTable("StockMovements", table =>
        {
            table.HasCheckConstraint("CK_StockMovements_Quantity", "\"Quantity\" > 0");
            table.HasCheckConstraint("CK_StockMovements_Type", "\"Type\" IN (1, 2)");
        });
        builder.HasKey(m => m.Id);
        builder.Property(m => m.PostedAtUtc).HasColumnType("timestamp with time zone");
        builder.HasOne<Product>().WithMany().HasForeignKey(m => m.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(m => new { m.ProductId, m.PostedAtUtc, m.Id }).IsDescending(false, true, true);
    }
}
