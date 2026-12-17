using System.Net.Http.Headers;
using System.Net.Http.Json;
using MassTransit;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;
using ShopScale.CartService.Contracts;
using ShopScale.Contracts.Cart;

namespace ShopScale.Cart.Tests;

/// <summary>ClearCart from the checkout saga: subtract what was ordered, once per order (D8, D55).</summary>
public class ClearCartTests(CartApiFactory factory) : IClassFixture<CartApiFactory>
{
    private ITestHarness Harness => factory.Services.GetRequiredService<ITestHarness>();

    [Fact]
    public async Task Subtracts_ordered_quantities_and_keeps_items_added_during_payment()
    {
        var (client, userId) = NewUser();
        Guid lamp = Guid.NewGuid(), mug = Guid.NewGuid(), addedLater = Guid.NewGuid();
        await AddAsync(client, lamp, 3);
        await AddAsync(client, mug, 1);
        await AddAsync(client, addedLater, 2);

        await ClearAsync(new ClearCart(Guid.NewGuid(), userId, [new CartItem(lamp, 2), new CartItem(mug, 1)]));

        Assert.Equal(new Dictionary<Guid, int> { [lamp] = 1, [addedLater] = 2 }, await CartAsync(client));
    }

    [Fact]
    public async Task Repeated_command_for_the_same_order_subtracts_once()
    {
        var (client, userId) = NewUser();
        var lamp = Guid.NewGuid();
        await AddAsync(client, lamp, 5);
        var command = new ClearCart(Guid.NewGuid(), userId, [new CartItem(lamp, 2)]);

        await ClearAsync(command);
        await ClearAsync(command);

        Assert.Equal(new Dictionary<Guid, int> { [lamp] = 3 }, await CartAsync(client));
    }

    [Fact]
    public async Task Items_no_longer_in_the_cart_are_skipped()
    {
        var (client, userId) = NewUser();
        var removedByUser = Guid.NewGuid();

        await ClearAsync(new ClearCart(Guid.NewGuid(), userId, [new CartItem(removedByUser, 1)]));

        Assert.Empty(await CartAsync(client));
    }

    // ---------- helpers ----------

    /// <summary>Sends ClearCart to Cart's queue and waits until it has been handled.</summary>
    private async Task ClearAsync(ClearCart command)
    {
        var messageId = NewId.NextGuid();
        var endpoint = await Harness.Bus.GetSendEndpoint(CartQueue.Address);
        await endpoint.Send(command, ctx => ctx.MessageId = messageId);
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!Harness.Consumed.Select<ClearCart>(x => x.Context.MessageId == messageId).Any())
        {
            Assert.True(DateTime.UtcNow < deadline, "ClearCart was not handled within 15 s.");
            await Task.Delay(25);
        }
    }

    private (HttpClient Client, Guid UserId) NewUser()
    {
        var userId = Guid.NewGuid();
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Jwt.CreateToken(userId, "customer"));
        return (client, userId);
    }

    private static async Task AddAsync(HttpClient client, Guid productId, int qty) =>
        (await client.PostAsJsonAsync("/cart/items", new AddCartItemRequest(productId, qty))).EnsureSuccessStatusCode();

    private static async Task<Dictionary<Guid, int>> CartAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<CartResponse>("/cart"))!.Items.ToDictionary(i => i.ProductId, i => i.Qty);
}
