using System.Net;
using InventoryLite.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace InventoryLite.Api.Tests;

public sealed class BrowserOriginTests
{
    private const string Allowed = "https://inventory.example";

    [Theory]
    [InlineData("POST", Allowed, true)]
    [InlineData("PUT", Allowed, true)]
    [InlineData("POST", "http://localhost", true)]
    [InlineData("PUT", "http://127.0.0.1:5173", true)]
    [InlineData("POST", null, true)]
    [InlineData("PUT", "https://evil.example", false)]
    [InlineData("POST", "https://inventory.example.evil.example", false)]
    [InlineData("POST", "http://inventory.example", false)]
    [InlineData("PUT", "https://inventory.example:444", false)]
    [InlineData("POST", "null", false)]
    public async Task Write_origin_is_checked_before_controller_access(string method, string? origin, bool allowed)
    {
        using var factory = new Factory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), "/api/products");
        if (origin is not null) request.Headers.Add("Origin", origin);
        request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        using var response = await client.SendAsync(request);
        // Invalid JSON model: POST reaches validation (400), PUT has no matching route (405).
        Assert.Equal(allowed ? (method == "POST" ? HttpStatusCode.BadRequest : HttpStatusCode.MethodNotAllowed) : HttpStatusCode.Forbidden, response.StatusCode);
        if (!allowed) Assert.Contains("origin_not_allowed", await response.Content.ReadAsStringAsync());
        Assert.Equal(origin == Allowed, response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Theory]
    [InlineData(Allowed, "POST", "content-type", true)]
    [InlineData(Allowed, "PUT", "content-type", true)]
    [InlineData(Allowed, "GET", "", true)]
    [InlineData("https://evil.example", "POST", "content-type", false)]
    [InlineData("null", "PUT", "content-type", false)]
    public async Task Preflight_only_grants_the_configured_origin(string origin, string method, string headers, bool allowed)
    {
        using var factory = new Factory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/products");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", method);
        if (headers.Length > 0) request.Headers.Add("Access-Control-Request-Headers", headers);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(allowed, response.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
        if (allowed)
        {
            Assert.Equal(Allowed, Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
            Assert.Contains(method, string.Join(",", response.Headers.GetValues("Access-Control-Allow-Methods")));
            Assert.DoesNotContain("DELETE", string.Join(",", response.Headers.GetValues("Access-Control-Allow-Methods")));
            Assert.Equal("Content-Type", Assert.Single(response.Headers.GetValues("Access-Control-Allow-Headers")));
        }
    }

    [Fact]
    public async Task Multiple_origin_values_cannot_bypass_write_validation()
    {
        using var factory = new Factory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/products");
        request.Headers.Add("Origin", new[] { Allowed, "https://evil.example" });
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Theory]
    [InlineData(Allowed, true)]
    [InlineData("https://evil.example", false)]
    public async Task Read_responses_only_expose_headers_to_approved_origins(string origin, bool allowed)
    {
        using var factory = new Factory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/missing");
        request.Headers.Add("Origin", origin);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(allowed, response.Headers.Contains("Access-Control-Allow-Origin"));
        if (allowed) Assert.Equal("Retry-After", Assert.Single(response.Headers.GetValues("Access-Control-Expose-Headers")));
    }

    [Fact]
    public async Task Preflight_does_not_grant_unapproved_methods_or_headers()
    {
        using var factory = new Factory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/products");
        request.Headers.Add("Origin", Allowed);
        request.Headers.Add("Access-Control-Request-Method", "DELETE");
        request.Headers.Add("Access-Control-Request-Headers", "x-custom-header");
        using var response = await client.SendAsync(request);
        Assert.DoesNotContain("DELETE", string.Join(",", response.Headers.GetValues("Access-Control-Allow-Methods")));
        Assert.DoesNotContain("x-custom-header", string.Join(",", response.Headers.GetValues("Access-Control-Allow-Headers")));
    }

    [Fact]
    public async Task Empty_configuration_does_not_grant_cross_origin_access()
    {
        using var factory = new Factory(configureOrigin: false);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/products");
        request.Headers.Add("Origin", Allowed);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Theory]
    [InlineData("*")]
    [InlineData("https://*.example")]
    [InlineData("https://inventory.example/")]
    [InlineData("https://inventory.example/path")]
    [InlineData("https://inventory.example?x=1")]
    [InlineData("https://user@inventory.example")]
    [InlineData("null")]
    public void Invalid_origins_prevent_startup(string origin)
    {
        using var factory = new Factory(origin);
        Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
    }

    [Fact]
    public void Development_includes_local_vite_origin_only_implicitly_in_development()
    {
        var configuration = new ConfigurationBuilder().Build();
        Assert.Empty(BrowserOrigins.FromConfiguration(configuration, false));
        Assert.Equal(["http://127.0.0.1:5173"], BrowserOrigins.FromConfiguration(configuration, true));
    }

    private sealed class Factory(string origin = Allowed, bool configureOrigin = true) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Inventory", "Host=127.0.0.1;Port=1;Database=unused;Username=unused");
            if (configureOrigin) builder.UseSetting("Cors:AllowedOrigins:0", origin);
        }
    }
}
