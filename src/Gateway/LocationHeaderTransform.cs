using Yarp.ReverseProxy.Transforms;

namespace ShopScale.Gateway;

/// <summary>
/// Services build Location headers (201 Created, 202 Accepted) from their own address, e.g.
/// "http://product:8080/products/42". Clients must never see internal addresses, and the public
/// path has the /api prefix, so the gateway rewrites it to "/api/products/42" (D37).
/// </summary>
public static class LocationHeaderTransform
{
    public static ValueTask Apply(ResponseTransformContext context)
    {
        var location = context.ProxyResponse?.Headers.Location;
        if (location is null)
            return ValueTask.CompletedTask;

        var path = location.IsAbsoluteUri ? location.PathAndQuery : location.OriginalString;
        if (path.StartsWith('/') && !path.StartsWith("/api/", StringComparison.Ordinal))
            context.HttpContext.Response.Headers.Location = "/api" + path;

        return ValueTask.CompletedTask;
    }
}
