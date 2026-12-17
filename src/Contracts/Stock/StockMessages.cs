namespace ShopScale.Contracts.Stock;

/// <summary>Where the stock commands go: Product's stock queue (DESIGN.md §8, D51).</summary>
public static class StockQueue
{
    public const string Name = "product-stock";
    public static readonly Uri Address = new($"queue:{Name}");
}

public record StockItem(Guid ProductId, int Qty);

// ---------- commands: Order -> Product ----------

/// <summary>Reserve every item, or none of them. Repeating it for the same OrderId changes nothing.</summary>
public record ReserveStock(Guid OrderId, IReadOnlyList<StockItem> Items) : IOrderMessage;

/// <summary>Give an uncommitted reservation back. No-op if there is none.</summary>
public record ReleaseStock(Guid OrderId) : IOrderMessage;

/// <summary>The order is paid: the reserved units are sold. No-op if already committed.</summary>
public record CommitStock(Guid OrderId) : IOrderMessage;

// ---------- replies: Product -> Order ----------

public record StockReserved(Guid OrderId) : IOrderMessage;

public record FailedStockItem(Guid ProductId, int Requested, int Available);

public record StockReservationFailed(Guid OrderId, string Reason, IReadOnlyList<FailedStockItem> FailedItems) : IOrderMessage;
