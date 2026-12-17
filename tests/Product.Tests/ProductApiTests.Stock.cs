using MassTransit;
using MassTransit.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShopScale.Contracts.Stock;
using ShopScale.ProductService.Data;
using ShopScale.ProductService.Domain;
using ShopScale.Testing;

namespace ShopScale.Product.Tests;

// The checkout saga's stock commands (DESIGN.md §6.2 stock rules). Tests play the saga: they send
// commands to "product-stock" and look at the replies and the Inventory rows.
public partial class ProductApiTests
{
    [Fact]
    public async Task Reserve_moves_units_from_available_to_reserved_and_replies_reserved()
    {
        var a = await CreateProductAsync($"Res A {Unique()}", initialStock: 5);
        var b = await CreateProductAsync($"Res B {Unique()}", initialStock: 2);
        var orderId = NewId.NextGuid();

        await StockCommandAsync(new ReserveStock(orderId, [new StockItem(a.Id, 3), new StockItem(b.Id, 2)]));

        await ReplyAsync<StockReserved>(orderId);
        Assert.Equal((2, 3), await StockAsync(a.Id));
        Assert.Equal((0, 2), await StockAsync(b.Id));
    }

    [Fact]
    public async Task Reserve_is_all_or_nothing()
    {
        var plenty = await CreateProductAsync($"Plenty {Unique()}", initialStock: 10);
        var scarce = await CreateProductAsync($"Scarce {Unique()}", initialStock: 1);
        var orderId = NewId.NextGuid();

        await StockCommandAsync(new ReserveStock(orderId, [new StockItem(plenty.Id, 1), new StockItem(scarce.Id, 3)]));

        var failed = await ReplyAsync<StockReservationFailed>(orderId);
        Assert.Equal(new FailedStockItem(scarce.Id, 3, 1), Assert.Single(failed.FailedItems));
        Assert.Equal((10, 0), await StockAsync(plenty.Id)); // untouched
        Assert.Equal((1, 0), await StockAsync(scarce.Id));
    }

    [Fact]
    public async Task Deleted_product_cannot_be_reserved()
    {
        var product = await CreateProductAsync($"Gone soon {Unique()}", initialStock: 5);
        await _admin.DeleteAsync($"/products/{product.Id}");
        var orderId = NewId.NextGuid();

        await StockCommandAsync(new ReserveStock(orderId, [new StockItem(product.Id, 1)]));

        var failed = await ReplyAsync<StockReservationFailed>(orderId);
        Assert.Equal(0, Assert.Single(failed.FailedItems).Available);
    }

    [Fact]
    public async Task Repeated_reserve_gets_the_same_answer_and_reserves_once()
    {
        var product = await CreateProductAsync($"Once {Unique()}", initialStock: 5);
        var orderId = NewId.NextGuid();
        var command = new ReserveStock(orderId, [new StockItem(product.Id, 2)]);

        await StockCommandAsync(command);
        await StockCommandAsync(command);

        Assert.Equal(2, await RepliesAsync<StockReserved>(orderId, expected: 2));
        Assert.Equal((3, 2), await StockAsync(product.Id));
    }

    [Fact]
    public async Task Release_returns_reserved_units_once()
    {
        var product = await CreateProductAsync($"Release {Unique()}", initialStock: 4);
        var orderId = NewId.NextGuid();
        await StockCommandAsync(new ReserveStock(orderId, [new StockItem(product.Id, 3)]));
        await ReplyAsync<StockReserved>(orderId);

        await StockCommandAsync(new ReleaseStock(orderId));
        await StockCommandAsync(new ReleaseStock(orderId)); // duplicate: no-op

        Assert.Equal((4, 0), await StockAsync(product.Id));
        Assert.Equal(ReservationStatus.Released, await ReservationStatusAsync(orderId));
    }

    [Fact]
    public async Task Commit_sells_the_reserved_units_and_a_later_release_changes_nothing()
    {
        var product = await CreateProductAsync($"Commit {Unique()}", initialStock: 4);
        var orderId = NewId.NextGuid();
        await StockCommandAsync(new ReserveStock(orderId, [new StockItem(product.Id, 3)]));
        await ReplyAsync<StockReserved>(orderId);

        await StockCommandAsync(new CommitStock(orderId));
        await StockCommandAsync(new ReleaseStock(orderId));

        Assert.Equal((1, 0), await StockAsync(product.Id));
        Assert.Equal(ReservationStatus.Committed, await ReservationStatusAsync(orderId));
    }

    [Fact]
    public async Task Release_for_an_unknown_order_is_a_no_op()
    {
        await StockCommandAsync(new ReleaseStock(NewId.NextGuid())); // must not fault
    }

    // ---------- helpers ----------

    /// <summary>Sends a command to Product's stock queue and waits until it's handled and committed.</summary>
    private async Task StockCommandAsync<T>(T command) where T : class
    {
        var messageId = NewId.NextGuid();
        var endpoint = await Harness.Bus.GetSendEndpoint(StockQueue.Address);
        await endpoint.Send(command, ctx => ctx.MessageId = messageId);

        // The inbox row is marked consumed in the same transaction as the stock changes.
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ProductDbContext>();
            if (await db.Set<MassTransit.EntityFrameworkCoreIntegration.InboxState>()
                    .AnyAsync(i => i.MessageId == messageId && i.Consumed != null))
                return;
            await Task.Delay(25);
        }
        Assert.Fail($"{typeof(T).Name} was not handled within 10 s.");
    }

    private Task<T> ReplyAsync<T>(Guid orderId) where T : class =>
        Harness.ConsumedAsync<T>(m => OrderIdOf(m) == orderId);

    private async Task<int> RepliesAsync<T>(Guid orderId, int expected) where T : class
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        int count;
        while ((count = Harness.ConsumedCount<T>(m => OrderIdOf(m) == orderId)) < expected && DateTime.UtcNow < deadline)
            await Task.Delay(50);
        return count;
    }

    private static Guid OrderIdOf(object message) => message switch
    {
        StockReserved m => m.OrderId,
        StockReservationFailed m => m.OrderId,
        _ => Guid.Empty,
    };

    private async Task<(int Available, int Reserved)> StockAsync(Guid productId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductDbContext>();
        var stock = await db.Inventory.AsNoTracking().SingleAsync(i => i.ProductId == productId);
        return (stock.Available, stock.Reserved);
    }

    private async Task<ReservationStatus> ReservationStatusAsync(Guid orderId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductDbContext>();
        return (await db.StockReservations.AsNoTracking().SingleAsync(r => r.OrderId == orderId)).Status;
    }
}
