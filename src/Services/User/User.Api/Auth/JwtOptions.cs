using System.ComponentModel.DataAnnotations;

namespace ShopScale.User.Api.Auth;

/// <summary>
/// Strongly typed settings bound from the "Jwt" configuration section (Options pattern).
/// Validated at startup, so a missing key fails fast instead of on the first login.
/// </summary>
public class JwtOptions
{
    public const string SectionName = "Jwt";

    [Required] public string Issuer { get; set; } = "";
    [Required] public string Audience { get; set; } = "";

    /// <summary>RSA private key in PEM format. Comes from user-secrets / env vars, never from a committed file.</summary>
    [Required] public string PrivateKeyPem { get; set; } = "";

    [Range(1, 60)] public int AccessTokenMinutes { get; set; } = 15;
    [Range(1, 90)] public int RefreshTokenDays { get; set; } = 7;
}
