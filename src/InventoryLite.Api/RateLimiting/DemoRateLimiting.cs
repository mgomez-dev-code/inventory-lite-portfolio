using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace InventoryLite.Api.RateLimiting;

public sealed class DemoRateLimitOptions
{
    public int ReadPermitLimit { get; set; } = 120;
    public int WritePermitLimit { get; set; } = 30;
    public int WindowSeconds { get; set; } = 60;
    public int ConcurrencyPermitLimit { get; set; } = 4;
}

public static class DemoRateLimiting
{
    public static IServiceCollection AddDemoRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<DemoRateLimitOptions>().Bind(configuration.GetSection("RateLimiting"))
            .Validate(options => options.ReadPermitLimit is >= 1 and <= 1_000_000
                && options.WritePermitLimit is >= 1 and <= 1_000_000,
                "RateLimiting read/write permit limits must be between 1 and 1000000.")
            .Validate(options => options.WindowSeconds is >= 1 and <= 3600,
                "RateLimiting:WindowSeconds must be between 1 and 3600.")
            .Validate(options => options.ConcurrencyPermitLimit is >= 1 and <= 128,
                "RateLimiting:ConcurrencyPermitLimit must be between 1 and 128.")
            .ValidateOnStart();
        services.AddRateLimiter(_ => { });
        services.AddOptions<RateLimiterOptions>().Configure<IOptions<DemoRateLimitOptions>>((limiting, settings) =>
        {
            var options = settings.Value;
            // Fixed keys bound partition count and share budgets across all visitors and API routes.
            // Do not trust forwarding headers, Host, cookies, or caller-provided identity values.
            var concurrency = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                !IsApi(context) ? RateLimitPartition.GetNoLimiter("outside-api")
                : RateLimitPartition.GetConcurrencyLimiter("api", _ => new ConcurrencyLimiterOptions
                {
                    PermitLimit = options.ConcurrencyPermitLimit, QueueLimit = 0
                }));
            var requests = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                if (!IsApi(context)) return RateLimitPartition.GetNoLimiter("outside-api");
                var read = HttpMethods.IsGet(context.Request.Method);
                if (!read && !HttpMethods.IsPost(context.Request.Method) && !HttpMethods.IsPut(context.Request.Method))
                    return RateLimitPartition.GetNoLimiter("other-method");
                return RateLimitPartition.GetFixedWindowLimiter(read ? "reads" : "writes", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = read ? options.ReadPermitLimit : options.WritePermitLimit,
                    Window = TimeSpan.FromSeconds(options.WindowSeconds), AutoReplenishment = true, QueueLimit = 0
                });
            });
            // Acquire concurrency first; requests refused for capacity do not consume a time-window permit.
            limiting.GlobalLimiter = PartitionedRateLimiter.CreateChained(concurrency, requests);
            limiting.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiting.OnRejected = async (context, cancellationToken) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    context.HttpContext.Response.Headers.RetryAfter = Math.Max(1, Math.Ceiling(retryAfter.TotalSeconds))
                        .ToString(CultureInfo.InvariantCulture);
                await Results.Problem(statusCode: StatusCodes.Status429TooManyRequests,
                    title: "The demo is busy. Please try again shortly.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = "rate_limited", ["traceId"] = context.HttpContext.TraceIdentifier
                    }).ExecuteAsync(context.HttpContext);
            };
        });
        return services;
    }

    private static bool IsApi(HttpContext context) => context.Request.Path.StartsWithSegments("/api");
}
