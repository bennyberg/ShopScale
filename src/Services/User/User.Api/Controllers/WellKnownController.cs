using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using ShopScale.User.Api.Auth;

namespace ShopScale.User.Api.Controllers;

/// <summary>
/// Public endpoints other services use to verify our tokens (DESIGN.md D23).
/// </summary>
[ApiController]
public class WellKnownController(SigningKeyProvider keys, IOptions<JwtOptions> jwt) : ControllerBase
{
    /// <summary>
    /// A minimal OpenID Connect discovery document. We are not a full OpenID provider;
    /// this exists so ASP.NET's JwtBearer handler in other services can find our keys
    /// with just Authority = "http://user". It reads "issuer" and "jwks_uri".
    /// </summary>
    [HttpGet("/.well-known/openid-configuration")]
    public IActionResult Discovery() => Ok(new Dictionary<string, object>
    {
        ["issuer"] = jwt.Value.Issuer,
        // Built from the incoming request, so it is right for whoever asks
        // (localhost in dev, http://user:8080 inside Docker).
        ["jwks_uri"] = $"{Request.Scheme}://{Request.Host}/.well-known/jwks.json",
        ["id_token_signing_alg_values_supported"] = new[] { "RS256" },
    });

    /// <summary>
    /// Publishes the public signing key as a JSON Web Key Set. Other services download this
    /// to verify tokens without ever seeing the private key.
    /// </summary>
    [HttpGet("/.well-known/jwks.json")]
    public IActionResult Jwks()
    {
        var jwk = keys.GetPublicJwk();
        // Return only public RSA fields explicitly, so private parameters can never leak.
        return Ok(new
        {
            keys = new[]
            {
                new { kty = jwk.Kty, use = jwk.Use, alg = jwk.Alg, kid = jwk.Kid, n = jwk.N, e = jwk.E },
            },
        });
    }
}
