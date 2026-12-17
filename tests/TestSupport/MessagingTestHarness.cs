using MassTransit;
using MassTransit.Testing;
using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ShopScale.Testing;

public static class MessagingTestHarness
{
    /// <summary>
    /// Swaps RabbitMQ for MassTransit's in-memory transport and keeps the app's own consumers and
    /// outbox setup. Tests then ask <see cref="ITestHarness"/> what was published or consumed.
    /// </summary>
    /// <param name="configure">Extra test-only consumers, e.g. a stand-in for another service.</param>
    public static IServiceCollection AddShopScaleTestHarness(
        this IServiceCollection services, Action<IBusRegistrationConfigurator>? configure = null)
    {
        services.AddMassTransitTestHarness(bus => configure?.Invoke(bus));
        // The outbox sends after the database commit, polled every second (D44), so give the
        // harness more than its default ~1 s of "nothing happening" before it gives up waiting.
        services.Configure<TestHarnessOptions>(o =>
        {
            o.TestInactivityTimeout = TimeSpan.FromSeconds(10);
            o.TestTimeout = TimeSpan.FromSeconds(30);
        });
        return services;
    }

    // The harness's own waits (Consumed.Any, SelectAsync...) stop waiting for good once the harness
    // has been idle for its inactivity timeout, e.g. after a test that checks nothing was published.
    // Later tests in the same app would then see "not found" immediately. These helpers poll with
    // their own deadline instead, so test order doesn't matter.

    /// <summary>Waits until a consumer in this app received a matching message, and returns it.</summary>
    public static Task<T> ConsumedAsync<T>(this ITestHarness harness, Func<T, bool> match) where T : class =>
        PollAsync(() => harness.Consumed.Select<T>(x => match(x.Context.Message)).Select(x => x.Context.Message).FirstOrDefault());

    /// <summary>Waits until this app published a matching message (outbox included), and returns it.</summary>
    public static Task<T> PublishedAsync<T>(this ITestHarness harness, Func<T, bool> match) where T : class =>
        PollAsync(() => harness.Published.Select<T>(x => match(x.Context.Message)).Select(x => x.Context.Message).FirstOrDefault());

    /// <summary>How many matching messages consumers in this app have received so far.</summary>
    public static int ConsumedCount<T>(this ITestHarness harness, Func<T, bool> match) where T : class =>
        harness.Consumed.Select<T>(x => match(x.Context.Message)).Count();

    private static async Task<T> PollAsync<T>(Func<T?> probe, int seconds = 15) where T : class
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (true)
        {
            if (probe() is { } found)
                return found;
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"No matching {typeof(T).Name} within {seconds} s.");
            await Task.Delay(50);
        }
    }

    /// <summary>
    /// Sends a command to a queue and waits until the consumer's transaction has committed: the
    /// inbox row is marked consumed in that same transaction, so once it shows, the changes do too.
    /// </summary>
    public static async Task SendAndWaitAsync<TDbContext>(this IServiceProvider services, Uri address, object message, int seconds = 15)
        where TDbContext : DbContext
    {
        var messageId = NewId.NextGuid();
        var endpoint = await services.GetRequiredService<ITestHarness>().Bus.GetSendEndpoint(address);
        await endpoint.Send(message, ctx => ctx.MessageId = messageId);

        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < deadline)
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<TDbContext>();
            if (await db.Set<InboxState>().AnyAsync(i => i.MessageId == messageId && i.Consumed != null))
                return;
            await Task.Delay(25);
        }
        throw new TimeoutException($"{message.GetType().Name} was not handled within {seconds} s.");
    }
}
