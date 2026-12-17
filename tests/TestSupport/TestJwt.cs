using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace ShopScale.Testing;

/// <summary>
/// Stands in for the User service in other services' tests: signs tokens with a test key
/// (same issuer, audience and claims as User) and makes JwtBearer trust that key instead of
/// downloading keys from Auth:Authority.
/// </summary>
public sealed class TestJwt
{
    public const string Issuer = "shopscale-user";
    public const string Audience = "shopscale";

    /// <summary>Put this in Auth:Authority. It is never contacted.</summary>
    public const string Authority = "http://user.invalid";

    private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "test-key" };

    /// <summary>Call from ConfigureTestServices.</summary>
    public void ConfigureJwtBearer(IServiceCollection services) =>
        services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
        {
            // A static configuration manager hands JwtBearer our test key directly,
            // so it never tries to download the discovery document from Auth:Authority.
            var config = new OpenIdConnectConfiguration { Issuer = Issuer };
            config.SigningKeys.Add(_key);
            options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(config);
        });

    public string CreateToken(params string[] roles) => CreateToken(Guid.NewGuid(), roles);

    public string CreateToken(Guid userId, params string[] roles)
    {
        var claims = new List<Claim>
        {
            new("sub", userId.ToString()),
            new("email", $"{userId:N}@example.com"),
        };
        claims.AddRange(roles.Select(r => new Claim("role", r)));

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = Issuer,
            Audience = Audience,
            Expires = DateTime.UtcNow.AddMinutes(5),
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256),
        });
    }
}
