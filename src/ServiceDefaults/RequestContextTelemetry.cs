using System.Diagnostics;
using MassTransit;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using IDiagnosticContext = Serilog.IDiagnosticContext;
using LogContext = Serilog.Context.LogContext; // MassTransit has a LogContext too
using ShopScale.Contracts;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// Puts the OrderId and UserId a piece of work is about on its log lines and its trace span
/// (DESIGN.md §11, D60), so Grafana can find a checkout's logs ("| OrderId = ...") and traces
/// (TraceQL { span.order.id = "..." }) across all services.
/// </summary>
public static class RequestContextTelemetry
{
    // Log property names (Serilog / Loki) and span attribute names (OpenTelemetry / Tempo).
    public const string OrderIdProperty = "OrderId";
    public const string UserIdProperty = "UserId";
    public const string OrderIdTag = "order.id";
    public const string UserIdTag = "user.id";

    /// <summary>Tags the current span with an order id, e.g. right after checkout created the order.</summary>
    public static void TagOrder(Guid orderId) => Activity.Current?.SetTag(OrderIdTag, orderId.ToString());

    /// <summary>
    /// HTTP side: UserId from the access token's "sub", OrderId from an {orderId} route value.
    /// Call after UseAuthentication(), so the token has been read.
    /// </summary>
    public static IApplicationBuilder UseRequestContextTelemetry(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            var userId = context.User.FindFirst("sub")?.Value;
            var orderId = context.GetRouteValue("orderId") as string;

            if (userId is not null)
                Activity.Current?.SetTag(UserIdTag, userId);
            if (orderId is not null)
                Activity.Current?.SetTag(OrderIdTag, orderId);

            // The request summary line ("HTTP GET ... responded 200") is written by Serilog's
            // request logging after this middleware has finished, so hand the values to it too.
            var summary = context.RequestServices.GetService<IDiagnosticContext>();
            if (userId is not null)
                summary?.Set(UserIdProperty, userId);
            if (orderId is not null)
                summary?.Set(OrderIdProperty, orderId);

            // LogContext: every log line written while this request runs carries the properties.
            using (userId is null ? null : LogContext.PushProperty(UserIdProperty, userId))
            using (orderId is null ? null : LogContext.PushProperty(OrderIdProperty, orderId))
            {
                await next(context);
            }
        });
}

/// <summary>
/// Messaging side, added to every endpoint by AddMessaging (D60):
///  - an order message's OrderId goes on every log line and on the span while it's handled;
///  - one summary line per handled message ("Handled ReserveStock in 3.2 ms"), the messaging
///    counterpart of the request summary line, so each service shows up when searching by OrderId.
/// MassTransit creates one filter per message type T and resolves it from the message's scope.
/// Failures aren't logged here: MassTransit logs them after the retries.
/// </summary>
public class OrderContextConsumeFilter<T>(ILoggerFactory loggers) : IFilter<ConsumeContext<T>> where T : class
{
    private readonly ILogger _logger = loggers.CreateLogger("ShopScale.Messaging");

    public async Task Send(ConsumeContext<T> context, IPipe<ConsumeContext<T>> next)
    {
        var order = context.Message as IOrderMessage;
        if (order is not null)
            Activity.Current?.SetTag(RequestContextTelemetry.OrderIdTag, order.OrderId.ToString());

        using (order is null ? null : LogContext.PushProperty(RequestContextTelemetry.OrderIdProperty, order.OrderId.ToString()))
        {
            var started = Stopwatch.GetTimestamp();
            await next.Send(context);
            _logger.LogInformation("Handled {MessageType} in {Elapsed:0.0} ms",
                typeof(T).Name, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }

    public void Probe(ProbeContext context) => context.CreateFilterScope("orderContext");
}
