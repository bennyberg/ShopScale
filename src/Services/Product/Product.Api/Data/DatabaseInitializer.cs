using MassTransit;
using Microsoft.EntityFrameworkCore;
using ShopScale.ProductService.Domain;

namespace ShopScale.ProductService.Data;

public static class DatabaseInitializer
{
    /// <summary>Applies pending migrations and, if enabled, seeds a sample catalog into an empty database (D28).</summary>
    public static async Task InitializeAsync(IServiceProvider services, bool seedSampleData, ILogger logger)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductDbContext>();
        await db.Database.MigrateAsync();

        if (!seedSampleData || await db.Categories.AnyAsync())
            return;

        var catalog = SampleCatalog.Create(TimeProvider.System.GetUtcNow());
        db.Products.AddRange(catalog);

        // Seeded products are announced like any other, so Order's price catalog fills up too.
        var publisher = scope.ServiceProvider.GetRequiredService<IPublishEndpoint>();
        foreach (var product in catalog)
            await publisher.Publish(ProductEvents.Created(product));

        await db.SaveChangesAsync();
        logger.LogInformation("Seeded sample catalog with {ProductCount} products", catalog.Count);
    }
}
