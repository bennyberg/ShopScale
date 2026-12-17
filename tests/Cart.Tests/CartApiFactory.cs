using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using ShopScale.Testing;
using Testcontainers.Redis;

namespace ShopScale.Cart.Tests;

/// <summary>Runs Cart.Api in memory against a throwaway Redis, with test-signed tokens.</summary>
public class CartApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string InternalApiKey = "test-internal-key";

    // Small limits so the tests can reach them quickly.
    public const int MaxLines = 3;
    public const int MaxQuantityPerLine = 5;

    private readonly RedisContainer _redis = new RedisBuilder("redis:8").Build();

    public TestJwt Jwt { get; } = new();

    public async Task InitializeAsync() => await _redis.StartAsync();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:CartRedis", _redis.GetConnectionString());
        builder.UseSetting("Auth:Authority", TestJwt.Authority);
        builder.UseSetting("Internal:ApiKey", InternalApiKey);
        builder.UseSetting("Cart:MaxLines", MaxLines.ToString());
        builder.UseSetting("Cart:MaxQuantityPerLine", MaxQuantityPerLine.ToString());
        builder.UseSetting("ConnectionStrings:RabbitMq", "amqp://unused:unused@localhost:5672");
        builder.ConfigureTestServices(services =>
        {
            Jwt.ConfigureJwtBearer(services);
            services.AddShopScaleTestHarness(); // RabbitMQ replaced by the in-memory harness
        });
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _redis.DisposeAsync();
    }
}
