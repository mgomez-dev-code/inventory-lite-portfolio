namespace InventoryLite.Api;

public sealed class PayloadProtectionMiddleware(RequestDelegate next)
{
    public const int MaximumBytes = 16 * 1024;

    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Path.StartsWithSegments("/api")
            || !(HttpMethods.IsPost(context.Request.Method) || HttpMethods.IsPut(context.Request.Method)))
        {
            await next(context);
            return;
        }
        if (context.Request.ContentLength > MaximumBytes)
        {
            await RejectAsync(context);
            return;
        }
        // Bounded memory only, including chunked/unknown-length requests. Never buffer to disk.
        var buffer = new byte[MaximumBytes + 1];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await context.Request.Body.ReadAsync(buffer.AsMemory(length), context.RequestAborted);
            if (read == 0) break;
            length += read;
        }
        if (length > MaximumBytes)
        {
            await RejectAsync(context);
            return;
        }
        var original = context.Request.Body;
        using var boundedBody = new MemoryStream(buffer, 0, length, writable: false);
        context.Request.Body = boundedBody;
        try { await next(context); }
        finally { context.Request.Body = original; }
    }

    private static Task RejectAsync(HttpContext context) => Results.Problem(statusCode: 413,
        title: "The request body exceeds the demo limit of 16384 bytes.",
        extensions: new Dictionary<string, object?>
        {
            ["code"] = "payload_too_large", ["traceId"] = context.TraceIdentifier
        }).ExecuteAsync(context);
}
