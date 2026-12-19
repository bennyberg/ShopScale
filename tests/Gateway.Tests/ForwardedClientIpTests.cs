using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ShopScale.Gateway.Tests;

/// <summary>
/// The auth rate limit (3 a minute here) must count per real client behind a trusted proxy (D76).
/// Each test uses its own addresses, because the limiter's counters live as long as the factory.
/// </summary>
public class ForwardedClientIpTests(ProxiedGatewayFactory factory) : IClassFixture<ProxiedGatewayFactory>
{
    private const string TrustedProxy = "10.42.0.7";        // e.g. a Traefik pod
    private const string Outsider = "203.0.113.50";          // not in any known network

    [Fact]
    public async Task Clients_behind_a_trusted_proxy_get_their_own_limit()
    {
        Assert.Equal(new[] { 200, 200, 200, 429 }, await LoginTimes(4, TrustedProxy, "198.51.100.1"));
        Assert.Equal(new[] { 200 }, await LoginTimes(1, TrustedProxy, "198.51.100.2"));
    }

    [Fact]
    public async Task Only_the_entry_added_by_the_proxy_counts()
    {
        // The client made up the left-hand entries; the proxy appended the real address.
        Assert.Equal(new[] { 200, 200 }, await LoginTimes(2, TrustedProxy, "1.1.1.1, 198.51.100.3"));
        Assert.Equal(new[] { 200, 429 }, await LoginTimes(2, TrustedProxy, "2.2.2.2, 198.51.100.3"));
    }

    [Fact]
    public async Task Forwarded_header_from_an_untrusted_address_is_ignored()
    {
        var statuses = new List<int>();
        for (var i = 0; i < 4; i++)
            statuses.AddRange(await LoginTimes(1, Outsider, $"198.51.100.{100 + i}"));

        Assert.Equal([200, 200, 200, 429], statuses);
    }

    [Fact]
    public async Task Ipv4_mapped_proxy_address_is_trusted()
    {
        // Kestrel's dual-stack socket reports IPv4 peers as ::ffff:a.b.c.d.
        Assert.Equal(new[] { 200, 200, 200, 429 }, await LoginTimes(4, "::ffff:10.42.0.8", "198.51.100.4"));
        Assert.Equal(new[] { 200 }, await LoginTimes(1, "::ffff:10.42.0.8", "198.51.100.5"));
    }

    private async Task<int[]> LoginTimes(int times, string connectionIp, string forwardedFor)
    {
        var client = factory.CreateClient();
        var statuses = new int[times];
        for (var i = 0; i < times; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login");
            request.Headers.Add(ProxiedGatewayFactory.RemoteIpHeader, connectionIp);
            request.Headers.Add("X-Forwarded-For", forwardedFor);
            statuses[i] = (int)(await client.SendAsync(request)).StatusCode;
        }
        return statuses;
    }
}

/// <summary>
/// The in-memory test server has no network connection, so a middleware that runs before
/// the gateway's own pipeline sets the connection's address from a test-only header.
/// </summary>
public class ProxiedGatewayFactory : GatewayFactory
{
    public const string RemoteIpHeader = "X-Test-Remote-Ip";

    protected override int AuthPermitLimit => 3;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services => services.AddSingleton<IStartupFilter, FakeRemoteIp>());
    }

    private class FakeRemoteIp : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((HttpContext http, RequestDelegate nextMiddleware) =>
            {
                if (http.Request.Headers.TryGetValue(RemoteIpHeader, out var ip))
                    http.Connection.RemoteIpAddress = IPAddress.Parse(ip!);
                return nextMiddleware(http);
            });
            next(app);
        };
    }
}
