using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// JWT validation for every service except User (which signs the tokens). DESIGN.md D23.
///
/// Configuration ("Auth" section):
///   Auth:Authority  base URL of the User service, e.g. http://localhost:5090 or http://user:8080
///   Auth:Audience   expected "aud" claim (default "shopscale")
///
/// On first use, ASP.NET downloads {Authority}/.well-known/openid-configuration, follows its
/// jwks_uri to get the public keys, caches them, and re-fetches them when it sees an unknown
/// key id ("kid"), so a key rotation in the User service needs no change here.
/// </summary>
public static class JwtAuthenticationExtensions
{
    public const string AdminPolicy = "admin";
    public const string RoleClaim = "role";
    public const string SubjectClaim = "sub";

    public static TBuilder AddJwtAuthentication<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        var auth = builder.Configuration.GetSection("Auth");
        var authority = auth["Authority"]
            ?? throw new InvalidOperationException("Configuration value 'Auth:Authority' (URL of the User service) is missing.");

        builder.Services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.Authority = authority;
                options.Audience = auth["Audience"] ?? "shopscale";
                // Service-to-service traffic inside Docker/K8s is plain HTTP; TLS ends at the gateway/ingress.
                options.RequireHttpsMetadata = authority.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
                options.MapInboundClaims = false; // keep "sub" and "role" as-is
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                    NameClaimType = SubjectClaim,
                    RoleClaimType = RoleClaim,
                    ClockSkew = TimeSpan.FromSeconds(30),
                };
            });

        builder.Services.AddAuthorizationBuilder()
            .AddPolicy(AdminPolicy, policy => policy.RequireRole("admin"));

        return builder;
    }
}
