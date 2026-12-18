using Microsoft.EntityFrameworkCore;
using Npgsql;
using OpenTelemetry.Trace;
using MassTransit;
using ShopScale.OrderService.Catalog;
using ShopScale.OrderService.Checkout.Saga;
using ShopScale.OrderService.Checkout;
using ShopScale.OrderService.Data;

var builder = WebApplication.CreateBuilder(args);

// Shared setup from src/ServiceDefaults: Serilog, OpenTelemetry, health checks, HttpClient defaults
// (service discovery + retries/timeouts on every HttpClient).
builder.AddServiceDefaults();
builder.AddJwtAuthentication();

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddDbContext<OrderDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("OrderDb")));
builder.Services.AddOpenTelemetry()
    .WithTracing(tracing => tracing.AddNpgsql())
    .WithMetrics(metrics => metrics.AddMeter(CheckoutMetrics.MeterName)); // checkout metrics (D62)
builder.Services.AddSingleton<CheckoutMetrics>();
builder.Services.AddSingleton<CheckoutStateSampler>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<CheckoutStateSampler>());
builder.Services.AddHealthChecks().AddDbContextCheck<OrderDbContext>("database");

// RabbitMQ + outbox/inbox (ServiceDefaults). Product's events keep the local price catalog
// up to date (queue "order-product-catalog"); the checkout saga runs on "order-checkout-state".
builder.Services.Configure<CheckoutOptions>(builder.Configuration.GetSection(CheckoutOptions.SectionName));
builder.AddMessaging<WebApplicationBuilder, OrderDbContext>("order", bus =>
{
    bus.AddConsumer<ProductCatalogConsumer>();

    // The checkout saga (§7). Its rows live in OrderDbContext, so a step's saga row, order changes
    // and outgoing messages commit together. Pessimistic: the row is locked while a message is
    // handled, so two messages for one order never run at the same time (D50).
    bus.AddSagaStateMachine<CheckoutStateMachine, CheckoutState>()
        .EntityFrameworkRepository(r =>
        {
            r.ConcurrencyMode = ConcurrencyMode.Pessimistic;
            r.IsolationLevel = System.Data.IsolationLevel.ReadCommitted; // see AddMessaging
            r.ExistingDbContext<OrderDbContext>();
            r.UsePostgres();
        });
});

// The one remaining sync call (§9.6). "http://cart" is a logical name: service discovery
// turns it into a real URL (Aspire injects it; appsettings.Development.json has a fallback).
builder.Services.Configure<InternalApiOptions>(builder.Configuration.GetSection(InternalApiOptions.SectionName));
builder.Services.AddHttpClient<ICartClient, HttpCartClient>(http => http.BaseAddress = new Uri("http://cart"));
builder.Services.AddScoped<IProductPriceSource, ProjectionPriceSource>();
builder.Services.AddScoped<CheckoutService>();

var app = builder.Build();

app.UseServiceDefaults();   // request logging + /health/live and /health/ready
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
    app.MapOpenApi();

// Apply migrations (and seed) at startup when enabled: Development and Docker Compose turn it on
// (D39). EF Core takes a database lock while migrating, so parallel replicas are safe.
if (app.Configuration.GetValue("Database:MigrateOnStartup", false))
    await DatabaseInitializer.InitializeAsync(app.Services);

app.UseAuthentication();
app.UseRequestContextTelemetry(); // UserId (and OrderId from the route) on logs and spans (D60)
app.UseAuthorization();
app.MapControllers();

app.Run();

// Visible to the test project (WebApplicationFactory<Program>).
public partial class Program;
