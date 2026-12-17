namespace ShopScale.OrderService.Catalog;

/// <summary>
/// Order's own copy of what it needs to know about a product: name, price and whether it can be sold
/// (DESIGN.md D7, D43). Built from Product's events, so checkout never has to call Product.
/// </summary>
public class ProductCatalogEntry
{
    /// <summary>Placeholder currency for a tombstone. ISO 4217 "XXX" means "no currency".</summary>
    public const string NoCurrency = "XXX";

    public Guid ProductId { get; private set; }
    public string Name { get; private set; } = "";
    public long PriceCents { get; private set; }
    public string Currency { get; private set; } = NoCurrency;

    /// <summary>Product's Version from the last event applied. Older or repeated events are ignored.</summary>
    public long Version { get; private set; }

    public bool IsDeleted { get; private set; }

    /// <summary>When this row was last changed by an event (for troubleshooting).</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Postgres xmin: two consumers updating the same row at once makes one of them retry.</summary>
    public uint RowVersion { get; private set; }

    private ProductCatalogEntry() { } // for EF Core

    public static ProductCatalogEntry Live(Guid productId, string name, long priceCents, string currency, long version, DateTimeOffset now)
    {
        var entry = new ProductCatalogEntry { ProductId = productId };
        entry.SetLive(name, priceCents, currency, version, now);
        return entry;
    }

    /// <summary>
    /// A deleted product we never saw created (the delete arrived first). Kept so that the
    /// late "created" event, which has a lower version, can't bring the product back.
    /// </summary>
    public static ProductCatalogEntry Tombstone(Guid productId, long version, DateTimeOffset now) =>
        new() { ProductId = productId, Version = version, IsDeleted = true, UpdatedAt = now };

    /// <summary>Applies a full-state event if it's newer than what we have. Returns false if ignored.</summary>
    public bool TryApplyState(string name, long priceCents, string currency, long version, DateTimeOffset now)
    {
        if (version <= Version)
            return false;
        SetLive(name, priceCents, currency, version, now);
        return true;
    }

    public bool TryApplyDelete(long version, DateTimeOffset now)
    {
        if (version <= Version)
            return false;
        IsDeleted = true;
        Version = version;
        UpdatedAt = now;
        return true;
    }

    private void SetLive(string name, long priceCents, string currency, long version, DateTimeOffset now)
    {
        Name = name;
        PriceCents = priceCents;
        Currency = currency;
        Version = version;
        IsDeleted = false;
        UpdatedAt = now;
    }
}
