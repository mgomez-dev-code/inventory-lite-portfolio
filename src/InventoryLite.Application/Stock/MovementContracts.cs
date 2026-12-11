using InventoryLite.Domain.Stock;

namespace InventoryLite.Application.Stock;

public sealed record PostMovementCommand(string? Type, int? Quantity, string? Note);
public sealed record MovementRecord(int Id, int ProductId, MovementType Type, int Quantity, DateTime PostedAtUtc, string? Note);
public sealed record PostedMovement(MovementRecord Movement, long Quantity, StockStatus Status);
public enum StockFailure { Validation, NotFound, InsufficientStock, Unavailable }
public sealed record PostMovementResult(PostedMovement? Posted, StockFailure? Failure, IReadOnlyDictionary<string, string[]> Errors);
public sealed record MovementHistoryResult(IReadOnlyList<MovementRecord>? Movements, StockFailure? Failure);
