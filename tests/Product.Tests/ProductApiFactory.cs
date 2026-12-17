using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Testcontainers.PostgreSql;

namespace ShopScale.Product.Tests;

/// <summary>
/// Runs Product.Api in memory against a throwaway Postgres. Instead of downloading keys from
/// the User service, JwtBearer is given a fixed configuration with a test key, and the tests
/// sign their own tokens with it (same issuer/audience/claims as the User service).
/// </summary>
public class ProductApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private const string Issuer = "shopscale-user";
    private const string Audience = "shopscale";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17").Build();
    private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "test-key" };

    public async Task InitializeAsync() => await _postgres.StartAsync();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development"); // applies migrations at startup
        builder.UseSetting("ConnectionStrings:ProductDb", _postgres.GetConnectionString());
        builder.UseSetting("SeedSampleData", "false"); // tests create their own data
        builder.UseSetting("Auth:Authority", "http://user.invalid"); // never contacted, see below

        builder.ConfigureTestServices(services =>
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                // A static configuration manager hands JwtBearer our test key directly,
                // so it never tries to download the discovery document from Auth:Authority.
                var config = new OpenIdConnectConfiguration { Issuer = Issuer };
                config.SigningKeys.Add(_key);
                options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(config);
            }));
    }

    public string CreateToken(params string[] roles)
    {
        var claims = new List<Claim>
        {
            new("sub", Guid.NewGuid().ToString()),
            new("email", "test@example.com"),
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

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}
