using MassTransit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShopScale.Contracts.Payments;
using ShopScale.PaymentService.Data;
using ShopScale.PaymentService.Domain;
using ShopScale.PaymentService.Gateway;
using ShopScale.Testing;
using Testcontainers.PostgreSql;

namespace ShopScale.Payment.Tests;

/// <summary>
/// Runs Payment.Api in memory against a throwaway Postgres, RabbitMQ replaced by the in-memory test
/// harness. No Stripe keys: the fake gateway and the simulate endpoint are active (D53).
/// </summary>
public class PaymentApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17").Build();

    public TestJwt Jwt { get; } = new();

    public async Task InitializeAsync() => await _postgres.StartAsync();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development"); // applies migrations at startup
        builder.UseSetting("ConnectionStrings:PaymentDb", _postgres.GetConnectionString());
        builder.UseSetting("Auth:Authority", TestJwt.Authority);
        builder.UseSetting("ConnectionStrings:RabbitMq", "amqp://unused:unused@localhost:5672");
        ConfigureStripe(builder);

        builder.ConfigureTestServices(services =>
        {
            Jwt.ConfigureJwtBearer(services);
            // Stand-in for Order's saga: receives the replies so tests can see them.
            services.AddShopScaleTestHarness(bus => bus.AddConsumer<PaymentRepliesListener>());
            ConfigureTestServices(services);
        });
    }

    protected virtual void ConfigureStripe(IWebHostBuilder builder) { }

    protected virtual void ConfigureTestServices(IServiceCollection services) { }

    /// <summary>Sends a payment command to the Payment service and waits until it's handled.</summary>
    public Task SendAsync(object command) => Services.SendAndWaitAsync<PaymentDbContext>(PaymentQueue.Address, command);

    public async Task<PaymentService.Domain.Payment?> FindAsync(Guid orderId)
    {
        using var scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<PaymentDbContext>().Payments.AsNoTracking()
            .SingleOrDefaultAsync(p => p.OrderId == orderId);
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}

/// <summary>
/// Stripe mode for the webhook tests: a test webhook secret, and the fake gateway in place of the
/// real Stripe client, so no request ever leaves the machine.
/// </summary>
public class StripeModeFactory : PaymentApiFactory
{
    public const string WebhookSecret = "whsec_test_only_secret";

    protected override void ConfigureStripe(IWebHostBuilder builder)
    {
        builder.UseSetting("Stripe:SecretKey", "sk_test_not_a_real_key");
        builder.UseSetting("Stripe:WebhookSecret", WebhookSecret);
    }

    protected override void ConfigureTestServices(IServiceCollection services) =>
        services.AddScoped<IPaymentGateway, FakePaymentGateway>();
}

public class PaymentRepliesListener : IConsumer<PaymentSucceeded>, IConsumer<PaymentFailed>
{
    public Task Consume(ConsumeContext<PaymentSucceeded> context) => Task.CompletedTask;
    public Task Consume(ConsumeContext<PaymentFailed> context) => Task.CompletedTask;
}
