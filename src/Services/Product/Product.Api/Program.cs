using ShopScale.Contracts.Stock;
using ShopScale.ProductService.Stock;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OpenTelemetry.Trace;
using ShopScale.ProductService.Data;

var builder = WebApplication.CreateBuilder(args);

// Shared setup from src/ServiceDefaults: Serilog, OpenTelemetry, health checks, HttpClient defaults.
builder.AddServiceDefaults();
// Validates JWTs issued by the User service (keys fetched from Auth:Authority) + "admin" policy.
builder.AddJwtAuthentication();

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddDbContext<ProductDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("ProductDb")));
builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing.AddNpgsql());
builder.Services.AddHealthChecks().AddDbContextCheck<ProductDbContext>("database");

// RabbitMQ + outbox/inbox (ServiceDefaults). Product publishes product events and handles the
// checkout saga's stock commands on queue "product-stock" (D51).
builder.AddMessaging<WebApplicationBuilder, ProductDbContext>("product", bus =>
    bus.AddConsumer<StockConsumer>().Endpoint(e => e.Name = StockQueue.Name));

var app = builder.Build();

app.UseServiceDefaults();   // request logging + /health/live and /health/ready
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
    app.MapOpenApi();

// Apply migrations (and seed) at startup when enabled: Development and Docker Compose turn it on
// (D39). EF Core takes a database lock while migrating, so parallel replicas are safe.
if (app.Configuration.GetValue("Database:MigrateOnStartup", false))
    await DatabaseInitializer.InitializeAsync(
        app.Services, app.Configuration.GetValue("SeedSampleData", false), app.Logger);

app.UseAuthentication();
app.UseRequestContextTelemetry(); // UserId (and OrderId from the route) on logs and spans (D60)
app.UseAuthorization();
app.MapControllers();

app.Run();

// Visible to the test project (WebApplicationFactory<Program>).
public partial class Program;
