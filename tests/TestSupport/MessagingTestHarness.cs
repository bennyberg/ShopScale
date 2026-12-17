using MassTransit;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace ShopScale.Testing;

public static class MessagingTestHarness
{
    /// <summary>
    /// Swaps RabbitMQ for MassTransit's in-memory transport and keeps the app's own consumers and
    /// outbox setup. Tests then ask <see cref="ITestHarness"/> what was published or consumed.
    /// </summary>
    public static IServiceCollection AddShopScaleTestHarness(this IServiceCollection services)
    {
        services.AddMassTransitTestHarness();
        // The outbox sends after the database commit, polled every second (D44), so give the
        // harness more than its default ~1 s of "nothing happening" before it gives up waiting.
        services.Configure<TestHarnessOptions>(o =>
        {
            o.TestInactivityTimeout = TimeSpan.FromSeconds(10);
            o.TestTimeout = TimeSpan.FromSeconds(30);
        });
        return services;
    }
}
