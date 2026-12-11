using InventoryLite.Application.Repositories;
using InventoryLite.Application.Stock;
using InventoryLite.Infrastructure.Persistence;
using InventoryLite.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace InventoryLite.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Configure ConnectionStrings:Inventory with a PostgreSQL connection string.");
        try
        {
            var connection = new Npgsql.NpgsqlConnectionStringBuilder(connectionString);
            if (string.IsNullOrWhiteSpace(connection.Host) || string.IsNullOrWhiteSpace(connection.Database))
                throw new ArgumentException();
        }
        catch (ArgumentException)
        {
            // Do not include parser exceptions, which can contain configuration values.
            throw new InvalidOperationException("ConnectionStrings:Inventory must specify a valid PostgreSQL host and database.");
        }
        services.AddDbContext<InventoryDbContext>(options => options.UseNpgsql(connectionString));
        services.AddScoped<IInventoryReadRepository, EfInventoryReadRepository>();
        services.AddScoped<IProductRepository, EfProductRepository>();
        services.AddScoped<IStockMovementRepository, EfStockMovementRepository>();
        services.AddScoped<IStockPostingSession, StockPostingSession>();
        return services;
    }
}
