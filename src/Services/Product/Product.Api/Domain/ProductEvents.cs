using ShopScale.Contracts.Products;

namespace ShopScale.ProductService.Domain;

/// <summary>Builds the published events from a product, so every publisher sends the same shape.</summary>
public static class ProductEvents
{
    public static ProductCreated Created(Product p) => new(p.Id, p.Name, p.PriceCents, p.Currency, p.Version);

    public static ProductUpdated Updated(Product p) => new(p.Id, p.Name, p.PriceCents, p.Currency, p.Version);

    /// <summary>The event describing the product's current state, used when republishing (D46).</summary>
    public static object CurrentState(Product p) =>
        p.IsDeleted ? new ProductDeleted(p.Id, p.Version) : Updated(p);
}
