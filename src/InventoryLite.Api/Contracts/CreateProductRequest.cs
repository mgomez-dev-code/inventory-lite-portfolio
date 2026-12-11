using System.Text.Json.Serialization;
using System.ComponentModel.DataAnnotations;

namespace InventoryLite.Api.Contracts;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateProductRequest([StringLength(120)] string? Name, [StringLength(64)] string? Sku,
    [StringLength(80)] string? Category, string? UnitPrice, int? LowStockThreshold,
    [StringLength(1000)] string? Description);
