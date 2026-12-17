namespace ShopScale.OrderService.Domain;

/// <summary>
/// One product in an order. Name and price are copied at checkout (a snapshot), so later
/// price changes or deletions in the catalog never change an existing order.
/// </summary>
public class OrderLine
{
    private OrderLine() { } // for EF Core

    public OrderLine(Guid productId, string name, int qty, long unitPriceCents)
    {
        if (qty <= 0) throw new ArgumentOutOfRangeException(nameof(qty));
        if (unitPriceCents < 0) throw new ArgumentOutOfRangeException(nameof(unitPriceCents));

        Id = Guid.NewGuid();
        ProductId = productId;
        Name = name;
        Qty = qty;
        UnitPriceCents = unitPriceCents;
    }

    public Guid Id { get; private set; }
    public Guid ProductId { get; private set; }
    public string Name { get; private set; } = "";
    public int Qty { get; private set; }
    public long UnitPriceCents { get; private set; }

    public long LineTotalCents => UnitPriceCents * Qty;
}
