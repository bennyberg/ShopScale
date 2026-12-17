using Microsoft.EntityFrameworkCore;
using Npgsql;
using OpenTelemetry.Trace;
using ShopScale.Contracts.Payments;
using ShopScale.PaymentService.Data;
using ShopScale.PaymentService.Gateway;
using ShopScale.PaymentService.Payments;
using Stripe;

var builder = WebApplication.CreateBuilder(args);

// Shared setup from src/ServiceDefaults: Serilog, OpenTelemetry, health checks, JWT validation.
builder.AddServiceDefaults();
builder.AddJwtAuthentication();

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddDbContext<PaymentDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("PaymentDb")));
builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing.AddNpgsql());
builder.Services.AddHealthChecks().AddDbContextCheck<PaymentDbContext>("database");

// Stripe when a secret key is configured, otherwise the fake gateway (D53).
var stripeSection = builder.Configuration.GetSection(StripeOptions.SectionName);
builder.Services.AddOptions<StripeOptions>()
    .Bind(stripeSection)
    .Validate(o => !o.Enabled || !string.IsNullOrWhiteSpace(o.WebhookSecret),
        "Stripe:WebhookSecret is required when Stripe:SecretKey is set.")
    .Validate(o => !o.Enabled || o.SecretKey!.StartsWith("sk_test_", StringComparison.Ordinal),
        "Only Stripe test-mode keys (sk_test_...) are allowed.")
    .ValidateOnStart();
var stripeOptions = stripeSection.Get<StripeOptions>() ?? new StripeOptions();
if (stripeOptions.Enabled)
{
    builder.Services.AddSingleton<IStripeClient>(new StripeClient(stripeOptions.SecretKey));
    builder.Services.AddScoped<IPaymentGateway, StripePaymentGateway>();
}
else
{
    builder.Services.AddSingleton<IPaymentGateway, FakePaymentGateway>();
}
builder.Services.AddScoped<PaymentOutcomes>();

// RabbitMQ + outbox/inbox (ServiceDefaults). The saga's payment commands arrive on "payment-commands".
builder.AddMessaging<WebApplicationBuilder, PaymentDbContext>("payment", bus =>
    bus.AddConsumer<PaymentCommandsConsumer>().Endpoint(e => e.Name = PaymentQueue.Name));

var app = builder.Build();

app.Logger.LogInformation("Payment gateway: {Gateway}", stripeOptions.Enabled ? "Stripe (test mode)" : "fake (no Stripe keys configured)");

app.UseServiceDefaults();   // request logging + /health/live and /health/ready
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
    app.MapOpenApi();

// Apply migrations at startup when enabled: Development and Docker Compose turn it on (D39).
if (app.Configuration.GetValue("Database:MigrateOnStartup", false))
    await DatabaseInitializer.InitializeAsync(app.Services);

app.UseAuthentication();
app.UseRequestContextTelemetry(); // UserId (and OrderId from the route) on logs and spans (D60)
app.UseAuthorization();
app.MapControllers();

app.Run();

// Visible to the test project (WebApplicationFactory<Program>).
public partial class Program;
