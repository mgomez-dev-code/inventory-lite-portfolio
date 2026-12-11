using System.Text.Json.Serialization;
using System.ComponentModel.DataAnnotations;

namespace InventoryLite.Api.Contracts;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PostMovementRequest(string? Type, int? Quantity, [StringLength(500)] string? Note);
