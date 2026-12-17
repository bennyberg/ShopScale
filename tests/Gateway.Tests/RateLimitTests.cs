using System.Net;
using System.Net.Http.Headers;

namespace ShopScale.Gateway.Tests;

/// <summary>Uses <see cref="LowLimitGatewayFactory"/>: 3 auth requests and 2 checkouts per minute.</summary>
public class RateLimitTests(LowLimitGatewayFactory factory) : IClassFixture<LowLimitGatewayFactory>
{
    [Fact]
    public async Task Auth_routes_are_limited_per_client()
    {
        var client = factory.CreateClient();

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++)
            statuses.Add((await client.PostAsync("/api/auth/login", null)).StatusCode);

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], statuses);
    }

    [Fact]
    public async Task Rejected_requests_get_429_with_retry_after()
    {
        var client = factory.CreateClient();
        HttpResponseMessage last = null!;
        for (var i = 0; i < 5; i++)
            last = await client.PostAsync("/api/auth/register", null);

        Assert.Equal(HttpStatusCode.TooManyRequests, last.StatusCode);
        Assert.NotNull(last.Headers.RetryAfter);
        Assert.Equal("application/problem+json", last.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Checkout_is_limited_per_user()
    {
        var alice = ClientFor(factory.Jwt.CreateToken(Guid.NewGuid(), "customer"));
        var bob = ClientFor(factory.Jwt.CreateToken(Guid.NewGuid(), "customer"));

        var aliceStatuses = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
            aliceStatuses.Add((await alice.PostAsync("/api/orders/checkout", null)).StatusCode);

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], aliceStatuses);
        Assert.Equal(HttpStatusCode.OK, (await bob.PostAsync("/api/orders/checkout", null)).StatusCode);
    }

    [Fact]
    public async Task Other_order_routes_are_not_limited()
    {
        var client = ClientFor(factory.Jwt.CreateToken(Guid.NewGuid(), "customer"));

        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/orders")).StatusCode);
    }

    private HttpClient ClientFor(string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
