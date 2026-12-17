using System.Collections.Concurrent;
using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using ShopScale.Contracts.Cart;
using ShopScale.Contracts.Orders;
using ShopScale.Contracts.Payments;
using ShopScale.Contracts.Stock;
using ShopScale.OrderService.Catalog;
using ShopScale.OrderService.Checkout;
using ShopScale.OrderService.Data;

namespace ShopScale.Order.Tests;

/// <summary>In-memory Cart service: tests put lines in, checkout reads them.</summary>
public class FakeCart : ICartClient
{
    private readonly ConcurrentDictionary<Guid, IReadOnlyList<CartLine>> _carts = new();
    public bool Unavailable { get; set; }

    public void Set(Guid userId, params CartLine[] lines) => _carts[userId] = lines;

    public Task<IReadOnlyList<CartLine>> GetCartAsync(Guid userId, CancellationToken ct) =>
        Unavailable
            ? throw new DependencyUnavailableException("Cart")
            : Task.FromResult(_carts.GetValueOrDefault(userId) ?? []);
}

/// <summary>
/// Puts products straight into Order's ProductCatalog table, so checkout tests can set prices
/// without going through events. The event path itself is tested in ProductCatalogTests.
/// </summary>
public class TestCatalog(Func<IServiceProvider> services)
{
    public Guid Add(string name, long priceCents, string currency = "USD")
    {
        var id = Guid.NewGuid();
        Use(db => db.ProductCatalog.Add(ProductCatalogEntry.Live(id, name, priceCents, currency, version: 1, DateTimeOffset.UtcNow)));
        return id;
    }

    public void SetPrice(Guid id, long priceCents) => Use(db =>
    {
        var entry = db.ProductCatalog.Find(id)!;
        entry.TryApplyState(entry.Name, priceCents, entry.Currency, entry.Version + 1, DateTimeOffset.UtcNow);
    });

    private void Use(Action<OrderDbContext> change)
    {
        using var scope = services().CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OrderDbContext>();
        change(db);
        db.SaveChanges();
    }
}

/// <summary>
/// Stands in for Product's stock queue: receives the saga's commands and does nothing, so tests
/// can see what arrived (harness.Consumed). Tests send the replies themselves.
/// </summary>
public class FakeStockService : IConsumer<ReserveStock>, IConsumer<ReleaseStock>, IConsumer<CommitStock>
{
    public Task Consume(ConsumeContext<ReserveStock> context) => Task.CompletedTask;
    public Task Consume(ConsumeContext<ReleaseStock> context) => Task.CompletedTask;
    public Task Consume(ConsumeContext<CommitStock> context) => Task.CompletedTask;
}

/// <summary>Stands in for the Payment service's command queue. Tests send its replies themselves.</summary>
public class FakePaymentService : IConsumer<CreatePayment>, IConsumer<CancelPayment>, IConsumer<RefundPayment>
{
    public Task Consume(ConsumeContext<CreatePayment> context) => Task.CompletedTask;
    public Task Consume(ConsumeContext<CancelPayment> context) => Task.CompletedTask;
    public Task Consume(ConsumeContext<RefundPayment> context) => Task.CompletedTask;
}

/// <summary>Stands in for the Cart service's command queue.</summary>
public class FakeCartService : IConsumer<ClearCart>
{
    public Task Consume(ConsumeContext<ClearCart> context) => Task.CompletedTask;
}

/// <summary>Subscribes to Order's events, like Notification will.</summary>
public class OrderEventsListener : IConsumer<OrderCancelled>, IConsumer<OrderConfirmed>
{
    public Task Consume(ConsumeContext<OrderCancelled> context) => Task.CompletedTask;
    public Task Consume(ConsumeContext<OrderConfirmed> context) => Task.CompletedTask;
}
