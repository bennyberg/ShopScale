using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using MassTransit;
using ShopScale.Contracts.Cart;
using ShopScale.Contracts.Payments;
using ShopScale.Contracts.Stock;
using Microsoft.EntityFrameworkCore;
using ShopScale.OrderService.Checkout;
using ShopScale.OrderService.Data;
using OrderStatus = ShopScale.OrderService.Domain.OrderStatus;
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
        builder.UseSetting("Checkout:PaymentTimeout", PaymentTimeout.ToString());
        // Required by AddMessaging, never connected to: the test harness replaces the transport.
        builder.UseSetting("ConnectionStrings:RabbitMq", "amqp://unused:unused@localhost:5672");

        builder.ConfigureTestServices(services =>
        {
            Jwt.ConfigureJwtBearer(services);
            services.AddShopScaleTestHarness(bus =>
            {
                // Stand-ins that receive what Order sends to Product and what it publishes.
                bus.AddConsumer<FakeStockService>().Endpoint(e => e.Name = StockQueue.Name);
                bus.AddConsumer<FakePaymentService>().Endpoint(e => e.Name = PaymentQueue.Name);
                bus.AddConsumer<FakeCartService>().Endpoint(e => e.Name = CartQueue.Name);
                bus.AddConsumer<OrderEventsListener>();
            });
            // Registered last, so it wins over the typed HttpClient from Program.cs.
            services.AddSingleton<ICartClient>(Cart);
        });
    }

    /// <summary>Long by default, so the timer never fires in tests that don't expect it.</summary>
    protected virtual TimeSpan PaymentTimeout => TimeSpan.FromHours(1);

    /// <summary>The saga changes the status asynchronously: wait until the order reaches it.</summary>
    public async Task<ShopScale.OrderService.Domain.Order> WaitForStatusAsync(Guid orderId, OrderStatus status, int seconds = 15)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        ShopScale.OrderService.Domain.Order? order = null;
        while (DateTime.UtcNow < deadline)
        {
            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<OrderDbContext>();
            order = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == orderId);
            if (order.Status == status)
                return order;
            await Task.Delay(50);
        }
        throw new Xunit.Sdk.XunitException($"Order {orderId} is {order?.Status}, expected {status} within {seconds} s.");
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}
