using System.Collections.Concurrent;
using ShopScale.OrderService.Checkout;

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

/// <summary>In-memory catalog: only products added here "exist".</summary>
public class FakePrices : IProductPriceSource
{
    private readonly ConcurrentDictionary<Guid, ProductPrice> _products = new();

    public Guid Add(string name, long priceCents, string currency = "USD")
    {
        var id = Guid.NewGuid();
        _products[id] = new ProductPrice(id, name, priceCents, currency);
        return id;
    }

    public void SetPrice(Guid id, long priceCents) => _products[id] = _products[id] with { PriceCents = priceCents };

    public Task<IReadOnlyDictionary<Guid, ProductPrice>> GetPricesAsync(IReadOnlyCollection<Guid> productIds, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<Guid, ProductPrice>>(
            productIds.Where(_products.ContainsKey).ToDictionary(id => id, id => _products[id]));
}
