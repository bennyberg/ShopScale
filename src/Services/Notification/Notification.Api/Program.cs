using Microsoft.EntityFrameworkCore;
using Npgsql;
using OpenTelemetry.Trace;
using ShopScale.NotificationService.Contacts;
using ShopScale.NotificationService.Data;
using ShopScale.NotificationService.Notifications;
using ShopScale.NotificationService.Senders;

var builder = WebApplication.CreateBuilder(args);

// Shared setup from src/ServiceDefaults: Serilog, OpenTelemetry, health checks.
// No public API and no JWTs (DESIGN.md §6.6): this service only reacts to messages.
builder.AddServiceDefaults();

builder.Services.AddProblemDetails();
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddDbContext<NotificationDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("NotificationDb")));
builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing.AddNpgsql());
builder.Services.AddHealthChecks().AddDbContextCheck<NotificationDbContext>("database");

// Senders behind interfaces (§6.6): SMTP (Mailpit locally) for email, the log for SMS (D58).
builder.Services.AddOptions<SmtpOptions>()
    .Bind(builder.Configuration.GetSection(SmtpOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
builder.Services.AddSingleton<ISmsSender, LoggingSmsSender>();

// RabbitMQ + outbox/inbox (ServiceDefaults). Queues: notification-user-contacts,
// notification-order-notifications. A missing contact is retried with delays (§6.6).
builder.AddMessaging<WebApplicationBuilder, NotificationDbContext>("notification", bus =>
{
    bus.AddConsumer<UserContactsConsumer>();
    bus.AddConsumer<OrderNotificationsConsumer>();
});

var app = builder.Build();

app.UseServiceDefaults();   // request logging + /health/live and /health/ready
app.UseExceptionHandler();
app.UseStatusCodePages();

// Apply migrations at startup when enabled: Development and Docker Compose turn it on (D39).
if (app.Configuration.GetValue("Database:MigrateOnStartup", false))
    await DatabaseInitializer.InitializeAsync(app.Services);

app.Run();

// Visible to the test project (WebApplicationFactory<Program>).
public partial class Program;
