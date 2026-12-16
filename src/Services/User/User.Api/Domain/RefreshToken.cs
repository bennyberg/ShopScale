namespace ShopScale.User.Api.Domain;

/// <summary>
/// A refresh token. Only the SHA-256 hash of the token is stored, so a database leak
/// does not leak usable tokens. All tokens created from one login share a FamilyId:
/// if a revoked token is ever presented again, the whole family is revoked (reuse detection).
/// </summary>
public class RefreshToken
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public required string TokenHash { get; set; }
    public Guid FamilyId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public Guid? ReplacedById { get; set; }

    /// <summary>Concurrency token (mapped to Postgres' xmin system column): stops two parallel refreshes both succeeding.</summary>
    public uint Version { get; set; }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;
}
