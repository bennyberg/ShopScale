namespace ShopScale.ProductService.Domain;

/// <summary>A catalog entry. Stock lives in <see cref="Inventory"/>, not here (DESIGN.md D27).</summary>
public class Product
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public string Description { get; set; } = "";

    /// <summary>Price in minor units (cents) + ISO 4217 currency code (DESIGN.md D13).</summary>
    public long PriceCents { get; set; }
    public required string Currency { get; set; }

    /// <summary>Soft delete (D24): hidden from the catalog, but the row stays for old orders and events.</summary>
    public bool IsDeleted { get; set; }

    /// <summary>
    /// Increases by one on every change. Phase 2 puts it on ProductCreated/PriceChanged/Deleted
    /// events, so Order's projection can ignore events that arrive out of order (DESIGN.md §9.4).
    /// </summary>
    public long Version { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Many-to-many (D25). EF Core creates the ProductCategories join table.</summary>
    public List<Category> Categories { get; set; } = [];

    public Inventory? Inventory { get; set; }
}
