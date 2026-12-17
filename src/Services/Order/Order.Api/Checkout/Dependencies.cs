namespace ShopScale.OrderService.Checkout;

public record CartLine(Guid ProductId, int Qty);

public record ProductPrice(Guid ProductId, string Name, long PriceCents, string Currency);

/// <summary>Reads a user's cart from the Cart service (the one allowed sync call, DESIGN.md §9.6).</summary>
public interface ICartClient
{
    Task<IReadOnlyList<CartLine>> GetCartAsync(Guid userId, CancellationToken ct);
}

/// <summary>
/// Current name and price per product. Phase 1: <see cref="HttpProductPriceSource"/> asks Product.
/// Phase 2: replaced by the local ProductCatalog projection (D7, D33); checkout code stays the same.
/// Products that don't exist or are deleted are simply missing from the result.
/// </summary>
public interface IProductPriceSource
{
    Task<IReadOnlyDictionary<Guid, ProductPrice>> GetPricesAsync(IReadOnlyCollection<Guid> productIds, CancellationToken ct);
}

/// <summary>Thrown when Cart or Product can't be reached or answers with an error.</summary>
public class DependencyUnavailableException(string service, Exception? inner = null)
    : Exception($"The {service} service is unavailable.", inner)
{
    public string Service { get; } = service;
}
