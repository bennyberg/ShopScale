using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;
using ShopScale.Contracts.Users;
using ShopScale.Testing;
using ShopScale.User.Api.Contracts;

namespace ShopScale.User.Tests;

/// <summary>User publishes its contact events through the outbox, each with a new Version (D57).</summary>
public class UserEventsTests(UserApiFactory factory) : IClassFixture<UserApiFactory>
{
    private const string Password = "Passw0rd!";
    private readonly HttpClient _client = factory.CreateClient();
    private ITestHarness Harness => factory.Services.GetRequiredService<ITestHarness>();

    [Fact]
    public async Task Register_publishes_UserRegistered_with_version_1()
    {
        var email = NewEmail();

        var response = await _client.PostAsJsonAsync("/auth/register", new RegisterRequest(email, Password, "Dana", "+972501234567"));
        var user = await response.Content.ReadFromJsonAsync<UserResponse>();

        var registered = await Harness.PublishedAsync<UserRegistered>(m => m.UserId == user!.Id);
        Assert.Equal(new UserRegistered(user!.Id, email, "+972501234567", "Dana", 1), registered);
    }

    [Fact]
    public async Task Profile_change_publishes_the_full_contact_with_the_next_version()
    {
        var (userId, email, token) = await RegisterAndLoginAsync();

        Assert.Equal(HttpStatusCode.OK, (await UpdateAsync(token, "Dana", null)).StatusCode); // same as registered: no change
        Assert.Equal(HttpStatusCode.OK, (await UpdateAsync(token, "Dana Levi", "+972509999999")).StatusCode);

        var changed = await Harness.PublishedAsync<UserContactChanged>(m => m.UserId == userId);
        Assert.Equal(new UserContactChanged(userId, email, "+972509999999", "Dana Levi", 2), changed);
        // The unchanged update didn't use up a version or publish anything.
        Assert.Single(Harness.Published.Select<UserContactChanged>(m => m.Context.Message.UserId == userId));
    }

    [Fact]
    public async Task Configured_admin_is_published_when_created()
    {
        var admin = await Harness.PublishedAsync<UserRegistered>(m => m.Email == UserApiFactory.AdminEmail);
        Assert.Equal("Administrator", admin.Name);
    }

    [Fact]
    public async Task Republish_sends_every_user_current_contact()
    {
        var (userId, email, _) = await RegisterAndLoginAsync();
        var adminToken = await LoginAsync(UserApiFactory.AdminEmail, UserApiFactory.AdminPassword);

        var response = await PostAsync("/users/republish", adminToken);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var republished = await Harness.PublishedAsync<UserContactChanged>(m => m.UserId == userId);
        Assert.Equal(new UserContactChanged(userId, email, null, "Dana", 1), republished);
        await Harness.PublishedAsync<UserContactChanged>(m => m.Email == UserApiFactory.AdminEmail);
    }

    [Fact]
    public async Task Republish_is_for_admins_only()
    {
        var (_, _, token) = await RegisterAndLoginAsync();

        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync("/users/republish", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.PostAsync("/users/republish", null)).StatusCode);
    }

    private async Task<(Guid UserId, string Email, string Token)> RegisterAndLoginAsync()
    {
        var email = NewEmail();
        var response = await _client.PostAsJsonAsync("/auth/register", new RegisterRequest(email, Password, "Dana", null));
        var user = await response.Content.ReadFromJsonAsync<UserResponse>();
        return (user!.Id, email, await LoginAsync(email, Password));
    }

    private async Task<string> LoginAsync(string email, string password)
    {
        var response = await _client.PostAsJsonAsync("/auth/login", new LoginRequest(email, password));
        return (await response.Content.ReadFromJsonAsync<TokenResponse>())!.AccessToken;
    }

    private Task<HttpResponseMessage> UpdateAsync(string token, string name, string? phone)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, "/users/me") { Content = JsonContent.Create(new UpdateProfileRequest(name, phone)) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return _client.SendAsync(request);
    }

    private Task<HttpResponseMessage> PostAsync(string path, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return _client.SendAsync(request);
    }

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@example.test";
}
