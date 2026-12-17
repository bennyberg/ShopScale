using MassTransit;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ShopScale.User.Api.Domain;

namespace ShopScale.User.Api.Data;

public static class DatabaseInitializer
{
    /// <summary>Applies pending EF Core migrations, seeds the roles and the configured admin.</summary>
    public static async Task InitializeAsync(IServiceProvider services, IConfiguration configuration, ILogger logger)
    {
        // Scoped services (DbContext, RoleManager) need a scope outside of an HTTP request.
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<UserDbContext>();
        await db.Database.MigrateAsync();

        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        foreach (var role in Roles.All)
        {
            if (!await roleManager.RoleExistsAsync(role))
                await roleManager.CreateAsync(new IdentityRole<Guid>(role));
        }

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var publisher = scope.ServiceProvider.GetRequiredService<IPublishEndpoint>();
        await EnsureAdminAsync(db, userManager, publisher, configuration, logger);
    }

    /// <summary>
    /// If Admin:Email and Admin:Password are configured (user-secrets, AppHost parameters,
    /// environment variables), make sure that account exists and has the admin role.
    /// An existing account with that email is promoted; its password is left unchanged.
    /// </summary>
    private static async Task EnsureAdminAsync(
        UserDbContext db, UserManager<AppUser> userManager, IPublishEndpoint publisher, IConfiguration configuration, ILogger logger)
    {
        var email = configuration["Admin:Email"];
        var password = configuration["Admin:Password"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
            return;

        var admin = await userManager.FindByEmailAsync(email);
        if (admin is null)
        {
            admin = new AppUser { Id = Guid.NewGuid(), UserName = email, Email = email, Name = "Administrator" };
            // Like registration: the account and its UserRegistered event are saved together (D57).
            await using var transaction = await db.Database.BeginTransactionAsync();
            var created = await userManager.CreateAsync(admin, password);
            if (!created.Succeeded)
                throw new InvalidOperationException(
                    "Could not create the configured admin: " + string.Join("; ", created.Errors.Select(e => e.Description)));
            await publisher.Publish(UserEvents.Registered(admin));
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            logger.LogInformation("Created admin account {AdminEmail}", email);
        }

        // The admin also gets "customer", so the same account can shop.
        foreach (var role in Roles.All)
        {
            if (!await userManager.IsInRoleAsync(admin, role))
                await userManager.AddToRoleAsync(admin, role);
        }
    }
}
