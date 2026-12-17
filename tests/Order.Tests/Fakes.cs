using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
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
