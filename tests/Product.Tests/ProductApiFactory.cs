using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using MassTransit;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ShopScale.Testing;
using Testcontainers.PostgreSql;

namespace ShopScale.Product.Tests;

/// <summary>
/// Runs Product.Api in memory against a throwaway Postgres, with tokens signed by a test key
/// instead of the real User service (see <see cref="TestJwt"/>). RabbitMQ is replaced by
/// MassTransit's in-memory test harness; the outbox still runs for real, in Postgres.
/// </summary>
public class ProductApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17").Build();

    public TestJwt Jwt { get; } = new();

    public async Task InitializeAsync() => await _postgres.StartAsync();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development"); // applies migrations at startup
        builder.UseSetting("ConnectionStrings:ProductDb", _postgres.GetConnectionString());
        builder.UseSetting("SeedSampleData", "false"); // tests create their own data
        builder.UseSetting("Auth:Authority", TestJwt.Authority);
        // Required by AddMessaging, never connected to: the test harness replaces the transport.
        builder.UseSetting("ConnectionStrings:RabbitMq", "amqp://unused:unused@localhost:5672");
        builder.ConfigureTestServices(services =>
        {
            Jwt.ConfigureJwtBearer(services);
            // Stand-in for Order's saga: receives the stock replies so tests can see them.
            services.AddShopScaleTestHarness(bus => bus.AddConsumer<StockRepliesListener>());
        });
    }

    public string CreateToken(params string[] roles) => Jwt.CreateToken(roles);

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}

public class StockRepliesListener : IConsumer<ShopScale.Contracts.Stock.StockReserved>, IConsumer<ShopScale.Contracts.Stock.StockReservationFailed>
{
    public Task Consume(ConsumeContext<ShopScale.Contracts.Stock.StockReserved> context) => Task.CompletedTask;
    public Task Consume(ConsumeContext<ShopScale.Contracts.Stock.StockReservationFailed> context) => Task.CompletedTask;
}
