using Microsoft.EntityFrameworkCore;
using ShopScale.OrderService.Checkout;
using ShopScale.OrderService.Data;

namespace ShopScale.OrderService.Catalog;

/// <summary>
/// Prices for checkout from Order's own catalog table (D43). Replaces the Phase 1 HTTP call to
/// Product (D33): checkout keeps working while Product is down. Deleted and unknown products are
/// left out, and checkout rejects them, as before.
/// </summary>
public class ProjectionPriceSource(OrderDbContext db) : IProductPriceSource
{
    public async Task<IReadOnlyDictionary<Guid, ProductPrice>> GetPricesAsync(IReadOnlyCollection<Guid> productIds, CancellationToken ct)
    {
        if (productIds.Count == 0)
            return new Dictionary<Guid, ProductPrice>();

        return await db.ProductCatalog.AsNoTracking()
            .Where(p => productIds.Contains(p.ProductId) && !p.IsDeleted)
            .ToDictionaryAsync(
                p => p.ProductId,
                p => new ProductPrice(p.ProductId, p.Name, p.PriceCents, p.Currency),
                ct);
    }
}
