using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ShopScale.User.Api.Data;
using ShopScale.User.Api.Domain;

namespace ShopScale.User.Api.Auth;

public enum RefreshOutcome { Success, Invalid, ReuseDetected }

public record RefreshResult(RefreshOutcome Outcome, Guid UserId = default, string? NewToken = null);

/// <summary>
/// Issues, rotates and revokes refresh tokens (DESIGN.md D17).
/// The client gets a random 256-bit token; the database stores only its SHA-256 hash.
/// </summary>
public class RefreshTokenService(UserDbContext db, IOptions<JwtOptions> options, TimeProvider clock)
{
    private readonly JwtOptions _options = options.Value;

    /// <summary>Starts a new token family (called on login).</summary>
    public async Task<string> IssueAsync(Guid userId, CancellationToken ct)
    {
        var (raw, entity) = NewToken(userId, familyId: Guid.NewGuid());
        db.RefreshTokens.Add(entity);
        await db.SaveChangesAsync(ct);
        return raw;
    }

    /// <summary>
    /// Exchanges a valid refresh token for a new one in the same family.
    /// Presenting an already-revoked token means it was stolen or replayed,
    /// so every token in that family is revoked.
    /// </summary>
    public async Task<RefreshResult> RotateAsync(string rawToken, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var existing = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == Hash(rawToken), ct);
        if (existing is null)
            return new(RefreshOutcome.Invalid);

        if (existing.RevokedAt is not null)
        {
            await RevokeFamilyAsync(existing.FamilyId, now, ct);
            return new(RefreshOutcome.ReuseDetected);
        }

        if (!existing.IsActive(now))
            return new(RefreshOutcome.Invalid);

        var (raw, replacement) = NewToken(existing.UserId, existing.FamilyId);
        existing.RevokedAt = now;
        existing.ReplacedById = replacement.Id;
        db.RefreshTokens.Add(replacement);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Two requests tried to rotate the same token at once; only one may win.
            return new(RefreshOutcome.Invalid);
        }

        return new(RefreshOutcome.Success, existing.UserId, raw);
    }

    /// <summary>Revokes the token (logout). Unknown or already revoked tokens are ignored.</summary>
    public async Task RevokeAsync(string rawToken, CancellationToken ct)
    {
        var token = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == Hash(rawToken), ct);
        if (token is { RevokedAt: null })
        {
            token.RevokedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
        }
    }

    private async Task RevokeFamilyAsync(Guid familyId, DateTimeOffset now, CancellationToken ct) =>
        await db.RefreshTokens
            .Where(t => t.FamilyId == familyId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);

    private (string Raw, RefreshToken Entity) NewToken(Guid userId, Guid familyId)
    {
        var raw = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var now = clock.GetUtcNow();
        return (raw, new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            FamilyId = familyId,
            TokenHash = Hash(raw),
            CreatedAt = now,
            ExpiresAt = now.AddDays(_options.RefreshTokenDays),
        });
    }

    private static string Hash(string raw) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
}
