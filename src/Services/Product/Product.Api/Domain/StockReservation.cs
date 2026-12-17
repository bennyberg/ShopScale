namespace ShopScale.ProductService.Domain;

public enum ReservationStatus { Reserved, Failed, Released, Committed }

/// <summary>
/// Stock held for one order (DESIGN.md §6.2), keyed by OrderId. Remembering every attempt, failed
/// ones too, is what makes the stock commands safe to deliver twice.
/// </summary>
public class StockReservation
{
    private StockReservation() { } // for EF Core

    public Guid OrderId { get; private set; }
    public ReservationStatus Status { get; private set; }
    public List<ReservedItem> Items { get; private set; } = [];

    /// <summary>Why a reservation failed, kept so a repeated command gets the same answer.</summary>
    public List<ShortItem> ShortItems { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static StockReservation Reserved(Guid orderId, IEnumerable<ReservedItem> items, DateTimeOffset now) =>
        new() { OrderId = orderId, Status = ReservationStatus.Reserved, Items = items.ToList(), CreatedAt = now, UpdatedAt = now };

    public static StockReservation Failed(Guid orderId, IEnumerable<ReservedItem> items, IEnumerable<ShortItem> shortItems, DateTimeOffset now) =>
        new()
        {
            OrderId = orderId, Status = ReservationStatus.Failed, Items = items.ToList(),
            ShortItems = shortItems.ToList(), CreatedAt = now, UpdatedAt = now,
        };

    public void MarkReleased(DateTimeOffset now) { Status = ReservationStatus.Released; UpdatedAt = now; }
    public void MarkCommitted(DateTimeOffset now) { Status = ReservationStatus.Committed; UpdatedAt = now; }
}

public class ReservedItem
{
    public Guid ProductId { get; set; }
    public int Qty { get; set; }
}

public class ShortItem
{
    public Guid ProductId { get; set; }
    public int Requested { get; set; }
    public int Available { get; set; }
}
