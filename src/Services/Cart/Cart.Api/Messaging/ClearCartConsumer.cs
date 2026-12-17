using MassTransit;
using ShopScale.CartService.Cart;
using ShopScale.Contracts.Cart;

namespace ShopScale.CartService.Messaging;

/// <summary>
/// The order is confirmed: remove the bought quantities from the cart (D8). Items added while the
/// customer was paying stay. Safe to receive twice: the store remembers the OrderId (D55).
/// </summary>
public class ClearCartConsumer(CartStore carts, ILogger<ClearCartConsumer> logger) : IConsumer<ClearCart>
{
    public async Task Consume(ConsumeContext<ClearCart> context)
    {
        var m = context.Message;
        var applied = await carts.RemoveOrderedItemsAsync(m.OrderId, m.UserId,
            m.Items.Select(i => new CartLine(i.ProductId, i.Qty)));
        if (!applied)
            logger.LogDebug("Cart of user {UserId} was already cleared for order {OrderId}", m.UserId, m.OrderId);
    }
}
