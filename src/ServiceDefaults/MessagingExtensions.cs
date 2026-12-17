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
///  - Tracing: a message continues the trace of whatever sent it (§11), and an order message's
///    OrderId is added to its logs and span (D60).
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
                // Read Committed, not MassTransit's default Repeatable Read: a message that waits
                // for a row lock (the saga's, D50) then continues with the fresh row instead of
                // failing with "could not serialize access". Consumers guard their own updates
                // with xmin tokens or primary keys.
                outbox.IsolationLevel = System.Data.IsolationLevel.ReadCommitted;
            });

            bus.AddConfigureEndpointsCallback((context, _, endpoint) =>
            {
                // OrderId on log lines and spans while an order message is handled (D60).
                endpoint.UseConsumeFilter(typeof(OrderContextConsumeFilter<>), context);
                // 3 immediate retries, each a fresh attempt with its own transaction. Set per endpoint
                // (not on the transport) so it sits in front of the outbox, and applies in tests too.
                endpoint.UseMessageRetry(r => r.Immediate(3));
                // Inbox (deduplication) + outbox (the consumer's own outgoing messages).
                endpoint.UseEntityFrameworkOutbox<TDbContext>(context);
            });

            configure?.Invoke(bus);
        });
    }

    /// <summary>
    /// Messaging for a service without a relational database (Cart): no outbox or inbox, so its
    /// consumers must make repeated messages harmless themselves (D55), and it shouldn't publish
    /// as part of a data change.
    /// </summary>
    public static TBuilder AddMessaging<TBuilder>(
        this TBuilder builder, string serviceName, Action<IBusRegistrationConfigurator>? configure = null)
        where TBuilder : IHostApplicationBuilder
    {
        return builder.AddMessagingCore(serviceName, bus =>
        {
            bus.AddConfigureEndpointsCallback((context, _, endpoint) =>
            {
                endpoint.UseConsumeFilter(typeof(OrderContextConsumeFilter<>), context);
                endpoint.UseMessageRetry(r => r.Immediate(3));
            });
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

            // IMessageScheduler for code that schedules messages; sagas use the bus setting below.
            bus.AddDelayedMessageScheduler();

            configure(bus);

            bus.UsingRabbitMq((context, rabbit) =>
            {
                rabbit.Host(new Uri(connectionString));

                // IOrderMessage is only a marker (D60): don't create a RabbitMQ exchange for it.
                rabbit.Publish<ShopScale.Contracts.IOrderMessage>(p => p.Exclude = true);

                // Delayed messages via the rabbitmq_delayed_message_exchange plugin (D45).
                rabbit.UseDelayedMessageScheduler();

                // Once the immediate retries (per endpoint, above) have given up: try again later,
                // then the message goes to the endpoint's "_error" queue.
                rabbit.UseDelayedRedelivery(r => r.Intervals(
                    TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2)));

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
