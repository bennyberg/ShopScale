using MassTransit;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using ShopScale.Contracts.Stock;
using ShopScale.OrderService.Checkout.Saga;
using ShopScale.OrderService.Data;
using ShopScale.OrderService.Domain;

namespace ShopScale.OrderService.Checkout;

public enum CheckoutError { EmptyCart, UnavailableProducts, MixedCurrencies }

public record CheckoutResult(Order? Order, CheckoutError? Error = null, IReadOnlyList<Guid>? UnavailableProductIds = null)
{
    public static CheckoutResult Ok(Order order) => new(order);
    public static CheckoutResult Fail(CheckoutError error, IReadOnlyList<Guid>? ids = null) => new(null, error, ids);
}

/// <summary>
/// Turns the user's cart into an order (DESIGN.md §6.4) and starts the checkout saga (§7).
/// The cart is NOT cleared (D8: only after confirmation).
/// </summary>
public class CheckoutService(
    OrderDbContext db,
    ICartClient cart,
    IProductPriceSource prices,
    TimeProvider clock,
    IPublishEndpoint publisher)
{
    public async Task<CheckoutResult> CheckoutAsync(Guid userId, string idempotencyKey, CancellationToken ct)
    {
        // 1. Same key again? Return the order it created (D34).
        var existing = await FindAsync(userId, idempotencyKey, ct);
        if (existing is not null)
            return CheckoutResult.Ok(existing);

        // 2. What's in the cart?
        var cartLines = await cart.GetCartAsync(userId, ct);
        if (cartLines.Count == 0)
            return CheckoutResult.Fail(CheckoutError.EmptyCart);

        // 3. Price every line. Unknown or deleted products reject the whole checkout.
        var priced = await prices.GetPricesAsync(cartLines.Select(l => l.ProductId).ToList(), ct);
        var unavailable = cartLines.Where(l => !priced.ContainsKey(l.ProductId)).Select(l => l.ProductId).ToList();
        if (unavailable.Count > 0)
            return CheckoutResult.Fail(CheckoutError.UnavailableProducts, unavailable);

        var currencies = priced.Values.Select(p => p.Currency).Distinct().ToList();
        if (currencies.Count > 1)
            return CheckoutResult.Fail(CheckoutError.MixedCurrencies); // multi-currency is a non-goal

        // 4. Snapshot names and prices into the order.
        var lines = cartLines.Select(l =>
        {
            var p = priced[l.ProductId];
            return new OrderLine(p.ProductId, p.Name, l.Qty, p.PriceCents);
        });
        var order = Order.Submit(userId, idempotencyKey, currencies[0], lines, clock.GetUtcNow());

        db.Orders.Add(order);
        // Starts the saga. Goes into the outbox and commits with the order: no order without a saga.
        await publisher.Publish(new OrderSubmitted(order.Id,
            order.Lines.Select(l => new StockItem(l.ProductId, l.Qty)).ToList()), ct);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // A parallel request with the same key won the race; return its order.
            db.ChangeTracker.Clear();
            return CheckoutResult.Ok((await FindAsync(userId, idempotencyKey, ct))!);
        }

        return CheckoutResult.Ok(order);
    }

    private Task<Order?> FindAsync(Guid userId, string key, CancellationToken ct) =>
        db.Orders.AsNoTracking().SingleOrDefaultAsync(o => o.UserId == userId && o.IdempotencyKey == key, ct);
}
