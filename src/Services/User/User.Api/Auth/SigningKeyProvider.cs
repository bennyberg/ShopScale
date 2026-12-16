using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace ShopScale.User.Api.Auth;

/// <summary>
/// Loads the RSA key once (registered as a singleton) and exposes:
///  - the private key, used only by this service to sign tokens;
///  - the public key, published via JWKS so other services can verify tokens.
/// The key id ("kid") is the RFC 7638 thumbprint of the public key, so it is stable
/// for a given key and changes automatically when the key is rotated.
/// </summary>
public sealed class SigningKeyProvider : IDisposable
{
    private readonly RSA _rsa;

    public SigningKeyProvider(IOptions<JwtOptions> options)
    {
        _rsa = RSA.Create();
        _rsa.ImportFromPem(options.Value.PrivateKeyPem);

        PublicKey = new RsaSecurityKey(_rsa.ExportParameters(includePrivateParameters: false));
        var kid = Base64UrlEncoder.Encode(
            JsonWebKeyConverter.ConvertFromRSASecurityKey(PublicKey).ComputeJwkThumbprint());
        PublicKey.KeyId = kid;

        SigningKey = new RsaSecurityKey(_rsa) { KeyId = kid };
        SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.RsaSha256);
    }

    public RsaSecurityKey SigningKey { get; }
    public RsaSecurityKey PublicKey { get; }
    public SigningCredentials SigningCredentials { get; }

    /// <summary>The public key as a JSON Web Key (no private parameters).</summary>
    public JsonWebKey GetPublicJwk()
    {
        var jwk = JsonWebKeyConverter.ConvertFromRSASecurityKey(PublicKey);
        jwk.Use = "sig";
        jwk.Alg = SecurityAlgorithms.RsaSha256;
        return jwk;
    }

    public void Dispose() => _rsa.Dispose();
}
