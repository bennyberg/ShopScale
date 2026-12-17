using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ShopScale.OrderService.Checkout;
using ShopScale.Testing;
using Testcontainers.PostgreSql;

namespace ShopScale.Order.Tests;

/// <summary>
/// Runs Order.Api in memory against a throwaway Postgres. Cart and Product are replaced by
/// in-memory fakes, so these tests check Order's own logic; the real HTTP calls are checked
/// end to end through the AppHost.
/// </summary>
public class OrderApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17").Build();

    public TestJwt Jwt { get; } = new();
    public FakeCart Cart { get; } = new();
    public FakePrices Prices { get; } = new();

    public async Task InitializeAsync() => await _postgres.StartAsync();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development"); // applies migrations at startup
        builder.UseSetting("ConnectionStrings:OrderDb", _postgres.GetConnectionString());
        builder.UseSetting("Auth:Authority", TestJwt.Authority);

        builder.ConfigureTestServices(services =>
        {
            Jwt.ConfigureJwtBearer(services);
            // Registered last, so these win over the typed HttpClients from Program.cs.
            services.AddSingleton<ICartClient>(Cart);
            services.AddSingleton<IProductPriceSource>(Prices);
        });
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}
