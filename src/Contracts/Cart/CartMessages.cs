namespace ShopScale.Contracts.Cart;

/// <summary>Where the cart commands go: the Cart service's command queue.</summary>
public static class CartQueue
{
    public const string Name = "cart-commands";
    public static readonly Uri Address = new($"queue:{Name}");
}

public record CartItem(Guid ProductId, int Qty);

/// <summary>
/// The order is confirmed: subtract the ordered quantities from the user's cart and drop lines
/// that reach 0 (D8). OrderId makes a repeated command a no-op (D55).
/// </summary>
public record ClearCart(Guid OrderId, Guid UserId, IReadOnlyList<CartItem> Items) : IOrderMessage;
