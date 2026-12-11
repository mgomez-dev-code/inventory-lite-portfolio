using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using InventoryLite.Application.Inventory;
using InventoryLite.Application.Repositories;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace InventoryLite.Api.Tests;

public sealed class InventoryEndpointTests : PostgresApiTestBase
{
    [LocalPostgresFact]
    public async Task Empty_inventory_contract_is_persisted_and_read_only()
    {
        using var factory = new ApiFactory(Database.ConnectionString);
        await factory.Initialize();
        using var client = factory.CreateClient();
        var response = await client.GetAsync("/api/inventory");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(0, json.RootElement.GetProperty("products").GetArrayLength());
        foreach (var key in new[] { "totalProducts", "lowStockProducts", "outOfStockProducts", "distinctCategories" })
            Assert.Equal(0, json.RootElement.GetProperty("summary").GetProperty(key).GetInt32());
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.PostAsync("/api/inventory", null)).StatusCode);
    }

    [Fact]
    public async Task Failure_is_sanitized_problem_details_even_in_development()
    {
        using var factory = new ApiFactory(Database.ConnectionString, fail: true);
        using var client = factory.CreateClient();
        var response = await client.GetAsync("/api/inventory");
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("SECRET", body);
        using var json = JsonDocument.Parse(body);
        Assert.Equal("unexpected_error", json.RootElement.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("traceId").GetString()));
    }

    [LocalPostgresFact]
    public async Task Persisted_inventory_snapshot_has_stable_rows_and_global_summary()
    {
        using var factory = new ApiFactory(Database.ConnectionString);
        await factory.Initialize();
        using var client = factory.CreateClient();
        foreach (var (sku, category) in new[] { ("A", "Office"), ("B", "office"), ("C", "Tools") })
            Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/products",
                new { name = sku, sku, category, unitPrice = "1.25", lowStockThreshold = 5 })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/products/1/movements", new { type = "StockIn", quantity = 10 })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/products/2/movements", new { type = "StockIn", quantity = 2 })).StatusCode);
        var snapshot = await client.GetFromJsonAsync<JsonElement>("/api/inventory");
        var rows = snapshot.GetProperty("products").EnumerateArray().ToArray();
        Assert.Equal(new[] { 1, 2, 3 }, rows.Select(row => row.GetProperty("id").GetInt32()));
        Assert.Equal(new long[] { 10, 2, 0 }, rows.Select(row => row.GetProperty("quantity").GetInt64()));
        Assert.Equal(new[] { "InStock", "LowStock", "OutOfStock" }, rows.Select(row => row.GetProperty("status").GetString()));
        var summary = snapshot.GetProperty("summary");
        Assert.Equal(3, summary.GetProperty("totalProducts").GetInt32());
        Assert.Equal(1, summary.GetProperty("lowStockProducts").GetInt32());
        Assert.Equal(1, summary.GetProperty("outOfStockProducts").GetInt32());
        Assert.Equal(2, summary.GetProperty("distinctCategories").GetInt32());
    }

    [LocalPostgresFact]
    public async Task Independent_test_databases_do_not_share_products()
    {
        await using var other = new LocalPostgresDatabase(Environment.GetEnvironmentVariable(LocalPostgresDatabase.ConnectionVariable)!);
        await other.CreateAsync();
        using var first = new ApiFactory(Database.ConnectionString);
        using var second = new ApiFactory(other.ConnectionString);
        await first.Initialize();
        await second.Initialize();
        using var writer = first.CreateClient();
        using var reader = second.CreateClient();
        Assert.Equal(HttpStatusCode.Created, (await writer.PostAsJsonAsync("/api/products",
            new { name = "Private", sku = "PRIVATE", category = "Office", unitPrice = "0", lowStockThreshold = 0 })).StatusCode);
        var snapshot = await reader.GetFromJsonAsync<JsonElement>("/api/inventory");
        Assert.Empty(snapshot.GetProperty("products").EnumerateArray());
        Assert.Equal(0, snapshot.GetProperty("summary").GetProperty("totalProducts").GetInt32());
    }

    [Fact]
    public async Task Unknown_endpoint_has_problem_details()
    {
        using var factory = new ApiFactory(Database.ConnectionString);
        using var client = factory.CreateClient();
        var response = await client.GetAsync("/api/missing");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    private sealed class ApiFactory(string connectionString, bool fail = false) : PostgresApiFactory(connectionString)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            if (fail) builder.ConfigureServices(services =>
            {
                services.RemoveAll<IInventoryReadRepository>();
                services.AddScoped<IInventoryReadRepository, FailingRepository>();
            });
        }
    }
    private sealed class FailingRepository : IInventoryReadRepository
    {
        public Task<InventorySnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("SECRET database configuration");
    }
}
