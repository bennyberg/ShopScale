using Microsoft.EntityFrameworkCore;
using Npgsql;
using OpenTelemetry.Trace;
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
builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing.AddNpgsql());
builder.Services.AddHealthChecks().AddDbContextCheck<OrderDbContext>("database");

// Outgoing calls. "http://cart" / "http://product" are logical names: service discovery
// turns them into real URLs (Aspire injects them; appsettings.Development.json has fallbacks).
builder.Services.Configure<InternalApiOptions>(builder.Configuration.GetSection(InternalApiOptions.SectionName));
builder.Services.AddHttpClient<ICartClient, HttpCartClient>(http => http.BaseAddress = new Uri("http://cart"));
builder.Services.AddHttpClient<IProductPriceSource, HttpProductPriceSource>(http => http.BaseAddress = new Uri("http://product"));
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
app.UseAuthorization();
app.MapControllers();

app.Run();

// Visible to the test project (WebApplicationFactory<Program>).
public partial class Program;
