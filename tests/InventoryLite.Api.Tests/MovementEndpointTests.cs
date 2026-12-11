using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using InventoryLite.Infrastructure.Persistence;
using InventoryLite.Domain.Stock;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace InventoryLite.Api.Tests;

public sealed class MovementEndpointTests : PostgresApiTestBase
{
    private static readonly DateTimeOffset Now = new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);
    private static object Post(string type, int quantity, string? note = null) => new { type, quantity, note };

    [LocalPostgresFact]
    public async Task M1_M2_posting_history_and_product_edit_preservation()
    {
        using var factory = new Factory(Database.ConnectionString); await factory.Initialize(); using var client = factory.CreateClient();
        var empty = await client.GetFromJsonAsync<JsonElement>("/api/products/1/movements"); Assert.Equal(0, empty.GetArrayLength());
        var received = await client.PostAsJsonAsync("/api/products/1/movements", Post("StockIn", 20, "receipt"));
        Assert.Equal(HttpStatusCode.Created, received.StatusCode);
        var body = await received.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(20, body.GetProperty("quantity").GetInt64());
        Assert.Equal(Now, body.GetProperty("movement").GetProperty("postedAtUtc").GetDateTimeOffset());
        var issued = await client.PostAsJsonAsync("/api/products/1/movements", Post("StockOut", 6, "issue"));
        Assert.Equal(14, (await issued.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("quantity").GetInt64());
        var historyBefore = await client.GetStringAsync("/api/products/1/movements");
        var failed = await client.PostAsJsonAsync("/api/products/1/movements", Post("StockOut", 15));
        Assert.Equal(HttpStatusCode.Conflict, failed.StatusCode);
        Assert.Equal("insufficient_stock", (await failed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(historyBefore, await client.GetStringAsync("/api/products/1/movements"));
        var edited = await client.PutAsJsonAsync("/api/products/1", new { name = "Renamed", category = "Tools", unitPrice = "2.50", lowStockThreshold = 20 });
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        Assert.Equal(historyBefore, await client.GetStringAsync("/api/products/1/movements"));
        Assert.Equal(14, (await edited.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("quantity").GetInt64());
        var exact = await client.PostAsJsonAsync("/api/products/1/movements", Post("StockOut", 14));
        body = await exact.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, body.GetProperty("quantity").GetInt64()); Assert.Equal("OutOfStock", body.GetProperty("status").GetString());
        var history = await client.GetFromJsonAsync<JsonElement>("/api/products/1/movements");
        Assert.Equal(new[] { 3, 2, 1 }, history.EnumerateArray().Select(row => row.GetProperty("id").GetInt32()));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.PutAsJsonAsync("/api/products/1/movements", Post("StockIn", 1))).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.DeleteAsync("/api/products/1/movements")).StatusCode);
    }

    [LocalPostgresTheory]
    [InlineData("{}")]
    [InlineData("{\"type\":\"StockIn\",\"quantity\":0}")]
    [InlineData("{\"type\":\"StockOut\",\"quantity\":-1}")]
    [InlineData("{\"type\":\"StockIn\",\"quantity\":1.5}")]
    [InlineData("{\"type\":\"StockIn\",\"quantity\":2147483648}")]
    [InlineData("{\"type\":\"Other\",\"quantity\":1}")]
    [InlineData("{\"type\":1,\"quantity\":1}")]
    [InlineData("{\"type\":\"StockIn\",\"quantity\":1,\"postedAtUtc\":\"2020-01-01\"}")]
    [InlineData("{\"type\":\"StockIn\",\"quantity\":1,\"productId\":2}")]
    [InlineData("{bad json")]
    public async Task M3_invalid_input_has_no_persisted_effect(string json)
    {
        using var factory = new Factory(Database.ConnectionString); await factory.Initialize(); using var client = factory.CreateClient();
        var response = await client.PostAsync("/api/products/1/movements", new StringContent(json, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("validation_failed", problem.GetProperty("code").GetString());
        Assert.True(problem.TryGetProperty("traceId", out _));
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/products/1/movements")).GetArrayLength());
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/products/1")).GetProperty("quantity").GetInt64());
    }

    [LocalPostgresFact]
    public async Task Missing_products_have_distinct_history_and_post_errors()
    {
        using var factory = new Factory(Database.ConnectionString); await factory.Initialize(); using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/products/999/movements")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/products/999/movements", Post("StockIn", 1))).StatusCode);
    }

    [LocalPostgresFact]
    public async Task M4_concurrent_HTTP_issues_record_exactly_one_and_leave_four_then_receipts_accumulate()
    {
        var pause = new PauseNextMovementSave();
        using var factory = new Factory(Database.ConnectionString, interceptor: pause);
        await factory.Initialize();
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/products/1/movements", Post("StockIn", 10))).StatusCode);
        var responses = await Overlap(client, pause, "StockOut", 6, 2);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(4, (await client.GetFromJsonAsync<JsonElement>("/api/products/1")).GetProperty("quantity").GetInt64());
        var history = await client.GetFromJsonAsync<JsonElement>("/api/products/1/movements");
        Assert.Single(history.EnumerateArray(), row => row.GetProperty("type").GetString() == "StockOut");
        foreach (var response in responses) response.Dispose();
        var receipts = await Overlap(client, pause, "StockIn", 2, 3);
        Assert.All(receipts, response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));
        foreach (var response in receipts) response.Dispose();
        Assert.Equal(10, (await client.GetFromJsonAsync<JsonElement>("/api/products/1")).GetProperty("quantity").GetInt64());
    }

    private async Task<HttpResponseMessage[]> Overlap(HttpClient client, PauseNextMovementSave pause,
        string type, int quantity, int count)
    {
        pause.Arm();
        var first = client.PostAsJsonAsync("/api/products/1/movements", Post(type, quantity));
        var others = Array.Empty<Task<HttpResponseMessage>>();
        try
        {
            await pause.LockHeld.Task.WaitAsync(TimeSpan.FromSeconds(10));
            others = Enumerable.Range(1, count - 1).Select(_ => client.PostAsJsonAsync("/api/products/1/movements", Post(type, quantity))).ToArray();
            await using var observer = new Npgsql.NpgsqlConnection(Database.ConnectionString);
            await observer.OpenAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await using var command = new Npgsql.NpgsqlCommand(
                "SELECT count(*) FROM pg_locks WHERE database = (SELECT oid FROM pg_database WHERE datname = current_database()) AND NOT granted AND mode = 'ShareRowExclusiveLock'", observer);
            while ((long)(await command.ExecuteScalarAsync(timeout.Token))! < count - 1) await Task.Yield();
        }
        finally
        {
            pause.Release.TrySetResult();
            await Task.WhenAll(others.Prepend(first));
        }
        return await Task.WhenAll(others.Prepend(first));
    }
    [LocalPostgresFact]
    public async Task Host_restart_reopens_same_database_with_identical_history_and_balance()
    {
        string history;
        using (var first = new Factory(Database.ConnectionString))
        {
            await first.Initialize();
            using var client = first.CreateClient();
            await client.PostAsJsonAsync("/api/products/1/movements", Post("StockIn", 20));
            await client.PostAsJsonAsync("/api/products/1/movements", Post("StockOut", 6));
            history = await client.GetStringAsync("/api/products/1/movements");
        }
        using var restarted = new Factory(Database.ConnectionString);
        using var reader = restarted.CreateClient();
        Assert.Equal(history, await reader.GetStringAsync("/api/products/1/movements"));
        Assert.Equal(14, (await reader.GetFromJsonAsync<JsonElement>("/api/products/1")).GetProperty("quantity").GetInt64());
    }
    [LocalPostgresFact]
    public async Task Locked_post_is_503_with_no_insert()
    {
        using (var factory = new Factory(Database.ConnectionString))
        {
            await factory.Initialize(); using var client = factory.CreateClient();
            await using (var connection = new Npgsql.NpgsqlConnection(Database.ConnectionString))
            {
                await connection.OpenAsync();
                await using var owner = await connection.BeginTransactionAsync();
                await using var command = new Npgsql.NpgsqlCommand("LOCK TABLE \"Products\", \"StockMovements\" IN SHARE ROW EXCLUSIVE MODE", connection, owner);
                await command.ExecuteNonQueryAsync();
                var response = await client.PostAsJsonAsync("/api/products/1/movements", Post("StockIn", 1));
                Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
                Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
                var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
                Assert.Equal("database_busy", problem.GetProperty("code").GetString());
                Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("traceId").GetString()));
                Assert.DoesNotContain("55P03", problem.ToString());
            }
            Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/products/1/movements")).GetArrayLength());
        }
    }

    [LocalPostgresFact]
    public async Task Unexpected_post_failure_is_sanitized_with_no_insert()
    {
        using var failed = new Factory(Database.ConnectionString, failPosts: true); await failed.Initialize(); using var requester = failed.CreateClient();
        var failure = await requester.PostAsJsonAsync("/api/products/1/movements", Post("StockIn", 1));
        Assert.Equal(HttpStatusCode.InternalServerError, failure.StatusCode);
        Assert.Equal("application/problem+json", failure.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("SECRET", await failure.Content.ReadAsStringAsync());
        var problem = await failure.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("unexpected_error", problem.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("traceId").GetString()));
        Assert.Equal(0, (await requester.GetFromJsonAsync<JsonElement>("/api/products/1/movements")).GetArrayLength());
    }

    private sealed class Factory(string connectionString, bool failPosts = false, IInterceptor? interceptor = null) : PostgresApiFactory(connectionString)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                if (interceptor is not null) services.AddDbContext<InventoryDbContext>(options => options.AddInterceptors(interceptor));
                if (failPosts) services.AddDbContext<InventoryDbContext>(options => options.AddInterceptors(new FailMovementSave()));
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(new FixedTime());
            });
        }
        public new async Task Initialize()
        {
            await base.Initialize();
            using var client = CreateClient();
            var product = await client.PostAsJsonAsync("/api/products", new { name = "Pen", sku = "A", category = "Office", unitPrice = "1.25", lowStockThreshold = 5 });
            Assert.Equal(HttpStatusCode.Created, product.StatusCode);
        }
    }
    private sealed class PauseNextMovementSave : SaveChangesInterceptor
    {
        private int armed;
        public TaskCompletionSource LockHeld { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void Arm()
        {
            LockHeld = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Interlocked.Exchange(ref armed, 1);
        }
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<StockMovement>().Any(entry => entry.State == EntityState.Added)
                && Interlocked.Exchange(ref armed, 0) == 1)
            {
                LockHeld.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }
    private sealed class FailMovementSave : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<StockMovement>().Any(entry => entry.State == EntityState.Added))
                throw new InvalidOperationException("SECRET simulated storage failure.");
            return ValueTask.FromResult(result);
        }
    }
    private sealed class FixedTime : TimeProvider { public override DateTimeOffset GetUtcNow() => Now; }
}
