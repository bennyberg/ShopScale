using System.Net.Http.Json;
using Microsoft.Extensions.Options;

namespace ShopScale.OrderService.Checkout;

/// <summary>
/// Typed HttpClient for Cart's internal endpoint. The base address "http://cart" is resolved by
/// service discovery (Aspire injects the real URL; see appsettings.Development.json otherwise).
/// Retries and timeouts come from the standard resilience handler in ServiceDefaults.
/// </summary>
public class HttpCartClient(HttpClient http, IOptions<InternalApiOptions> options) : ICartClient
{
    private record CartResponse(List<CartLine> Items);

    public async Task<IReadOnlyList<CartLine>> GetCartAsync(Guid userId, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/internal/cart/{userId}");
        request.Headers.Add(InternalApiOptions.HeaderName, options.Value.ApiKey);

        try
        {
            using var response = await http.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            var cart = await response.Content.ReadFromJsonAsync<CartResponse>(ct);
            return cart?.Items ?? [];
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            throw new DependencyUnavailableException("Cart", ex);
        }
    }
}

public class InternalApiOptions
{
    public const string SectionName = "Internal";
    public const string HeaderName = "X-Internal-Api-Key";
    public string ApiKey { get; set; } = "";
}
