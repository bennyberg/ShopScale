namespace ShopScale.Contracts.Orders;

/// <summary>An order was cancelled: out of stock, payment failed or timed out, or by the customer.</summary>
public record OrderCancelled(Guid OrderId, Guid UserId, string Reason) : IOrderMessage;

public record OrderConfirmedItem(Guid ProductId, string Name, int Qty, long UnitPriceCents);

/// <summary>The order is paid and its stock committed.</summary>
public record OrderConfirmed(Guid OrderId, Guid UserId, long TotalCents, string Currency, IReadOnlyList<OrderConfirmedItem> Items) : IOrderMessage;
