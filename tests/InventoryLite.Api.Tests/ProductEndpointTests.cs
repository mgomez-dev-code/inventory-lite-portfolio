using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using InventoryLite.Infrastructure.Persistence;
using InventoryLite.Application.Repositories;
using InventoryLite.Application.Catalog;
using InventoryLite.Domain.Products;
using InventoryLite.Domain.Stock;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace InventoryLite.Api.Tests;

public sealed class ProductEndpointTests : PostgresApiTestBase
{
    private static object Valid(string sku = "abc") => new { name = " Pen ", sku, category = " Office ", unitPrice = "1.25", lowStockThreshold = 0, description = " note " };

    [LocalPostgresFact]
    public async Task Creation_returns_location_and_persisted_zero_stock_inventory()
    {
        using var factory = new ProductApiFactory(Database.ConnectionString);
        await factory.Initialize();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/products", Valid());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("/api/products/1", response.Headers.Location?.OriginalString);
        var product = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Pen", product.GetProperty("name").GetString());
        Assert.Equal("note", product.GetProperty("description").GetString());
        Assert.Equal("OutOfStock", product.GetProperty("status").GetString());
        Assert.Equal(0, product.GetProperty("quantity").GetInt64());
        var inventory = await client.GetFromJsonAsync<JsonElement>("/api/inventory");
        Assert.Equal(1, inventory.GetProperty("summary").GetProperty("totalProducts").GetInt32());
        Assert.Equal(1, inventory.GetProperty("summary").GetProperty("outOfStockProducts").GetInt32());
        Assert.Equal(0, inventory.GetProperty("summary").GetProperty("lowStockProducts").GetInt32());
        using var scope = factory.Services.CreateScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().StockMovements.ToListAsync());
    }

    [LocalPostgresTheory]
    [InlineData("ABC")]
    [InlineData(" abc ")]
    public async Task Duplicate_sku_is_a_useful_conflict_without_extra_insert(string sku)
    {
        using var factory = new ProductApiFactory(Database.ConnectionString);
        await factory.Initialize();
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/products", Valid())).StatusCode);
        var response = await client.PostAsJsonAsync("/api/products", Valid(sku));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("duplicate_sku", body.GetProperty("code").GetString());
        Assert.True(body.GetProperty("errors").TryGetProperty("sku", out _));
        using var scope = factory.Services.CreateScope();
        Assert.Single(await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Products.ToListAsync());
    }

    [LocalPostgresTheory]
    [InlineData("{}")]
    [InlineData("{\"name\":\" \",\"sku\":\"s\",\"category\":\"c\",\"unitPrice\":\"1\",\"lowStockThreshold\":0}")]
    [InlineData("{\"name\":\"p\",\"sku\":\"s\",\"category\":\"c\",\"unitPrice\":\"-1\",\"lowStockThreshold\":0}")]
    [InlineData("{\"name\":\"p\",\"sku\":\"s\",\"category\":\"c\",\"unitPrice\":\"1.001\",\"lowStockThreshold\":0}")]
    [InlineData("{\"name\":\"p\",\"sku\":\"s\",\"category\":\"c\",\"unitPrice\":1,\"lowStockThreshold\":0}")]
    [InlineData("{\"name\":\"p\",\"sku\":\"s\",\"category\":\"c\",\"unitPrice\":\"1\",\"lowStockThreshold\":1.5}")]
    [InlineData("{\"name\":\"p\",\"sku\":\"s\",\"category\":\"c\",\"unitPrice\":\"1\",\"lowStockThreshold\":-1}")]
    [InlineData("{\"name\":\"p\",\"sku\":\"s\",\"category\":\"c\",\"unitPrice\":\"1\",\"lowStockThreshold\":2147483648}")]
    [InlineData("{\"name\":\"p\",\"sku\":\"s\",\"category\":\"c\",\"unitPrice\":\"1\",\"lowStockThreshold\":0,\"quantity\":10}")]
    [InlineData("{bad json")]
    public async Task Invalid_input_returns_validation_problem_without_persisting(string json)
    {
        using var factory = new ProductApiFactory(Database.ConnectionString);
        await factory.Initialize();
        using var client = factory.CreateClient();
        var response = await client.PostAsync("/api/products", new StringContent(json, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("validation_failed", body.GetProperty("code").GetString());
        Assert.True(body.GetProperty("errors").EnumerateObject().Any());
        Assert.True(body.TryGetProperty("traceId", out _));
        using var scope = factory.Services.CreateScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Products.ToListAsync());
    }

    [LocalPostgresFact]
    public async Task Zero_values_are_valid_and_concurrent_duplicate_posts_insert_once()
    {
        using var factory = new ProductApiFactory(Database.ConnectionString, interceptor: new SynchronizeSkuChecks());
        await factory.Initialize();
        using var client = factory.CreateClient();
        var data = new { name = "Free", sku = "race", category = "c", unitPrice = "0", lowStockThreshold = 0 };
        var responses = await Task.WhenAll(client.PostAsJsonAsync("/api/products", data), client.PostAsJsonAsync("/api/products", data));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Known_write_contention_returns_retryable_sanitized_problem()
    {
        using var factory = new ProductApiFactory(Database.ConnectionString, busy: true);
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/products", Valid());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("database_busy", body.GetProperty("code").GetString());
        Assert.True(body.TryGetProperty("traceId", out _));
    }

    [LocalPostgresFact]
    public async Task Foreign_browser_origin_is_rejected_before_creation()
    {
        using var factory = new ProductApiFactory(Database.ConnectionString);
        await factory.Initialize();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Origin", "https://example.invalid");
        var response = await client.PostAsJsonAsync("/api/products", Valid());
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Products.ToListAsync());
    }

    [LocalPostgresFact]
    public async Task Get_and_put_preserve_identity_stock_and_refresh_status_and_category_counts()
    {
        using var factory = new ProductApiFactory(Database.ConnectionString);
        await factory.Initialize();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/products", Valid());
        var original = await client.GetFromJsonAsync<JsonElement>(response.Headers.Location);
        Assert.Equal("abc", original.GetProperty("sku").GetString());
        await client.PostAsJsonAsync("/api/products", Valid("second"));
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            db.StockMovements.Add(StockMovement.Create(1, MovementType.StockIn, 3, 0, DateTime.UtcNow, "fixture").Value!);
            await db.SaveChangesAsync();
        }
        var edit = new { name = " Revised ", category = " tools ", unitPrice = "2.50", lowStockThreshold = 5, description = " updated " };
        var updatedResponse = await client.PutAsJsonAsync("/api/products/1", edit);
        Assert.Equal(HttpStatusCode.OK, updatedResponse.StatusCode);
        var updated = await updatedResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, updated.GetProperty("id").GetInt32());
        Assert.Equal("abc", updated.GetProperty("sku").GetString());
        Assert.Equal("Revised", updated.GetProperty("name").GetString());
        Assert.Equal("TOOLS", updated.GetProperty("categoryKey").GetString());
        Assert.Equal(250, updated.GetProperty("unitPriceCents").GetInt64());
        Assert.Equal(3, updated.GetProperty("quantity").GetInt64());
        Assert.Equal("LowStock", updated.GetProperty("status").GetString());
        Assert.Equal("updated", updated.GetProperty("description").GetString());
        var inventory = await client.GetFromJsonAsync<JsonElement>("/api/inventory");
        Assert.Equal(2, inventory.GetProperty("summary").GetProperty("distinctCategories").GetInt32());
        Assert.Equal(1, inventory.GetProperty("summary").GetProperty("lowStockProducts").GetInt32());
        await client.PutAsJsonAsync("/api/products/2", new { name = "Second", category = "TOOLS", unitPrice = "0", lowStockThreshold = 0 });
        await client.PutAsJsonAsync("/api/products/1", new { name = "Revised", category = "tools", unitPrice = "2.50", lowStockThreshold = 0 });
        var reread = await client.GetFromJsonAsync<JsonElement>("/api/products/1");
        Assert.Equal("InStock", reread.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, reread.GetProperty("description").ValueKind);
        inventory = await client.GetFromJsonAsync<JsonElement>("/api/inventory");
        Assert.Equal(1, inventory.GetProperty("summary").GetProperty("distinctCategories").GetInt32());
        Assert.Equal(0, inventory.GetProperty("summary").GetProperty("lowStockProducts").GetInt32());
        using var check = factory.Services.CreateScope();
        Assert.Single(await check.ServiceProvider.GetRequiredService<InventoryDbContext>().StockMovements.ToListAsync());
    }

    [LocalPostgresTheory]
    [InlineData("sku", "\"changed\"")]
    [InlineData("quantity", "99")]
    [InlineData("id", "99")]
    [InlineData("normalizedSku", "\"CHANGED\"")]
    [InlineData("categoryKey", "\"OTHER\"")]
    [InlineData("status", "\"InStock\"")]
    [InlineData("name", "\" \"")]
    [InlineData("category", "null")]
    [InlineData("unitPrice", "\"1.001\"")]
    [InlineData("unitPrice", "-1")]
    [InlineData("lowStockThreshold", "-1")]
    [InlineData("lowStockThreshold", "1.5")]
    public async Task Unsupported_or_invalid_edits_are_rejected_without_changing_persisted_data(string field, string value)
    {
        using var factory = new ProductApiFactory(Database.ConnectionString);
        await factory.Initialize();
        using var client = factory.CreateClient();
        await client.PostAsJsonAsync("/api/products", Valid());
        var before = await client.GetStringAsync("/api/products/1");
        var json = JsonNode.Parse("{\"name\":\"Revised\",\"category\":\"Tools\",\"unitPrice\":\"2\",\"lowStockThreshold\":0}")!.AsObject();
        json[field] = JsonNode.Parse(value);
        var response = await client.PutAsync("/api/products/1", new StringContent(json.ToJsonString(), Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("validation_failed", problem.GetProperty("code").GetString());
        Assert.True(problem.GetProperty("errors").EnumerateObject().Any());
        Assert.Equal(before, await client.GetStringAsync("/api/products/1"));
    }

    [LocalPostgresTheory]
    [InlineData(999)]
    [InlineData(-1)]
    public async Task Missing_get_and_put_are_explicit_not_found(int id)
    {
        using var factory = new ProductApiFactory(Database.ConnectionString);
        await factory.Initialize();
        using var client = factory.CreateClient();
        var get = await client.GetAsync($"/api/products/{id}");
        var put = await client.PutAsJsonAsync($"/api/products/{id}", new { name = "p", category = "c", unitPrice = "0", lowStockThreshold = 0 });
        foreach (var response in new[] { get, put })
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("product_not_found", problem.GetProperty("code").GetString());
        }
    }

    [LocalPostgresFact]
    public async Task Foreign_origin_put_is_rejected_without_mutation()
    {
        using var factory = new ProductApiFactory(Database.ConnectionString);
        await factory.Initialize();
        using var client = factory.CreateClient();
        await client.PostAsJsonAsync("/api/products", Valid());
        client.DefaultRequestHeaders.Add("Origin", "https://example.invalid");
        var response = await client.PutAsJsonAsync("/api/products/1", new { name = "Changed", category = "Tools", unitPrice = "0", lowStockThreshold = 0 });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var detail = await client.GetFromJsonAsync<JsonElement>("/api/products/1");
        Assert.Equal("Pen", detail.GetProperty("name").GetString());
    }

    [LocalPostgresFact]
    public async Task Unexpected_detail_error_is_sanitized()
    {
        using var uninitialized = new ProductApiFactory(Database.ConnectionString);
        using var reader = uninitialized.CreateClient();
        var failure = await reader.GetAsync("/api/products/1");
        Assert.Equal(HttpStatusCode.InternalServerError, failure.StatusCode);
        var body = await failure.Content.ReadAsStringAsync();
        Assert.DoesNotContain("42P01", body);
        Assert.DoesNotContain("does not exist", body);
        Assert.DoesNotContain("Host=", body);
        Assert.Contains("unexpected_error", body);
    }

    [Fact]
    public async Task Busy_edit_is_retryable()
    {
        using var factory = new ProductApiFactory(Database.ConnectionString, busy: true);
        using var client = factory.CreateClient();
        var response = await client.PutAsJsonAsync("/api/products/1", new { name = "p", category = "c", unitPrice = "0", lowStockThreshold = 0 });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("database_busy", problem.GetProperty("code").GetString());
    }

    [LocalPostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostgreSQL_write_lock_returns_503_and_preserves_products(bool edit)
    {
        using var factory = new ProductApiFactory(Database.ConnectionString);
        await factory.Initialize();
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/products", Valid())).StatusCode);
        var before = await client.GetStringAsync("/api/products/1");
        await using (var lockDb = Database.Open())
        await using (var owner = new StockPostingSession(lockDb))
        {
            Assert.True(await owner.BeginAsync());
            using var response = edit
                ? await client.PutAsJsonAsync("/api/products/1", new { name = "Changed", category = "Tools", unitPrice = "2", lowStockThreshold = 0 })
                : await client.PostAsJsonAsync("/api/products", Valid("new-sku"));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("database_busy", body.GetProperty("code").GetString());
            Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("traceId").GetString()));
            Assert.DoesNotContain("55P03", body.ToString());
        }
        Assert.Equal(before, await client.GetStringAsync("/api/products/1"));
        await using var check = Database.Open();
        Assert.Single(await check.Products.ToListAsync());
    }

    [LocalPostgresFact]
    public async Task Product_deletion_is_not_supported_and_preserves_the_product()
    {
        using var factory = new ProductApiFactory(Database.ConnectionString);
        await factory.Initialize();
        using var client = factory.CreateClient();
        await client.PostAsJsonAsync("/api/products", Valid());
        var before = await client.GetStringAsync("/api/products/1");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.DeleteAsync("/api/products/1")).StatusCode);
        Assert.Equal(before, await client.GetStringAsync("/api/products/1"));
    }

    private sealed class ProductApiFactory(string connectionString, bool busy = false, IInterceptor? interceptor = null) : PostgresApiFactory(connectionString)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            if (interceptor is not null) builder.ConfigureServices(services =>
                services.AddDbContext<InventoryDbContext>(options => options.AddInterceptors(interceptor)));
            if (busy) builder.ConfigureServices(services =>
            {
                services.RemoveAll<IProductRepository>();
                services.AddScoped<IProductRepository, BusyRepository>();
            });
        }
    }
    private sealed class SynchronizeSkuChecks : DbCommandInterceptor
    {
        private int checks;
        private readonly TaskCompletionSource bothRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command,
            CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("SELECT EXISTS", StringComparison.Ordinal)
                && command.CommandText.Contains("NormalizedSku", StringComparison.Ordinal))
            {
                if (Interlocked.Increment(ref checks) == 2) bothRead.TrySetResult();
                // Both SQL prechecks finish before either request can attempt its insert.
                await bothRead.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            }
            return result;
        }
    }
    private sealed class BusyRepository : IProductRepository
    {
        public Task<Product?> FindAsync(int id, CancellationToken cancellationToken = default) => Task.FromResult<Product?>(Product.Create("Pen", "abc", "Office", 1.25m, 0).Value!);
        public Task<ProductDetails?> GetDetailsAsync(int id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ProductUpdateResult> SaveDetailsAsync(Product product, CancellationToken cancellationToken = default) => Task.FromResult(ProductUpdateResult.Unavailable);
        public Task<bool> SkuExistsAsync(string normalizedSku, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<ProductInsertResult> CreateAsync(Product product, CancellationToken cancellationToken = default) => Task.FromResult(ProductInsertResult.Unavailable);
    }
}
