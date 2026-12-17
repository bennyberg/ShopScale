using MassTransit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShopScale.OrderService.Checkout;
using ShopScale.OrderService.Checkout.Saga;
using ShopScale.OrderService.Contracts;
using ShopScale.OrderService.Data;
using ShopScale.OrderService.Domain;
using static Microsoft.Extensions.Hosting.JwtAuthenticationExtensions;

namespace ShopScale.OrderService.Controllers;

[ApiController]
[Route("orders")]
[Authorize]
public class OrdersController(OrderDbContext db, CheckoutService checkout, TimeProvider clock, IPublishEndpoint publisher) : ControllerBase
{
    public const string IdempotencyHeader = "Idempotency-Key";

    private Guid UserId => Guid.Parse(User.FindFirst(SubjectClaim)!.Value);
    private bool IsAdmin => User.IsInRole("admin");

    /// <summary>
    /// Creates an order from the user's cart. 202 Accepted: in Phase 2 the order is confirmed
    /// later by the saga, and clients poll GET /orders/{orderId}. Repeating the call with the same
    /// Idempotency-Key returns the same order (D34).
    /// </summary>
    [HttpPost("checkout")]
    [ProducesResponseType<CheckoutResponse>(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Checkout(
        [FromHeader(Name = IdempotencyHeader)] string? idempotencyKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 100)
            return Problem(statusCode: StatusCodes.Status400BadRequest,
                title: $"The {IdempotencyHeader} header is required (1-100 characters), e.g. a new GUID per checkout attempt.");

        CheckoutResult result;
        try
        {
            result = await checkout.CheckoutAsync(UserId, idempotencyKey, ct);
        }
        catch (DependencyUnavailableException ex)
        {
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: ex.Message);
        }

        if (result.Error is { } error)
        {
            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status422UnprocessableEntity,
                Title = error switch
                {
                    CheckoutError.EmptyCart => "The cart is empty.",
                    CheckoutError.UnavailableProducts => "Some products in the cart are no longer available.",
                    _ => "All products in one order must have the same currency.",
                },
            };
            if (result.UnavailableProductIds is { } ids)
                problem.Extensions["unavailableProductIds"] = ids;
            return UnprocessableEntity(problem);
        }

        var order = result.Order!;
        RequestContextTelemetry.TagOrder(order.Id); // the checkout span becomes searchable by order.id (D60)
        return AcceptedAtAction(nameof(Get), new { orderId = order.Id }, new CheckoutResponse(order.Id, order.Status.ToString()));
    }

    /// <summary>The signed-in user's orders, newest first.</summary>
    [HttpGet]
    public async Task<PagedResponse<OrderResponse>> List([FromQuery] OrderListQuery query, CancellationToken ct)
    {
        var mine = db.Orders.AsNoTracking().Where(o => o.UserId == UserId);
        var total = await mine.CountAsync(ct);
        var orders = await mine
            .OrderByDescending(o => o.CreatedAt).ThenBy(o => o.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(ct);

        return new PagedResponse<OrderResponse>(orders.Select(OrderResponse.From).ToList(), query.Page, query.PageSize, total);
    }

    /// <summary>Customers see their own orders; admins see any. Others get 404, not 403, so ids don't leak.</summary>
    [HttpGet("{orderId:guid}")]
    public async Task<IActionResult> Get(Guid orderId, CancellationToken ct)
    {
        var order = await FindVisibleAsync(orderId, ct);
        return order is null ? NotFoundProblem() : Ok(OrderResponse.From(order));
    }

    /// <summary>Customer cancel; allowed until payment succeeds. Cancelling twice is fine (idempotent).</summary>
    [HttpPost("{orderId:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid orderId, CancellationToken ct)
    {
        var order = await db.Orders.SingleOrDefaultAsync(o => o.Id == orderId && o.UserId == UserId, ct);
        if (order is null)
            return NotFoundProblem();

        // Only the checkout saga changes the status (D48): it may have to release stock first.
        // Here we only check the rules, so the customer gets a clear 409 right away.
        if (order.Status != OrderStatus.Cancelled)
        {
            if (!order.CanBeCancelledByCustomer)
                return Problem(statusCode: StatusCodes.Status409Conflict,
                    title: $"An order in status {order.Status} can no longer be cancelled.");

            await publisher.Publish(new OrderCancellationRequested(order.Id, "Cancelled by customer"), ct);
            await db.SaveChangesAsync(ct); // writes the message to the outbox
        }

        // 202: accepted; GET /orders/{orderId} shows Cancelled once the saga has handled it.
        return AcceptedAtAction(nameof(Get), new { orderId }, OrderResponse.From(order));
    }

    /// <summary>Admin: Confirmed -> Shipped -> Delivered (D35).</summary>
    [HttpPatch("{orderId:guid}/status")]
    [Authorize(Policy = AdminPolicy)]
    public async Task<IActionResult> UpdateStatus(Guid orderId, UpdateStatusRequest request, CancellationToken ct)
    {
        var order = await db.Orders.SingleOrDefaultAsync(o => o.Id == orderId, ct);
        if (order is null)
            return NotFoundProblem();

        var target = (OrderStatus)request.Status!.Value;
        if (!order.TryAdvanceTo(target, clock.GetUtcNow()))
            return Problem(statusCode: StatusCodes.Status409Conflict,
                title: $"Cannot change an order from {order.Status} to {target}.");

        if (!await TrySaveAsync(ct))
            return ConcurrentChangeProblem();

        return Ok(OrderResponse.From(order));
    }

    // ---------- helpers ----------

    private Task<Order?> FindVisibleAsync(Guid id, CancellationToken ct)
    {
        var orders = db.Orders.AsNoTracking();
        return IsAdmin
            ? orders.SingleOrDefaultAsync(o => o.Id == id, ct)
            : orders.SingleOrDefaultAsync(o => o.Id == id && o.UserId == UserId, ct);
    }

    private async Task<bool> TrySaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false; // someone else changed the order since we read it
        }
    }

    private ObjectResult NotFoundProblem() => Problem(statusCode: StatusCodes.Status404NotFound, title: "Order not found.");

    private ObjectResult ConcurrentChangeProblem() =>
        Problem(statusCode: StatusCodes.Status409Conflict, title: "The order was changed at the same time. Reload and retry.");
}
