using InventoryLite.Application.Inventory;
using Microsoft.AspNetCore.Mvc;

namespace InventoryLite.Api.Controllers;

[ApiController]
[Route("api/inventory")]
public sealed class InventoryController(InventoryService service) : ControllerBase
{
    [HttpGet]
    public Task<InventorySnapshot> Get(CancellationToken cancellationToken)
        => service.GetSnapshotAsync(cancellationToken);
}
