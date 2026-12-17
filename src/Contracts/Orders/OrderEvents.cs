namespace ShopScale.Contracts.Orders;

/// <summary>An order was cancelled: out of stock, payment failed or timed out, or by the customer.</summary>
public record OrderCancelled(Guid OrderId, Guid UserId, string Reason);
