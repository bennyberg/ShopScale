using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using ShopScale.Testing;
using Testcontainers.PostgreSql;

namespace ShopScale.Product.Tests;

/// <summary>
/// Runs Product.Api in memory against a throwaway Postgres, with tokens signed by a test key
/// instead of the real User service (see <see cref="TestJwt"/>).
/// </summary>
public class ProductApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17").Build();

    public TestJwt Jwt { get; } = new();

    public async Task InitializeAsync() => await _postgres.StartAsync();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development"); // applies migrations at startup
        builder.UseSetting("ConnectionStrings:ProductDb", _postgres.GetConnectionString());
        builder.UseSetting("SeedSampleData", "false"); // tests create their own data
        builder.UseSetting("Auth:Authority", TestJwt.Authority);
        builder.ConfigureTestServices(Jwt.ConfigureJwtBearer);
    }

    public string CreateToken(params string[] roles) => Jwt.CreateToken(roles);

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}
