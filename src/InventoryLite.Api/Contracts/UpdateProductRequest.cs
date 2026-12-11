using System.Text.Json.Serialization;
using System.ComponentModel.DataAnnotations;

namespace InventoryLite.Api.Contracts;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateProductRequest([StringLength(120)] string? Name, [StringLength(80)] string? Category,
    string? UnitPrice, int? LowStockThreshold, [StringLength(1000)] string? Description);
