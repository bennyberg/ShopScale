using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ShopScale.User.Api.Contracts;

namespace ShopScale.User.Tests;

public class AuthFlowTests(UserApiFactory factory) : IClassFixture<UserApiFactory>
{
    private const string Password = "Passw0rd!";
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Register_login_and_get_profile()
    {
        var email = NewEmail();
        var register = await _client.PostAsJsonAsync("/auth/register",
            new RegisterRequest(email, Password, "Dana Cohen", "+972501234567"));
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);

        var tokens = await LoginAsync(email);

        var me = await GetMeAsync(tokens.AccessToken);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var profile = await me.Content.ReadFromJsonAsync<UserResponse>();
        Assert.Equal(email, profile!.Email);
        Assert.Equal("Dana Cohen", profile.Name);
        Assert.Equal(["customer"], profile.Roles);
    }

    [Fact]
    public async Task Update_profile_changes_name_and_phone()
    {
        var tokens = await RegisterAndLoginAsync();

        var request = new HttpRequestMessage(HttpMethod.Put, "/users/me")
        {
            Content = JsonContent.Create(new UpdateProfileRequest("New Name", "+972509999999")),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var profile = await response.Content.ReadFromJsonAsync<UserResponse>();
        Assert.Equal("New Name", profile!.Name);
        Assert.Equal("+972509999999", profile.Phone);
    }

    [Fact]
    public async Task Duplicate_registration_returns_409()
    {
        var email = NewEmail();
        await _client.PostAsJsonAsync("/auth/register", new RegisterRequest(email, Password, "A", null));

        var second = await _client.PostAsJsonAsync("/auth/register", new RegisterRequest(email, Password, "B", null));

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("application/problem+json", second.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Weak_password_returns_400()
    {
        var response = await _client.PostAsJsonAsync("/auth/register", new RegisterRequest(NewEmail(), "weak", "A", null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Wrong_password_returns_401()
    {
        var email = NewEmail();
        await _client.PostAsJsonAsync("/auth/register", new RegisterRequest(email, Password, "A", null));

        var response = await _client.PostAsJsonAsync("/auth/login", new LoginRequest(email, "Wrong-passw0rd"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Profile_without_token_returns_401()
    {
        var response = await _client.GetAsync("/users/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Refresh_rotates_the_token()
    {
        var first = await RegisterAndLoginAsync();

        var second = await RefreshAsync(first.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var rotated = await second.Content.ReadFromJsonAsync<TokenResponse>();
        Assert.NotEqual(first.RefreshToken, rotated!.RefreshToken);
        Assert.NotNull(rotated.RefreshToken);

        // The new access token works.
        Assert.Equal(HttpStatusCode.OK, (await GetMeAsync(rotated.AccessToken)).StatusCode);
        // The new refresh token works once.
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(rotated.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Reusing_a_rotated_token_revokes_the_whole_family()
    {
        var first = await RegisterAndLoginAsync();
        var rotated = await (await RefreshAsync(first.RefreshToken)).Content.ReadFromJsonAsync<TokenResponse>();

        // An attacker replays the old token: rejected...
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(first.RefreshToken)).StatusCode);
        // ...and the legitimate newer token is now revoked too.
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(rotated!.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Logout_revokes_the_refresh_token()
    {
        var tokens = await RegisterAndLoginAsync();

        var logout = await _client.PostAsJsonAsync("/auth/logout", new RefreshRequest(tokens.RefreshToken));
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(tokens.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Jwks_public_key_validates_issued_token()
    {
        var tokens = await RegisterAndLoginAsync();

        var jwksJson = await _client.GetStringAsync("/.well-known/jwks.json");
        var jwks = new JsonWebKeySet(jwksJson);
        var key = Assert.Single(jwks.Keys);
        Assert.False(key.HasPrivateKey);

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(tokens.AccessToken, new TokenValidationParameters
        {
            ValidIssuer = "shopscale-user",
            ValidAudience = "shopscale",
            IssuerSigningKeys = jwks.Keys,
        });

        Assert.True(result.IsValid, result.Exception?.Message);
        var token = (JsonWebToken)result.SecurityToken;
        Assert.Equal("RS256", token.Alg);
        Assert.Equal(key.Kid, token.Kid);
        Assert.Equal("customer", token.GetClaim("role").Value);
    }

    [Fact]
    public async Task Health_endpoints_report_healthy()
    {
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/health/ready")).StatusCode);
    }

    // ---------- helpers ----------

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@example.com";

    private async Task<TokenResponse> RegisterAndLoginAsync()
    {
        var email = NewEmail();
        var register = await _client.PostAsJsonAsync("/auth/register", new RegisterRequest(email, Password, "Test User", null));
        register.EnsureSuccessStatusCode();
        return await LoginAsync(email);
    }

    private async Task<TokenResponse> LoginAsync(string email)
    {
        var response = await _client.PostAsJsonAsync("/auth/login", new LoginRequest(email, Password));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TokenResponse>())!;
    }

    private Task<HttpResponseMessage> RefreshAsync(string? refreshToken) =>
        _client.PostAsJsonAsync("/auth/refresh", new RefreshRequest(refreshToken));

    private Task<HttpResponseMessage> GetMeAsync(string accessToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/users/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return _client.SendAsync(request);
    }
}
