namespace ShopScale.OrderService.Domain;

/// <summary>
/// An order with a snapshot of what was bought and at what price. The status rules live here
/// (not in controllers), so every caller gets the same rules (D35).
/// </summary>
public class Order
{
    private Order() { } // for EF Core

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }

    /// <summary>The client's Idempotency-Key header. Unique per user (D34).</summary>
    public string IdempotencyKey { get; private set; } = "";

    public OrderStatus Status { get; private set; }
    public string? CancelReason { get; private set; }

    public long TotalCents { get; private set; }
    public string Currency { get; private set; } = "";

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Concurrency token (Postgres xmin): a cancel and a ship can't both win.</summary>
    public uint RowVersion { get; private set; }

    private readonly List<OrderLine> _lines = [];
    public IReadOnlyList<OrderLine> Lines => _lines;

    public static Order Submit(Guid userId, string idempotencyKey, string currency, IEnumerable<OrderLine> lines, DateTimeOffset now)
    {
        var order = new Order
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            IdempotencyKey = idempotencyKey,
            Status = OrderStatus.Submitted,
            Currency = currency,
            CreatedAt = now,
            UpdatedAt = now,
        };
        order._lines.AddRange(lines);
        if (order._lines.Count == 0)
            throw new ArgumentException("An order needs at least one line.", nameof(lines));

        order.TotalCents = order._lines.Sum(l => l.LineTotalCents);
        return order;
    }

    /// <summary>The customer may cancel until payment has succeeded (DESIGN.md §6.4, D49).</summary>
    public bool CanBeCancelledByCustomer =>
        Status is OrderStatus.Submitted or OrderStatus.ReservingStock or OrderStatus.AwaitingPayment;

    // ---------- checkout saga steps (DESIGN.md §7). Each refuses to run from the wrong status. ----------

    public bool TryStartReservingStock(DateTimeOffset now) => TryMove(OrderStatus.Submitted, OrderStatus.ReservingStock, now);

    public bool TryAwaitPayment(DateTimeOffset now) => TryMove(OrderStatus.ReservingStock, OrderStatus.AwaitingPayment, now);

    public bool TryConfirm(DateTimeOffset now) => TryMove(OrderStatus.AwaitingPayment, OrderStatus.Confirmed, now);

    private bool TryMove(OrderStatus from, OrderStatus to, DateTimeOffset now)
    {
        if (Status != from)
            return false;
        Status = to;
        UpdatedAt = now;
        return true;
    }

    public bool TryCancel(string reason, DateTimeOffset now)
    {
        if (!CanBeCancelledByCustomer)
            return false;

        Status = OrderStatus.Cancelled;
        CancelReason = reason;
        UpdatedAt = now;
        return true;
    }

    /// <summary>Admin: Confirmed -> Shipped -> Delivered. Anything else is refused.</summary>
    public bool TryAdvanceTo(OrderStatus target, DateTimeOffset now)
    {
        var allowed = (Status, target) is (OrderStatus.Confirmed, OrderStatus.Shipped)
                                       or (OrderStatus.Shipped, OrderStatus.Delivered);
        if (!allowed)
            return false;

        Status = target;
        UpdatedAt = now;
        return true;
    }

    /// <summary>
    /// Only for tests: puts the order in any state. Kept internal so nothing else can skip the rules above.
    /// </summary>
    internal void ForceStatus(OrderStatus status) => Status = status;
}
