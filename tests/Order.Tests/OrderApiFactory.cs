using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using MassTransit;
using ShopScale.OrderService.Checkout;
using ShopScale.Testing;
using Testcontainers.PostgreSql;

namespace ShopScale.Order.Tests;

/// <summary>
/// Runs Order.Api in memory against a throwaway Postgres. Cart is replaced by an in-memory fake;
/// RabbitMQ by MassTransit's in-memory test harness. Prices come from the real ProductCatalog
/// table: <see cref="TestCatalog"/> writes rows into it, or tests publish Product events.
/// </summary>
public class OrderApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17").Build();

    public TestJwt Jwt { get; } = new();
    public FakeCart Cart { get; } = new();
    public TestCatalog Prices { get; }

    public OrderApiFactory() => Prices = new TestCatalog(() => Services);

    public async Task InitializeAsync() => await _postgres.StartAsync();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development"); // applies migrations at startup
        builder.UseSetting("ConnectionStrings:OrderDb", _postgres.GetConnectionString());
        builder.UseSetting("Auth:Authority", TestJwt.Authority);
        // Required by AddMessaging, never connected to: the test harness replaces the transport.
        builder.UseSetting("ConnectionStrings:RabbitMq", "amqp://unused:unused@localhost:5672");

        builder.ConfigureTestServices(services =>
        {
            Jwt.ConfigureJwtBearer(services);
            services.AddShopScaleTestHarness();
            // Registered last, so it wins over the typed HttpClient from Program.cs.
            services.AddSingleton<ICartClient>(Cart);
        });
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}
