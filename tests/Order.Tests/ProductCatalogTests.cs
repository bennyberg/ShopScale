using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MassTransit;
using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShopScale.Contracts.Products;
using ShopScale.OrderService.Catalog;
using ShopScale.OrderService.Checkout;
using ShopScale.OrderService.Contracts;
using ShopScale.OrderService.Data;

namespace ShopScale.Order.Tests;

/// <summary>
/// Order's price catalog, fed by Product's events (D43). Events can arrive late, twice or out of
/// order; the stored row must always end up matching the newest version.
/// </summary>
public class ProductCatalogTests(OrderApiFactory factory) : IClassFixture<OrderApiFactory>
{
    private MassTransit.Testing.ITestHarness Harness => factory.Services.GetRequiredService<MassTransit.Testing.ITestHarness>();

    [Fact]
    public async Task Created_event_adds_the_product()
    {
        var id = Guid.NewGuid();
        await DeliverAsync(new ProductCreated(id, "Kettle", 3500, "USD", Version: 1));

        var entry = await GetAsync(id);
        Assert.Equal(("Kettle", 3500L, "USD", 1L, false), (entry.Name, entry.PriceCents, entry.Currency, entry.Version, entry.IsDeleted));
    }

    [Fact]
    public async Task Newer_update_wins_even_when_it_arrives_before_the_create()
    {
        var id = Guid.NewGuid();
        await DeliverAsync(new ProductUpdated(id, "Kettle v2", 4000, "USD", Version: 2));
        await DeliverAsync(new ProductCreated(id, "Kettle", 3500, "USD", Version: 1));

        var entry = await GetAsync(id);
        Assert.Equal(("Kettle v2", 4000L, 2L), (entry.Name, entry.PriceCents, entry.Version));
    }

    [Fact]
    public async Task Duplicate_and_older_events_change_nothing()
    {
        var id = Guid.NewGuid();
        await DeliverAsync(new ProductCreated(id, "Lamp", 1000, "USD", Version: 1));
        await DeliverAsync(new ProductUpdated(id, "Lamp", 1200, "USD", Version: 3));
        await DeliverAsync(new ProductUpdated(id, "Lamp", 1100, "USD", Version: 2)); // late
        await DeliverAsync(new ProductUpdated(id, "Lamp", 1200, "USD", Version: 3)); // again

        var entry = await GetAsync(id);
        Assert.Equal((1200L, 3L), (entry.PriceCents, entry.Version));
    }

    [Fact]
    public async Task Delete_is_final_against_older_events_even_if_it_arrives_first()
    {
        var id = Guid.NewGuid();
        await DeliverAsync(new ProductDeleted(id, Version: 3));            // tombstone
        await DeliverAsync(new ProductCreated(id, "Chair", 5000, "USD", 1));
        await DeliverAsync(new ProductUpdated(id, "Chair", 4500, "USD", 2));

        Assert.True((await GetAsync(id)).IsDeleted);
        Assert.Empty(await PricesAsync(id));
    }

    [Fact]
    public async Task Price_source_reads_the_projection_and_skips_deleted_products()
    {
        var live = Guid.NewGuid();
        var deleted = Guid.NewGuid();
        await DeliverAsync(new ProductCreated(live, "Desk", 20000, "USD", 1));
        await DeliverAsync(new ProductCreated(deleted, "Old desk", 10000, "USD", 1));
        await DeliverAsync(new ProductDeleted(deleted, 2));

        var prices = await PricesAsync(live, deleted, Guid.NewGuid());

        Assert.Equal(new ProductPrice(live, "Desk", 20000, "USD"), Assert.Single(prices).Value);
    }

    [Fact]
    public async Task Checkout_uses_the_price_from_the_latest_event()
    {
        var id = Guid.NewGuid();
        await DeliverAsync(new ProductCreated(id, "Rug", 8000, "USD", 1));
        await DeliverAsync(new ProductUpdated(id, "Rug", 6000, "USD", 2)); // on sale

        var userId = Guid.NewGuid();
        factory.Cart.Set(userId, new CartLine(id, 2));
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Jwt.CreateToken(userId, "customer"));
        client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var response = await client.PostAsync("/orders/checkout", null);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var accepted = (await response.Content.ReadFromJsonAsync<CheckoutResponse>())!;
        var order = (await client.GetFromJsonAsync<OrderResponse>($"/orders/{accepted.OrderId}"))!;
        Assert.Equal(2 * 6000, order.TotalCents);
    }

    // ---------- helpers ----------

    /// <summary>
    /// Publishes an event and waits until its changes are committed. The harness reports "consumed"
    /// as soon as Consume returns, but the outbox filter commits after that. The inbox row is marked
    /// Consumed in that same transaction, so once we can see it, we can see the changes too.
    /// </summary>
    private async Task DeliverAsync<T>(T message) where T : class
    {
        var messageId = NewId.NextGuid();
        await Harness.Bus.Publish(message, ctx => ctx.MessageId = messageId);

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<OrderDbContext>();
            if (await db.Set<InboxState>().AnyAsync(i => i.MessageId == messageId && i.Consumed != null))
                return;
            await Task.Delay(25);
        }
        Assert.Fail($"{typeof(T).Name} {messageId} was not consumed within 10 s.");
    }

    private async Task<ProductCatalogEntry> GetAsync(Guid id)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OrderDbContext>();
        return await db.ProductCatalog.AsNoTracking().SingleAsync(p => p.ProductId == id);
    }

    private async Task<IReadOnlyDictionary<Guid, ProductPrice>> PricesAsync(params Guid[] ids)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IProductPriceSource>().GetPricesAsync(ids, CancellationToken.None);
    }
}
