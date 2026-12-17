namespace ShopScale.OrderService.Domain;

/// <summary>
/// Order lifecycle (DESIGN.md §7). The checkout saga moves an order from Submitted through
/// ReservingStock and AwaitingPayment to Confirmed, or to Cancelled.
/// </summary>
public enum OrderStatus
{
    Submitted,
    ReservingStock,
    AwaitingPayment,
    Confirmed,
    Shipped,
    Delivered,
    Cancelled,
}
