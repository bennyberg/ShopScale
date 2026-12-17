using MassTransit;
using Microsoft.EntityFrameworkCore;
using ShopScale.Contracts.Products;
using ShopScale.OrderService.Data;

namespace ShopScale.OrderService.Catalog;

/// <summary>
/// Keeps <see cref="ProductCatalogEntry"/> rows in step with Product's events (D43).
///
/// RabbitMQ doesn't promise order, and messages can arrive twice, so every event carries the
/// product's Version and we only apply an event that is newer than the stored row. That makes
/// the result the same whatever order the events arrive in.
///
/// No SaveChanges here: the EF outbox filter around every consumer (ServiceDefaults, D44) saves
/// our changes and records the message in the inbox in one transaction, after Consume returns.
/// If two events for a new product race and both try to insert, one fails on the primary key,
/// is retried (§9.3), and then finds the row.
/// </summary>
public class ProductCatalogConsumer(OrderDbContext db, TimeProvider clock, ILogger<ProductCatalogConsumer> logger)
    : IConsumer<ProductCreated>, IConsumer<ProductUpdated>, IConsumer<ProductDeleted>
{
    public Task Consume(ConsumeContext<ProductCreated> context)
    {
        var m = context.Message;
        return ApplyStateAsync(m.ProductId, m.Name, m.PriceCents, m.Currency, m.Version, context.CancellationToken);
    }

    public Task Consume(ConsumeContext<ProductUpdated> context)
    {
        var m = context.Message;
        return ApplyStateAsync(m.ProductId, m.Name, m.PriceCents, m.Currency, m.Version, context.CancellationToken);
    }

    public async Task Consume(ConsumeContext<ProductDeleted> context)
    {
        var m = context.Message;
        var now = clock.GetUtcNow();
        var entry = await db.ProductCatalog.FindAsync([m.ProductId], context.CancellationToken);

        if (entry is null)
            db.ProductCatalog.Add(ProductCatalogEntry.Tombstone(m.ProductId, m.Version, now));
        else if (!entry.TryApplyDelete(m.Version, now))
            LogIgnored(m.ProductId, m.Version, entry.Version);
    }

    private async Task ApplyStateAsync(Guid productId, string name, long priceCents, string currency, long version, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var entry = await db.ProductCatalog.FindAsync([productId], ct);

        if (entry is null)
            db.ProductCatalog.Add(ProductCatalogEntry.Live(productId, name, priceCents, currency, version, now));
        else if (!entry.TryApplyState(name, priceCents, currency, version, now))
            LogIgnored(productId, version, entry.Version);
    }

    private void LogIgnored(Guid productId, long version, long stored) =>
        logger.LogDebug("Ignored product {ProductId} event v{Version}: already at v{StoredVersion}", productId, version, stored);
}
