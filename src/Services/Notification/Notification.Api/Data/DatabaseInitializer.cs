using Microsoft.EntityFrameworkCore;

namespace ShopScale.NotificationService.Data;

public static class DatabaseInitializer
{
    /// <summary>Applies pending migrations (D39).</summary>
    public static async Task InitializeAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        await db.Database.MigrateAsync();
    }
}
