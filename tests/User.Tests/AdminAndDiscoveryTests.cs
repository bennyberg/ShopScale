using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ShopScale.User.Api.Contracts;

namespace ShopScale.User.Tests;

public class AdminAndDiscoveryTests(UserApiFactory factory) : IClassFixture<UserApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Configured_admin_is_created_with_admin_and_customer_roles()
    {
        var login = await _client.PostAsJsonAsync("/auth/login",
            new LoginRequest(UserApiFactory.AdminEmail, UserApiFactory.AdminPassword));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var tokens = await login.Content.ReadFromJsonAsync<TokenResponse>();

        var request = new HttpRequestMessage(HttpMethod.Get, "/users/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens!.AccessToken);
        var me = await (await _client.SendAsync(request)).Content.ReadFromJsonAsync<UserResponse>();

        Assert.Contains("admin", me!.Roles);
        Assert.Contains("customer", me.Roles);
    }

    [Fact]
    public async Task Discovery_document_points_to_jwks()
    {
        var json = await _client.GetStringAsync("/.well-known/openid-configuration");
        using var doc = JsonDocument.Parse(json);

        Assert.Equal("shopscale-user", doc.RootElement.GetProperty("issuer").GetString());
        var jwksUri = new Uri(doc.RootElement.GetProperty("jwks_uri").GetString()!);
        Assert.Equal("/.well-known/jwks.json", jwksUri.AbsolutePath);

        var jwks = await _client.GetAsync(jwksUri.PathAndQuery);
        Assert.Equal(HttpStatusCode.OK, jwks.StatusCode);
    }
}
