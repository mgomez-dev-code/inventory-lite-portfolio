using System.Text.Json.Serialization;
using InventoryLite.Api.ErrorHandling;
using InventoryLite.Application.Inventory;
using InventoryLite.Application.Catalog;
using InventoryLite.Application.Stock;
using Microsoft.AspNetCore.Mvc;
using InventoryLite.Infrastructure;
using InventoryLite.Infrastructure.Persistence;
using InventoryLite.Infrastructure.Development;
using Microsoft.EntityFrameworkCore;
using InventoryLite.Api.RateLimiting;
using InventoryLite.Api;

var builder = WebApplication.CreateBuilder(args);
// This local application logs to the console, not the privileged Windows Event Log.
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Services.AddDemoRateLimiting(builder.Configuration);
var browserOrigins = BrowserOrigins.FromConfiguration(builder.Configuration, builder.Environment.IsDevelopment());
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
{
    if (browserOrigins.Length > 0) policy.WithOrigins(browserOrigins);
    policy.WithMethods("GET", "POST", "PUT").WithHeaders("Content-Type").WithExposedHeaders("Retry-After");
}));
builder.Services.AddOptions<DemoDataLimits>().Bind(builder.Configuration.GetSection("DemoDataLimits"))
    .Validate(limits => limits.MaxProducts is >= 1 and <= 100000 && limits.MaxStockMovements is >= 1 and <= 100000,
        "DemoDataLimits counts must be between 1 and 100000.")
    .ValidateOnStart();
builder.Services.AddInfrastructure(builder.Configuration.GetConnectionString("Inventory") ?? "");
builder.Services.AddScoped<InventoryService>();
builder.Services.AddScoped<CatalogService>();
builder.Services.AddScoped<StockMovementService>();
builder.Services.AddSingleton(TimeProvider.System);
if (builder.Environment.IsDevelopment()) builder.Services.AddScoped<DevelopmentDemoSeeder>();
builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
    .ConfigureApiBehaviorOptions(options => options.InvalidModelStateResponseFactory = context =>
    {
        var errors = context.ModelState.Where(entry => entry.Value?.Errors.Count > 0)
            .ToDictionary(entry => entry.Key, _ => new[] { "Provide a valid value of the expected type; unsupported fields are not allowed." });
        var problem = new ValidationProblemDetails(errors)
        {
            Status = 400, Title = "Check the request details.",
            Extensions = { ["code"] = "validation_failed", ["traceId"] = context.HttpContext.TraceIdentifier }
        };
        return new BadRequestObjectResult(problem) { ContentTypes = { "application/problem+json" } };
    });
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
{
    context.ProblemDetails.Extensions.TryAdd("traceId", context.HttpContext.TraceIdentifier);
    context.ProblemDetails.Extensions.TryAdd("code", "http_error");
});
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
// Explicit commands also dispose the host, draining queued console logs before process exit.
await using var app = builder.Build();

// Explicit command only: starting the server never recreates or silently migrates a database.
var seedRequested = args.Contains("--seed-demo", StringComparer.Ordinal);
var initializeRequested = args.Contains("--initialize-database", StringComparer.Ordinal);
if (seedRequested && initializeRequested)
{
    app.Logger.LogError("Run initialization and demo seeding as separate commands.");
    Environment.ExitCode = 2;
    return;
}
if (seedRequested)
{
    if (!app.Environment.IsDevelopment())
    {
        app.Logger.LogError("Demo seeding requires the Development environment; nothing was written.");
        Environment.ExitCode = 2;
        return;
    }
    await using var scope = app.Services.CreateAsyncScope();
    try
    {
        var result = await scope.ServiceProvider.GetRequiredService<DevelopmentDemoSeeder>()
            .SeedAsync(app.Environment.EnvironmentName);
        if (result.Status == DemoSeedStatus.Seeded)
            app.Logger.LogInformation("Demo data committed: {Products} products and {Movements} movements.", result.Products, result.Movements);
        else
        {
            var message = result.Status switch
            {
                DemoSeedStatus.DatabaseNotInitialized => "Initialize the database with migrations before seeding.",
                DemoSeedStatus.NotEmpty => "Demo seeding refused: the database already contains products or movements.",
                DemoSeedStatus.DatabaseBusy => "Demo seeding could not acquire or complete its transaction; try again after other writes finish.",
                _ => "Demo seeding requires the Development environment."
            };
            app.Logger.LogError("{SeedError}", message);
            Environment.ExitCode = 2;
        }
    }
    catch (Exception exception)
    {
        app.Logger.LogError(exception, "Demo seeding failed. Inspect the database before retrying.");
        Environment.ExitCode = 1;
    }
    return;
}
if (initializeRequested)
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Database.MigrateAsync();
    app.Logger.LogInformation("Database migrations applied.");
    return;
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseCors();
app.UseRateLimiter();
app.UseMiddleware<PayloadProtectionMiddleware>();
app.Use(async (context, next) =>
{
    // Preserve same-origin/local writes and permit explicitly configured frontend origins.
    if ((HttpMethods.IsPost(context.Request.Method) || HttpMethods.IsPut(context.Request.Method)) && context.Request.Path.StartsWithSegments("/api")
        && context.Request.Headers.TryGetValue("Origin", out var origin)
        && origin != $"{context.Request.Scheme}://{context.Request.Host}"
        && origin != "http://127.0.0.1:5173"
        && !(origin.Count == 1 && browserOrigins.Contains(origin.ToString(), StringComparer.Ordinal)))
    {
        await Results.Problem(statusCode: 403, title: "This request origin is not allowed.",
            extensions: new Dictionary<string, object?> { ["code"] = "origin_not_allowed" }).ExecuteAsync(context);
        return;
    }
    await next(context);
});
app.MapGet("/ping", () => Results.Ok()).AllowAnonymous();
app.MapControllers();
app.Run();

public partial class Program;
