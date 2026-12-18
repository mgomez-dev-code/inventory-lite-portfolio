using System.Net;
using InventoryLite.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace InventoryLite.Api.Tests;

public sealed class PingEndpointTests
{
    [Fact]
    public async Task Ping_returns_ok_anonymously_without_resolving_database_context()
    {
        using var factory = new Factory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/ping");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, factory.DatabaseContextResolutions);
        var endpoint = Assert.Single(factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>(), endpoint => endpoint.RoutePattern.RawText == "/ping");
        Assert.NotNull(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
    }

    private sealed class Factory : WebApplicationFactory<Program>
    {
        public int DatabaseContextResolutions { get; private set; }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Inventory",
                "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Timeout=1");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<InventoryDbContext>();
                services.AddScoped<InventoryDbContext>(_ =>
                {
                    DatabaseContextResolutions++;
                    throw new InvalidOperationException("Ping must not resolve the database context.");
                });
            });
        }
    }
}
