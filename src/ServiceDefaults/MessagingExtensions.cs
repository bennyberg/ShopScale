using MassTransit;
using MassTransit.Logging;
using MassTransit.Monitoring;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// RabbitMQ + MassTransit 8 setup shared by every service that sends or receives messages
/// (DESIGN.md D3, D44). The reliability rules from §9 live here, in one place:
///
///  - Transactional outbox (§9.1): messages published while handling a request or a message are
///    saved in the service's own database, in the same transaction as the data change, and sent
///    to RabbitMQ afterwards by a background worker. No "saved the order but lost the event".
///  - Inbox (§9.1, §9.2): each consumed MessageId is recorded, so a redelivered duplicate is skipped.
///  - Retries (§9.3): 3 immediate retries, then delayed redelivery after 5 s, 30 s and 2 min,
///    then the message goes to the endpoint's "_error" queue. Never retried forever.
///  - Delayed messages use RabbitMQ's delayed-exchange plugin (D45), also used by saga timeouts.
///  - Tracing: a message continues the trace of whatever sent it (§11).
///
/// Configuration: ConnectionStrings:RabbitMq, e.g. amqp://user:pass@rabbitmq:5672
/// </summary>
public static class MessagingExtensions
{
    public const string ConnectionStringName = "RabbitMq";

    /// <summary>Messaging with the EF Core outbox and inbox in <typeparamref name="TDbContext"/>.</summary>
    /// <param name="serviceName">Prefix for this service's queue names, e.g. "order" → "order-product-catalog".</param>
    public static TBuilder AddMessaging<TBuilder, TDbContext>(
        this TBuilder builder, string serviceName, Action<IBusRegistrationConfigurator>? configure = null)
        where TBuilder : IHostApplicationBuilder
        where TDbContext : DbContext
    {
        return builder.AddMessagingCore(serviceName, bus =>
        {
            bus.AddEntityFrameworkOutbox<TDbContext>(outbox =>
            {
                outbox.UsePostgres();
                // Publishing from controllers (outside a consumer) also goes through the outbox.
                outbox.UseBusOutbox();
                outbox.QueryDelay = TimeSpan.FromSeconds(1);
            });

            // Every consumer endpoint gets the inbox (deduplication) + outbox (its own outgoing messages).
            bus.AddConfigureEndpointsCallback((context, _, endpoint) =>
                endpoint.UseEntityFrameworkOutbox<TDbContext>(context));

            configure?.Invoke(bus);
        });
    }

    private static TBuilder AddMessagingCore<TBuilder>(
        this TBuilder builder, string serviceName, Action<IBusRegistrationConfigurator> configure)
        where TBuilder : IHostApplicationBuilder
    {
        var connectionString = builder.Configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is missing.");

        builder.Services.AddMassTransit(bus =>
        {
            // Queue names: kebab-case, prefixed with the service, e.g. "order-product-catalog".
            bus.SetEndpointNameFormatter(new KebabCaseEndpointNameFormatter(serviceName, includeNamespace: false));

            configure(bus);

            bus.UsingRabbitMq((context, rabbit) =>
            {
                rabbit.Host(new Uri(connectionString));

                // Delayed messages via the rabbitmq_delayed_message_exchange plugin (D45).
                rabbit.UseDelayedMessageScheduler();

                // Order matters: the outer filter (delayed redelivery) only kicks in
                // after the inner one (immediate retries) has given up.
                rabbit.UseDelayedRedelivery(r => r.Intervals(
                    TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2)));
                rabbit.UseMessageRetry(r => r.Immediate(3));

                rabbit.ConfigureEndpoints(context);
            });
        });

        // MassTransit's traces and metrics, exported with everything else (§11).
        builder.Services.AddOpenTelemetry()
            .WithTracing(tracing => tracing.AddSource(DiagnosticHeaders.DefaultListenerName))
            .WithMetrics(metrics => metrics.AddMeter(InstrumentationOptions.MeterName));

        return builder;
    }
}
