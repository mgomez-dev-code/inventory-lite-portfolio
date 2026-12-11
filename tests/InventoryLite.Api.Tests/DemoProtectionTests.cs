using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using InventoryLite.Api;
using InventoryLite.Application;
using InventoryLite.Application.Catalog;
using InventoryLite.Application.Repositories;
using InventoryLite.Domain.Products;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace InventoryLite.Api.Tests;

public sealed class DemoProtectionTests
{
    [Theory]
    [InlineData("name", 120)]
    [InlineData("sku", 64)]
    [InlineData("category", 80)]
    [InlineData("description", 1000)]
    public async Task Oversized_product_fields_are_rejected_before_repository_access(string field, int maximum)
    {
        using var factory = new Factory();
        using var client = factory.CreateClient();
        var request = ProductBody();
        request[field] = new string('x', maximum + 1);
        await AssertProblem(await client.PostAsJsonAsync("/api/products", request), 400, "validation_failed");
        if (field != "sku")
        {
            request.Remove("sku");
            await AssertProblem(await client.PutAsJsonAsync("/api/products/1", request), 400, "validation_failed");
        }
        Assert.Equal(0, factory.Repository.Calls);
    }

    [Theory]
    [InlineData("note", 500)]
    public async Task Oversized_movement_fields_are_rejected_before_database_access(string field, int maximum)
    {
        using var factory = new Factory();
        using var client = factory.CreateClient();
        var request = new Dictionary<string, object?> { ["type"] = "StockIn", ["quantity"] = 1, ["note"] = null };
        request[field] = new string('x', maximum + 1);
        await AssertProblem(await client.PostAsJsonAsync("/api/products/1/movements", request), 400, "validation_failed");
        Assert.Equal(0, factory.Repository.Calls);
    }

    [Fact]
    public async Task Maximum_product_text_lengths_preserve_success_response()
    {
        using var factory = new Factory();
        using var client = factory.CreateClient();
        var body = ProductBody();
        body["name"] = new string('n', 120);
        body["sku"] = new string('s', 64);
        body["category"] = new string('c', 80);
        body["description"] = new string('d', 1000);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/products", body)).StatusCode);
        Assert.Equal(2, factory.Repository.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Oversized_bodies_are_rejected_with_or_without_content_length(bool unknownLength)
    {
        using var factory = new Factory();
        using var client = factory.CreateClient();
        using HttpContent content = unknownLength
            ? new UnknownLengthContent(new byte[PayloadProtectionMiddleware.MaximumBytes + 1])
            : new ByteArrayContent(new byte[PayloadProtectionMiddleware.MaximumBytes + 1]);
        content.Headers.ContentType = new("application/json");
        await AssertProblem(await client.PostAsync("/api/products", content), 413, "payload_too_large");
        Assert.Equal(0, factory.Repository.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Body_at_exact_byte_limit_is_allowed(bool unknownLength)
    {
        using var factory = new Factory();
        using var client = factory.CreateClient();
        var json = JsonSerializer.Serialize(ProductBody());
        var bytes = Encoding.UTF8.GetBytes(json.PadRight(PayloadProtectionMiddleware.MaximumBytes));
        using HttpContent content = unknownLength ? new UnknownLengthContent(bytes) : new ByteArrayContent(bytes);
        content.Headers.ContentType = new("application/json");
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsync("/api/products", content)).StatusCode);
    }

    [Theory]
    [InlineData(DemoCapacityResource.Products, "demo_product_limit_reached")]
    [InlineData(DemoCapacityResource.StockMovements, "demo_movement_limit_reached")]
    public async Task Capacity_errors_are_consistent_conflict_problem_details(DemoCapacityResource resource, string code)
    {
        using var factory = new Factory();
        factory.Repository.Capacity = resource;
        using var client = factory.CreateClient();
        await AssertProblem(await client.PostAsJsonAsync("/api/products", ProductBody()), 409, code);
    }

    [Theory]
    [InlineData("MaxProducts", "0")]
    [InlineData("MaxStockMovements", "-1")]
    public void Invalid_count_configuration_prevents_startup(string key, string value)
    {
        using var factory = new Factory(key, value);
        Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
    }

    private static Dictionary<string, object?> ProductBody() => new()
    {
        ["name"] = "Pen", ["sku"] = "PEN", ["category"] = "Office", ["unitPrice"] = "1.25",
        ["lowStockThreshold"] = 0, ["description"] = null
    };

    private static async Task AssertProblem(HttpResponseMessage response, int status, string code)
    {
        using (response)
        {
            Assert.Equal((HttpStatusCode)status, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(code, json.RootElement.GetProperty("code").GetString());
            Assert.False(string.IsNullOrEmpty(json.RootElement.GetProperty("traceId").GetString()));
        }
    }

    private sealed class Factory(string? invalidKey = null, string value = "") : WebApplicationFactory<Program>
    {
        public ProductRepository Repository { get; } = new();
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Inventory", "Host=127.0.0.1;Port=1;Database=unused;Username=unused");
            builder.UseSetting("DemoDataLimits:MaxProducts", "200");
            builder.UseSetting("DemoDataLimits:MaxStockMovements", "2000");
            if (invalidKey is not null) builder.UseSetting("DemoDataLimits:" + invalidKey, value);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IProductRepository>();
                services.AddSingleton<IProductRepository>(Repository);
            });
        }
    }

    private sealed class ProductRepository : IProductRepository
    {
        public int Calls { get; private set; }
        public DemoCapacityResource? Capacity { get; set; }
        public Task<bool> SkuExistsAsync(string normalizedSku, CancellationToken cancellationToken = default)
        { Calls++; return Task.FromResult(false); }
        public Task<ProductInsertResult> CreateAsync(Product product, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (Capacity is { } resource) throw new DemoCapacityException(resource);
            return Task.FromResult(ProductInsertResult.Created);
        }
        public Task<Product?> FindAsync(int id, CancellationToken cancellationToken = default)
        { Calls++; throw new InvalidOperationException("Validation must precede repository access."); }
        public Task<ProductDetails?> GetDetailsAsync(int id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ProductUpdateResult> SaveDetailsAsync(Product product, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class UnknownLengthContent(byte[] bytes) : HttpContent
    {
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(bytes).AsTask();
    }
}
