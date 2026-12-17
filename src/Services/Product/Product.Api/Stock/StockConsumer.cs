using MassTransit;
using Microsoft.EntityFrameworkCore;
using ShopScale.Contracts.Stock;
using ShopScale.ProductService.Data;
using ShopScale.ProductService.Domain;

namespace ShopScale.ProductService.Stock;

/// <summary>
/// Handles the checkout saga's stock commands (DESIGN.md §6.2 stock rules), on queue "product-stock".
///
/// Every command can arrive twice, so each one first looks at the order's reservation and only acts
/// if it hasn't already. Two orders reserving the same product at once: the Inventory row's xmin
/// check makes one of them fail and retry with fresh numbers, so stock is never oversold.
///
/// Replies are published (not sent back to an address); Order's saga is the only subscriber.
/// The outbox filter around the consumer saves everything, reply included, in one transaction.
/// </summary>
public class StockConsumer(ProductDbContext db, TimeProvider clock, ILogger<StockConsumer> logger)
    : IConsumer<ReserveStock>, IConsumer<ReleaseStock>, IConsumer<CommitStock>
{
    public async Task Consume(ConsumeContext<ReserveStock> context)
    {
        var m = context.Message;
        var existing = await db.StockReservations.FindAsync([m.OrderId], context.CancellationToken);
        if (existing is not null)
        {
            // Duplicate command: same answer as the first time, nothing changes.
            await context.Publish(ReplyFor(existing));
            return;
        }

        // Same product twice in one command counts once, with the quantities added.
        var wanted = m.Items.GroupBy(i => i.ProductId)
            .Select(g => new ReservedItem { ProductId = g.Key, Qty = g.Sum(i => i.Qty) })
            .ToList();
        var ids = wanted.Select(i => i.ProductId).ToList();

        // Stock of products that can still be sold. Deleted or unknown products count as 0 available.
        var stock = await db.Inventory
            .Where(i => ids.Contains(i.ProductId) && !db.Products.Any(p => p.Id == i.ProductId && p.IsDeleted))
            .ToDictionaryAsync(i => i.ProductId, context.CancellationToken);

        var shortItems = wanted
            .Select(w => new ShortItem { ProductId = w.ProductId, Requested = w.Qty, Available = stock.GetValueOrDefault(w.ProductId)?.Available ?? 0 })
            .Where(s => s.Available < s.Requested)
            .ToList();

        var now = clock.GetUtcNow();
        StockReservation reservation;
        if (shortItems.Count > 0)
        {
            reservation = StockReservation.Failed(m.OrderId, wanted, shortItems, now); // all or nothing
        }
        else
        {
            foreach (var item in wanted)
            {
                stock[item.ProductId].Available -= item.Qty;
                stock[item.ProductId].Reserved += item.Qty;
            }
            reservation = StockReservation.Reserved(m.OrderId, wanted, now);
        }

        db.StockReservations.Add(reservation);
        await context.Publish(ReplyFor(reservation));
    }

    public async Task Consume(ConsumeContext<ReleaseStock> context)
    {
        var reservation = await db.StockReservations.FindAsync([context.Message.OrderId], context.CancellationToken);
        if (reservation?.Status != ReservationStatus.Reserved)
        {
            logger.LogDebug("Release for order {OrderId}: nothing reserved ({Status})", context.Message.OrderId, reservation?.Status);
            return;
        }

        var stock = await LoadInventoryAsync(reservation, context.CancellationToken);
        foreach (var item in reservation.Items)
        {
            stock[item.ProductId].Available += item.Qty;
            stock[item.ProductId].Reserved -= item.Qty;
        }
        reservation.MarkReleased(clock.GetUtcNow());
    }

    public async Task Consume(ConsumeContext<CommitStock> context)
    {
        var reservation = await db.StockReservations.FindAsync([context.Message.OrderId], context.CancellationToken);
        if (reservation?.Status != ReservationStatus.Reserved)
        {
            logger.LogDebug("Commit for order {OrderId}: nothing to commit ({Status})", context.Message.OrderId, reservation?.Status);
            return;
        }

        var stock = await LoadInventoryAsync(reservation, context.CancellationToken);
        foreach (var item in reservation.Items)
            stock[item.ProductId].Reserved -= item.Qty; // sold: leaves Reserved, never returns to Available
        reservation.MarkCommitted(clock.GetUtcNow());
    }

    private Task<Dictionary<Guid, Inventory>> LoadInventoryAsync(StockReservation reservation, CancellationToken ct)
    {
        var ids = reservation.Items.Select(i => i.ProductId).ToList();
        return db.Inventory.Where(i => ids.Contains(i.ProductId)).ToDictionaryAsync(i => i.ProductId, ct);
    }

    private static object ReplyFor(StockReservation r) => r.Status == ReservationStatus.Failed
        ? new StockReservationFailed(r.OrderId, "Not enough stock",
            r.ShortItems.Select(s => new FailedStockItem(s.ProductId, s.Requested, s.Available)).ToList())
        : new StockReserved(r.OrderId);
}
