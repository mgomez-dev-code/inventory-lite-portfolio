using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using InventoryLite.Application;

namespace InventoryLite.Api.ErrorHandling;

public sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger, IProblemDetailsService problems)
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is DemoCapacityException capacity)
        {
            var products = capacity.Resource == DemoCapacityResource.Products;
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            return await problems.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = context,
                ProblemDetails = new ProblemDetails
                {
                    Status = 409,
                    Title = products ? "The demo product limit has been reached." : "The demo stock movement limit has been reached.",
                    Detail = "Try again after the shared demo database is reset.",
                    Extensions = { ["code"] = products ? "demo_product_limit_reached" : "demo_movement_limit_reached",
                        ["traceId"] = context.TraceIdentifier }
                }
            });
        }
        logger.LogError(exception, "Unhandled request failure. Trace: {TraceId}", context.TraceIdentifier);
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails
            {
                Status = 500, Title = "Unable to complete the request.",
                Extensions = { ["code"] = "unexpected_error", ["traceId"] = context.TraceIdentifier }
            }
        });
    }
}
