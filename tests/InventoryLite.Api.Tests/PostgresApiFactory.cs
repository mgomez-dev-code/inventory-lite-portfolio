using InventoryLite.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace InventoryLite.Api.Tests;

// Each xUnit test instance owns a database. Hosts can restart against that database
// without owning its cleanup; test-scope disposal happens after all hosts close.
public abstract class PostgresApiTestBase : IAsyncLifetime
{
    protected LocalPostgresDatabase Database { get; } = new(
        Environment.GetEnvironmentVariable(LocalPostgresDatabase.ConnectionVariable)
        ?? "Host=127.0.0.1;Database=postgres;Username=unused");

    public Task InitializeAsync() => string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(LocalPostgresDatabase.ConnectionVariable))
        ? Task.CompletedTask : Database.CreateAsync();

    public Task DisposeAsync() => Database.DisposeAsync().AsTask();
}

public class PostgresApiFactory(string connectionString) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Inventory", connectionString);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<InventoryDbContext>>();
            services.AddDbContext<InventoryDbContext>(options => options.UseNpgsql(connectionString));
        });
    }

    public async Task Initialize()
    {
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Database.MigrateAsync();
    }
}
