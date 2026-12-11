using InventoryLite.Domain.Products;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace InventoryLite.Infrastructure.Persistence.Configurations;

public sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("Products", table =>
        {
            foreach (var field in new[] { "Name", "Sku", "NormalizedSku", "Category", "CategoryKey" })
                table.HasCheckConstraint($"CK_Products_{field}", $"length(trim(\"{field}\")) > 0 AND \"{field}\" = trim(\"{field}\")");
            table.HasCheckConstraint("CK_Products_Price", "\"UnitPriceCents\" >= 0");
            table.HasCheckConstraint("CK_Products_Threshold", "\"LowStockThreshold\" >= 0");
        });
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Name).IsRequired();
        builder.Property(p => p.Sku).IsRequired();
        builder.Property(p => p.NormalizedSku).IsRequired();
        builder.Property(p => p.Category).IsRequired();
        builder.Property(p => p.CategoryKey).IsRequired();
        builder.HasIndex(p => p.NormalizedSku).IsUnique();
    }
}
