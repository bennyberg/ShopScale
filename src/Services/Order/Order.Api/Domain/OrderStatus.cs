namespace ShopScale.OrderService.Domain;

/// <summary>
/// Order lifecycle (DESIGN.md §7). In Phase 1 orders stay Submitted until cancelled;
/// the Phase 2 saga moves them through ReservingStock and AwaitingPayment to Confirmed.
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
