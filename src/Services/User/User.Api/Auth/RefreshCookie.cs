namespace ShopScale.User.Api.Auth;

/// <summary>
/// The refresh token as an HttpOnly cookie, for browsers (DESIGN.md D70). Page JavaScript can't read
/// an HttpOnly cookie, so a script injected into the storefront can't steal the long-lived token.
///
/// Opt-in: a client sends <c>X-Refresh-Token-Transport: cookie</c> on login, refresh and logout.
/// Only then is the cookie written or read, and the token left out of the JSON body. Without the
/// header everything works as before (token in the body), for tests, .http files and scripts.
/// Requiring a custom header also protects against cross-site request forgery: another site can't
/// make a browser send one without CORS permission, which the gateway never grants.
/// </summary>
public static class RefreshCookie
{
    public const string Name = "shopscale_refresh";
    public const string TransportHeader = "X-Refresh-Token-Transport";

    /// <summary>
    /// The path as the browser sees it, behind the gateway's /api prefix (D37). The browser sends the
    /// cookie only to /api/auth/*, never to other APIs.
    /// </summary>
    public const string Path = "/api/auth";

    public static bool IsRequested(HttpRequest request) =>
        string.Equals(request.Headers[TransportHeader], "cookie", StringComparison.OrdinalIgnoreCase);

    public static string? Read(HttpRequest request) =>
        request.Cookies.TryGetValue(Name, out var value) && !string.IsNullOrEmpty(value) ? value : null;

    public static void Write(HttpResponse response, string token, DateTimeOffset expires) =>
        response.Cookies.Append(Name, token, Options(expires));

    public static void Delete(HttpResponse response) =>
        response.Cookies.Delete(Name, Options(expires: null));

    private static CookieOptions Options(DateTimeOffset? expires) => new()
    {
        HttpOnly = true,                 // invisible to JavaScript
        Secure = true,                   // HTTPS only; browsers treat http://localhost as secure too
        SameSite = SameSiteMode.Strict,  // never sent on requests started by another site
        Path = Path,
        Expires = expires,
    };
}
