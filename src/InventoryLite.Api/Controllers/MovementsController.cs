using InventoryLite.Api.Contracts;
using InventoryLite.Application.Stock;
using Microsoft.AspNetCore.Mvc;

namespace InventoryLite.Api.Controllers;

[ApiController]
[Route("api/products/{id:int}/movements")]
public sealed class MovementsController(StockMovementService service) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(int id, CancellationToken cancellationToken)
    {
        var result = await service.GetHistoryAsync(id, cancellationToken);
        return result.Failure is null ? Ok(result.Movements) : Failure(result.Failure.Value, new Dictionary<string, string[]>());
    }

    [HttpPost]
    public async Task<IActionResult> Post(int id, PostMovementRequest request, CancellationToken cancellationToken)
    {
        var result = await service.PostAsync(id, new(request.Type, request.Quantity, request.Note), cancellationToken);
        return result.Failure is null ? Created($"/api/products/{id}/movements", result.Posted) : Failure(result.Failure.Value, result.Errors);
    }

    private IActionResult Failure(StockFailure failure, IReadOnlyDictionary<string, string[]> errors)
    {
        var (status, code, title) = failure switch
        {
            StockFailure.Validation => (400, "validation_failed", "Check the stock movement details."),
            StockFailure.NotFound => (404, "product_not_found", "Product was not found."),
            StockFailure.InsufficientStock => (409, "insufficient_stock", "Insufficient stock. Reload the available quantity and try again."),
            _ => (503, "database_busy", "Inventory is busy. Please try again shortly.")
        };
        var problem = new ValidationProblemDetails(errors.ToDictionary(p => p.Key, p => p.Value))
        {
            Status = status, Title = title,
            Extensions = { ["code"] = code, ["traceId"] = HttpContext.TraceIdentifier }
        };
        return new ObjectResult(problem) { StatusCode = status, ContentTypes = { "application/problem+json" } };
    }
}
