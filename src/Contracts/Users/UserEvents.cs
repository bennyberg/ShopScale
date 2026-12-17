namespace ShopScale.Contracts.Users;

// Events published by the User service (DESIGN.md §8, D57).
//
// Every event carries the user's contact Version, which increases by one whenever the name,
// email or phone changes. Consumers keep the highest Version they have seen and ignore anything
// older or equal, so duplicates and out-of-order delivery are harmless (§9.2, §9.4).
//
// Contract rule: only additive changes (new optional fields). A breaking change needs a new type.

/// <summary>A new account was created (registration, or the configured admin at startup).</summary>
public record UserRegistered(Guid UserId, string Email, string? Phone, string Name, long Version);

/// <summary>
/// The user's contact details changed. Carries the full current state (like ProductUpdated, D43),
/// so a consumer can apply it even if it never saw UserRegistered. Also sent by the republish (D46).
/// </summary>
public record UserContactChanged(Guid UserId, string Email, string? Phone, string Name, long Version);

/// <summary>The account was deleted: consumers must forget the user's contact details.</summary>
public record UserDeleted(Guid UserId, long Version);
