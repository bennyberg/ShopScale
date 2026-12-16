using Microsoft.AspNetCore.Mvc;
using ShopScale.User.Api.Auth;

namespace ShopScale.User.Api.Controllers;

/// <summary>
/// Publishes the public signing key as a JSON Web Key Set. The Gateway and other services
/// download this to verify tokens without ever seeing the private key.
/// </summary>
[ApiController]
public class JwksController(SigningKeyProvider keys) : ControllerBase
{
    [HttpGet("/.well-known/jwks.json")]
    public IActionResult Get()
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
