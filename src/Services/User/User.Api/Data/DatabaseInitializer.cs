using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ShopScale.User.Api.Domain;

namespace ShopScale.User.Api.Data;

public static class DatabaseInitializer
{
    /// <summary>Applies pending EF Core migrations and seeds the roles.</summary>
    public static async Task InitializeAsync(IServiceProvider services)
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
    }
}
