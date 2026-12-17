using System.Net.Http.Json;

namespace ShopScale.OrderService.Checkout;

/// <summary>
/// PHASE 1 ONLY (D33): a documented exception to "no sync calls except Order -> Cart" (§9.6).
/// One call to Product's batch lookup per checkout. In Phase 2 this class is replaced by a
/// reader over the local ProductCatalog projection, and checkout no longer depends on Product.
/// </summary>
public class HttpProductPriceSource(HttpClient http) : IProductPriceSource
{
    private record ProductResponse(Guid Id, string Name, long PriceCents, string Currency);
    private record PagedResponse(List<ProductResponse> Items);

    public async Task<IReadOnlyDictionary<Guid, ProductPrice>> GetPricesAsync(IReadOnlyCollection<Guid> productIds, CancellationToken ct)
    {
        if (productIds.Count == 0)
            return new Dictionary<Guid, ProductPrice>();

        // Cart allows at most 50 lines and the lookup accepts 100 ids, so one request is enough.
        var url = $"/products?ids={string.Join(',', productIds)}&pageSize=100";
        try
        {
            var page = await http.GetFromJsonAsync<PagedResponse>(url, ct);
            return (page?.Items ?? [])
                .ToDictionary(p => p.Id, p => new ProductPrice(p.Id, p.Name, p.PriceCents, p.Currency));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            throw new DependencyUnavailableException("Product", ex);
        }
    }
}
