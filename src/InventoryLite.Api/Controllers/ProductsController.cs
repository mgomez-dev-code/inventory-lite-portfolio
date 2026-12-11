using InventoryLite.Api.Contracts;
using InventoryLite.Application.Catalog;
using Microsoft.AspNetCore.Mvc;

namespace InventoryLite.Api.Controllers;

[ApiController]
[Route("api/products")]
public sealed class ProductsController(CatalogService service) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Create(CreateProductRequest request, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(new(request.Name, request.Sku, request.Category,
            request.UnitPrice, request.LowStockThreshold, request.Description), cancellationToken);
        if (result.Failure is null) return Created($"/api/products/{result.Product!.Id}", result.Product);
        return Failure(result);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id, CancellationToken cancellationToken)
    {
        var result = await service.GetAsync(id, cancellationToken);
        return result.Failure is null ? Ok(result.Product) : Failure(result);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, UpdateProductRequest request, CancellationToken cancellationToken)
    {
        var result = await service.UpdateAsync(id, new(request.Name, request.Category, request.UnitPrice,
            request.LowStockThreshold, request.Description), cancellationToken);
        return result.Failure is null ? Ok(result.Product) : Failure(result);
    }

    private IActionResult Failure(CatalogResult result)
    {
        var (status, code, title) = result.Failure switch
        {
            CatalogFailure.Validation => (400, "validation_failed", "Check the product details."),
            CatalogFailure.DuplicateSku => (409, "duplicate_sku", "A product with this SKU already exists."),
            CatalogFailure.NotFound => (404, "product_not_found", "Product was not found."),
            _ => (503, "database_busy", "Inventory is busy. Please try again shortly.")
        };
        var problem = new ValidationProblemDetails(result.Errors.ToDictionary(p => p.Key, p => p.Value))
        {
            Status = status, Title = title,
            Extensions = { ["code"] = code, ["traceId"] = HttpContext.TraceIdentifier }
        };
        return new ObjectResult(problem) { StatusCode = status, ContentTypes = { "application/problem+json" } };
    }
}
