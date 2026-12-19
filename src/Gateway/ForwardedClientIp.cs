using Microsoft.AspNetCore.HttpOverrides;

namespace ShopScale.Gateway;

/// <summary>"ForwardedHeaders" configuration section (D76).</summary>
public class ForwardedHeadersSettings
{
    /// <summary>
    /// Networks whose X-Forwarded-For the gateway believes, in CIDR form ("10.0.0.0/8").
    /// The proxies in front of the gateway (Traefik in Kubernetes, the storefront's nginx in Compose)
    /// have private addresses that change with every restart, so whole private ranges are listed.
    /// </summary>
    public string[] KnownNetworks { get; set; } = [];
}

/// <summary>
/// The real client IP behind a proxy (D76). A proxy opens its own connection to the gateway,
/// so <c>Connection.RemoteIpAddress</c> is the proxy's IP. The proxy appends the IP it saw
/// to the X-Forwarded-For header. ASP.NET Core's forwarded headers middleware copies that
/// value into <c>RemoteIpAddress</c>, but only when the connection comes from a trusted network,
/// so anyone else who sends the header can't pick their own rate limit bucket.
/// </summary>
public static class ForwardedClientIp
{
    public static IServiceCollection AddForwardedClientIp(this IServiceCollection services, ForwardedHeadersSettings settings)
    {
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
            // Only the right-most entry, the one our own proxy added. Entries to its left
            // came from the client and could say anything.
            options.ForwardLimit = 1;
            // Replace the defaults (loopback only) with the configured list.
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
            foreach (var cidr in settings.KnownNetworks)
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(cidr));
        });
        return services;
    }
}
