namespace ShopScale.Contracts.Products;

// Events published by the Product service (DESIGN.md §8, D43).
//
// Every event carries the product's Version, which increases by one on each change.
// Consumers keep the highest Version they have seen and ignore anything older or equal,
// so duplicates and out-of-order delivery are harmless (§9.2, §9.4).
//
// Contract rule: only additive changes (new optional fields). A breaking change needs a new type.

/// <summary>A product was added to the catalog.</summary>
public record ProductCreated(Guid ProductId, string Name, long PriceCents, string Currency, long Version);

/// <summary>
/// A product changed (name, price or currency). Carries the full current state, not just the
/// changed fields, so a consumer can apply it even if it never saw ProductCreated (D43).
/// </summary>
public record ProductUpdated(Guid ProductId, string Name, long PriceCents, string Currency, long Version);

/// <summary>A product was (soft-)deleted and can no longer be ordered.</summary>
public record ProductDeleted(Guid ProductId, long Version);
