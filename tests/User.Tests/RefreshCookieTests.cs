using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Net.Http.Headers;
using ShopScale.User.Api.Contracts;

namespace ShopScale.User.Tests;

/// <summary>
/// The refresh token as an HttpOnly cookie for browsers (DESIGN.md D70). The client handles cookies
/// by hand: it reads Set-Cookie and sends a Cookie header itself, which also lets the tests check
/// every attribute of the cookie.
/// </summary>
public class RefreshCookieTests(UserApiFactory factory) : IClassFixture<UserApiFactory>
{
    private const string Password = "Passw0rd!";
    private const string Header = "X-Refresh-Token-Transport";
    private readonly HttpClient _client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

    [Fact]
    public async Task Login_in_cookie_mode_sets_an_HttpOnly_cookie_and_leaves_the_token_out_of_the_body()
    {
        var response = await LoginAsync(cookieMode: true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cookie = RefreshCookieOf(response);
        Assert.NotNull(cookie);
        Assert.True(cookie.HttpOnly);
        Assert.True(cookie.Secure);
        Assert.Equal(Microsoft.Net.Http.Headers.SameSiteMode.Strict, cookie.SameSite);
        Assert.Equal("/api/auth", cookie.Path.Value);
        Assert.True(cookie.Expires > DateTimeOffset.UtcNow.AddDays(6));

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(body.RootElement.TryGetProperty("accessToken", out _));
        Assert.False(body.RootElement.TryGetProperty("refreshToken", out _));
    }

    [Fact]
    public async Task Login_without_the_header_still_returns_the_token_in_the_body()
    {
        var response = await LoginAsync(cookieMode: false);

        Assert.Null(RefreshCookieOf(response));
        var tokens = await response.Content.ReadFromJsonAsync<TokenResponse>();
        Assert.False(string.IsNullOrEmpty(tokens!.RefreshToken));
    }

    [Fact]
    public async Task Refresh_with_the_cookie_rotates_it()
    {
        var first = RefreshCookieOf(await LoginAsync(cookieMode: true))!.Value.Value!;

        var response = await PostAsync("/auth/refresh", cookie: first, cookieMode: true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var second = RefreshCookieOf(response)!.Value.Value!;
        Assert.NotEqual(first, second);
        var tokens = await response.Content.ReadFromJsonAsync<TokenResponse>();
        Assert.False(string.IsNullOrEmpty(tokens!.AccessToken));
        Assert.Null(tokens.RefreshToken);

        // The old cookie is spent: replaying it revokes the family (D17), and the cookie is cleared.
        var replay = await PostAsync("/auth/refresh", cookie: first, cookieMode: true);
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
        Assert.True(IsDeleted(RefreshCookieOf(replay)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostAsync("/auth/refresh", cookie: second, cookieMode: true)).StatusCode);
    }

    [Fact]
    public async Task The_cookie_is_ignored_without_the_header()
    {
        // A forged cross-site request carries the cookie (if SameSite didn't stop it) but can't add the header.
        var cookie = RefreshCookieOf(await LoginAsync(cookieMode: true))!.Value.Value!;

        var response = await PostAsync("/auth/refresh", cookie: cookie, cookieMode: false);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        // ...and the token was not used up: the real client can still refresh with it.
        Assert.Equal(HttpStatusCode.OK, (await PostAsync("/auth/refresh", cookie: cookie, cookieMode: true)).StatusCode);
    }

    [Fact]
    public async Task Refresh_in_cookie_mode_without_a_cookie_returns_401()
    {
        var response = await PostAsync("/auth/refresh", cookie: null, cookieMode: true);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Logout_revokes_the_cookie_token_and_deletes_the_cookie()
    {
        var cookie = RefreshCookieOf(await LoginAsync(cookieMode: true))!.Value.Value!;

        var logout = await PostAsync("/auth/logout", cookie: cookie, cookieMode: true);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.True(IsDeleted(RefreshCookieOf(logout)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostAsync("/auth/refresh", cookie: cookie, cookieMode: true)).StatusCode);
    }

    // ---------- helpers ----------

    private async Task<HttpResponseMessage> LoginAsync(bool cookieMode)
    {
        var email = $"user-{Guid.NewGuid():N}@example.com";
        (await _client.PostAsJsonAsync("/auth/register", new RegisterRequest(email, Password, "Cookie User", null)))
            .EnsureSuccessStatusCode();

        var request = new HttpRequestMessage(HttpMethod.Post, "/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest(email, Password)),
        };
        if (cookieMode)
            request.Headers.Add(Header, "cookie");
        return await _client.SendAsync(request);
    }

    /// <summary>A POST with no body, as the storefront sends it.</summary>
    private Task<HttpResponseMessage> PostAsync(string path, string? cookie, bool cookieMode)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (cookieMode)
            request.Headers.Add(Header, "cookie");
        if (cookie is not null)
            request.Headers.Add("Cookie", $"shopscale_refresh={cookie}");
        return _client.SendAsync(request);
    }

    private static SetCookieHeaderValue? RefreshCookieOf(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values)
            ? SetCookieHeaderValue.ParseList(values.ToList()).SingleOrDefault(c => c.Name == "shopscale_refresh")
            : null;

    /// <summary>Deleting a cookie = setting it empty with an expiry in the past.</summary>
    private static bool IsDeleted(SetCookieHeaderValue? cookie) =>
        cookie is not null && string.IsNullOrEmpty(cookie.Value.Value) && cookie.Expires < DateTimeOffset.UtcNow;
}
