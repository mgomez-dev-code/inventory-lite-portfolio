using System.Net;
using InventoryLite.Application.Inventory;
using InventoryLite.Application.Repositories;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;

namespace InventoryLite.Api.Tests;

public sealed class RateLimitingTests
{
    private const string Probe = "/api/rate-limit-probe";

    [Fact]
    public async Task Read_and_write_budgets_are_separate_and_shared_across_routes_and_write_methods()
    {
        using var factory = new Factory(reads: 2, writes: 2);
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Probe)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/inventory")).StatusCode);
        using var rejected = await client.GetAsync(Probe);
        await AssertRejected(rejected);
        Assert.True(rejected.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync(Probe, null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync(Probe, null)).StatusCode);
        await AssertRejected(await client.PostAsync("/api/products", null));
        Assert.Equal(3, factory.Gate.Calls);
    }

    [Fact]
    public async Task Caller_headers_and_query_strings_cannot_create_new_budgets()
    {
        using var factory = new Factory(reads: 1);
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Probe)).StatusCode);
        foreach (var address in new[] { "192.0.2.1", "198.51.100.1" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Probe + "?visitor=" + address);
            request.Headers.Add("X-Forwarded-For", address);
            request.Headers.Add("X-Real-IP", address);
            request.Headers.Add("Forwarded", "for=" + address);
            request.Headers.Add("Cookie", "visitor=" + address);
            request.Headers.Host = "visitor.example";
            await AssertRejected(await client.SendAsync(request));
        }
        Assert.Equal(1, factory.Gate.Calls);
    }

    [Fact]
    public async Task Concurrency_is_shared_between_reads_and_writes_and_released_after_completion()
    {
        using var factory = new Factory(writes: 1, concurrency: 1);
        factory.Gate.Hold = true;
        using var client = factory.CreateClient();
        var active = client.GetAsync(Probe);
        try
        {
            await factory.Gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await AssertRejected(await client.PostAsync(Probe, null));
            Assert.Equal(1, factory.Gate.Calls);
        }
        finally { factory.Gate.Release.TrySetResult(); }
        Assert.Equal(HttpStatusCode.OK, (await active).StatusCode);
        // Capacity rejection did not consume the single write permit.
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync(Probe, null)).StatusCode);
    }

    [Fact]
    public async Task Failed_requests_release_concurrency_but_still_consume_request_budget()
    {
        using var factory = new Factory(reads: 2, concurrency: 1);
        using var client = factory.CreateClient();
        factory.Gate.Fail = true;
        Assert.Equal(HttpStatusCode.InternalServerError, (await client.GetAsync(Probe)).StatusCode);
        factory.Gate.Fail = false;
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Probe)).StatusCode);
        await AssertRejected(await client.GetAsync(Probe));
    }

    [Fact]
    public async Task Cancelled_request_releases_concurrency()
    {
        using var factory = new Factory(concurrency: 1);
        factory.Gate.Hold = true;
        using var client = factory.CreateClient();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var active = client.GetAsync(Probe, cancellation.Token);
        try
        {
            await factory.Gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await active);
            // Controller exit precedes the limiter's finally block. Wait for the outer
            // test pipeline to unwind, then inspect the actual limiter before recovery.
            await factory.Gate.CancelledPipelineCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { factory.Gate.Release.TrySetResult(); }
        var probeContext = new DefaultHttpContext();
        probeContext.Request.Path = Probe;
        probeContext.Request.Method = HttpMethods.Get;
        var limiter = factory.Services.GetRequiredService<IOptions<RateLimiterOptions>>().Value.GlobalLimiter!;
        var statistics = limiter.GetStatistics(probeContext);
        Assert.NotNull(statistics);
        Assert.Equal(1, statistics.CurrentAvailablePermits);
        factory.Gate.Hold = false;
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Probe)).StatusCode);
    }

    [Fact]
    public async Task Window_replenishes_without_restarting_host()
    {
        using var factory = new Factory(reads: 1, window: 1);
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Probe)).StatusCode);
        await AssertRejected(await client.GetAsync(Probe));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (true)
        {
            await Task.Delay(100, timeout.Token);
            using var response = await client.GetAsync(Probe, timeout.Token);
            if (response.StatusCode == HttpStatusCode.OK) break;
            Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        }
    }

    [Fact]
    public async Task Non_api_routes_do_not_consume_api_budgets()
    {
        using var factory = new Factory(reads: 1);
        using var client = factory.CreateClient();
        for (var index = 0; index < 3; index++)
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/not-api")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Probe)).StatusCode);
    }

    [Theory]
    [InlineData("ReadPermitLimit", "0")]
    [InlineData("WritePermitLimit", "-1")]
    [InlineData("WindowSeconds", "0")]
    [InlineData("ConcurrencyPermitLimit", "0")]
    public void Invalid_limits_prevent_startup(string key, string value)
    {
        using var factory = new Factory(invalidKey: key, invalidValue: value);
        Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
    }

    private static async Task AssertRejected(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"code\":\"rate_limited\"", body);
        Assert.Contains("\"traceId\":", body);
    }

    private sealed class Factory(int reads = 100, int writes = 100, int concurrency = 4, int window = 60,
        string? invalidKey = null, string invalidValue = "") : WebApplicationFactory<Program>
    {
        public RateLimitProbeGate Gate { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Inventory", "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Timeout=1");
            builder.UseSetting("RateLimiting:ReadPermitLimit", reads.ToString());
            builder.UseSetting("RateLimiting:WritePermitLimit", writes.ToString());
            builder.UseSetting("RateLimiting:ConcurrencyPermitLimit", concurrency.ToString());
            builder.UseSetting("RateLimiting:WindowSeconds", window.ToString());
            if (invalidKey is not null) builder.UseSetting("RateLimiting:" + invalidKey, invalidValue);
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton(Gate);
                services.AddSingleton<IStartupFilter, PipelineCompletionFilter>();
                services.AddControllers().AddApplicationPart(typeof(RateLimitProbeController).Assembly);
                services.RemoveAll<IInventoryReadRepository>();
                services.AddScoped<IInventoryReadRepository, EmptyInventory>();
            });
        }
    }

    private sealed class EmptyInventory : IInventoryReadRepository
    {
        public Task<InventorySnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new InventorySnapshot([], new(0, 0, 0, 0)));
    }

    // A startup filter wraps the complete application pipeline, including UseRateLimiter.
    // This signal cannot fire until the cancelled request's limiter lease is disposed.
    private sealed class PipelineCompletionFilter(RateLimitProbeGate gate) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, continuation) =>
            {
                try { await continuation(context); }
                finally
                {
                    if (context.Request.Path == Probe && context.RequestAborted.IsCancellationRequested)
                        gate.CancelledPipelineCompleted.TrySetResult();
                }
            });
            next(app);
        };
    }
}

// Test-only endpoints run through the application's real rate-limiting middleware without database access.
public sealed class RateLimitProbeGate
{
    public bool Hold { get; set; }
    public bool Fail { get; set; }
    public int Calls;
    public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource CancelledPipelineCompleted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}

[ApiController]
[Route("api/rate-limit-probe")]
public sealed class RateLimitProbeController(RateLimitProbeGate gate) : ControllerBase
{
    [HttpGet, HttpPost, HttpPut]
    public async Task<IActionResult> Handle(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref gate.Calls);
        gate.Entered.TrySetResult();
        if (gate.Hold) await gate.Release.Task.WaitAsync(cancellationToken);
        if (gate.Fail) throw new InvalidOperationException("Synthetic request failure.");
        return Ok();
    }
}
