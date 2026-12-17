using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using ShopScale.Testing;

namespace ShopScale.Gateway.Tests;

/// <summary>
/// Runs the real gateway in memory. Each service name resolves (via service discovery config)
/// to its own echo backend, so tests can see exactly what reached which service.
/// </summary>
public class GatewayFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public static readonly string[] ServiceNames = ["user", "product", "cart", "order", "payment"];

    public Dictionary<string, EchoBackend> Backends { get; } = ServiceNames.ToDictionary(s => s, s => new EchoBackend(s));
    public TestJwt Jwt { get; } = new();

    protected virtual int AuthPermitLimit => 1000;
    protected virtual int CheckoutPermitLimit => 1000;

    public async Task InitializeAsync()
    {
        foreach (var backend in Backends.Values)
            await backend.StartAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        foreach (var (service, backend) in Backends)
            builder.UseSetting($"services:{service}:http:0", backend.Url);

        builder.UseSetting("Auth:Authority", TestJwt.Authority);
        builder.UseSetting("RateLimits:Auth:PermitLimit", AuthPermitLimit.ToString());
        builder.UseSetting("RateLimits:Checkout:PermitLimit", CheckoutPermitLimit.ToString());
        builder.ConfigureTestServices(Jwt.ConfigureJwtBearer);
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        foreach (var backend in Backends.Values)
            await backend.DisposeAsync();
    }
}

/// <summary>Same gateway with tiny limits, in its own class so limits don't leak into other tests.</summary>
public class LowLimitGatewayFactory : GatewayFactory
{
    protected override int AuthPermitLimit => 3;
    protected override int CheckoutPermitLimit => 2;
}
