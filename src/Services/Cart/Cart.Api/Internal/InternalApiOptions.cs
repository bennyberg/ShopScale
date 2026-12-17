namespace ShopScale.CartService.Internal;

/// <summary>"Internal" configuration section (D32).</summary>
public class InternalApiOptions
{
    public const string SectionName = "Internal";
    public const string HeaderName = "X-Internal-Api-Key";

    /// <summary>Shared secret that internal callers (Order) send in <see cref="HeaderName"/>.</summary>
    public string ApiKey { get; set; } = "";
}
