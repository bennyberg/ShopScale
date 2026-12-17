using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using ShopScale.Testing;
using Testcontainers.PostgreSql;

namespace ShopScale.User.Tests;

/// <summary>
/// Boots the real User.Api in memory (WebApplicationFactory) against a throwaway
/// Postgres container (Testcontainers), with RabbitMQ replaced by MassTransit's in-memory test
/// harness. Shared by all tests in a class via IClassFixture.
/// </summary>
public class UserApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17").Build();

    public const string AdminEmail = "admin@shopscale.test";
    public const string AdminPassword = "Adm1n-Passw0rd!";

    private readonly string _privateKeyPem = RSA.Create(2048).ExportPkcs8PrivateKeyPem();

    public async Task InitializeAsync() => await _postgres.StartAsync();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // "Development" makes Program.cs apply migrations and seed roles at startup.
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:UserDb", _postgres.GetConnectionString());
        builder.UseSetting("Jwt:PrivateKeyPem", _privateKeyPem);
        builder.UseSetting("Admin:Email", AdminEmail);
        builder.UseSetting("Admin:Password", AdminPassword);
        builder.UseSetting("ConnectionStrings:RabbitMq", "amqp://unused:unused@localhost:5672");
        builder.ConfigureTestServices(services => services.AddShopScaleTestHarness());
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}
