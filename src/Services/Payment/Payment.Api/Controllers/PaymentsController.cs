using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ShopScale.PaymentService.Data;
using ShopScale.PaymentService.Domain;
using ShopScale.PaymentService.Gateway;
using ShopScale.PaymentService.Payments;
using static Microsoft.Extensions.Hosting.JwtAuthenticationExtensions;

namespace ShopScale.PaymentService.Controllers;

public record PaymentResponse(Guid OrderId, string Status, string Provider, string? ClientSecret, long AmountCents, string Currency, string? FailureReason);

public record SimulateRequest(string Outcome);

[ApiController]
[Route("payments")]
[Authorize]
public class PaymentsController(PaymentDbContext db, IOptions<StripeOptions> stripe, PaymentOutcomes outcomes) : ControllerBase
{
    private Guid UserId => Guid.Parse(User.FindFirst(SubjectClaim)!.Value);

    /// <summary>
    /// GET /payments/order/{orderId}: the client secret for Stripe.js. 404 until the saga has asked
    /// for the payment (the frontend polls), and for other users' orders.
    /// </summary>
    [HttpGet("order/{orderId:guid}")]
    public async Task<IActionResult> GetForOrder(Guid orderId, CancellationToken ct)
    {
        var payment = await FindOwnAsync(orderId, ct);
        return payment is null ? NotFound() : Ok(ToResponse(payment));
    }

    /// <summary>
    /// POST /payments/order/{orderId}/simulate { "outcome": "succeeded" | "failed" }: only with the
    /// fake gateway (D53), standing in for the card step and Stripe's webhook. 404 with real Stripe.
    /// </summary>
    [HttpPost("order/{orderId:guid}/simulate")]
    public async Task<IActionResult> Simulate(Guid orderId, SimulateRequest request, CancellationToken ct)
    {
        if (stripe.Value.Enabled)
            return NotFound(); // real payments are only decided by Stripe

        var payment = await FindOwnAsync(orderId, ct, tracked: true);
        if (payment is null)
            return NotFound();

        var applied = request.Outcome switch
        {
            "succeeded" => await outcomes.SucceededAsync(payment, ct),
            "failed" => await outcomes.FailedAsync(payment, "Card declined (simulated)", ct),
            _ => (bool?)null,
        };
        if (applied is null)
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                [nameof(SimulateRequest.Outcome)] = ["Use \"succeeded\" or \"failed\"."],
            }));

        var sameAsBefore = payment.Status.ToString().Equals(request.Outcome, StringComparison.OrdinalIgnoreCase);
        if (applied == false && !sameAsBefore)
            return Problem(statusCode: StatusCodes.Status409Conflict,
                title: $"The payment is {payment.Status}; it can't become {request.Outcome}.");

        await db.SaveChangesAsync(ct); // status + reply (outbox) together
        return Ok(ToResponse(payment));
    }

    private Task<Payment?> FindOwnAsync(Guid orderId, CancellationToken ct, bool tracked = false)
    {
        var query = tracked ? db.Payments : db.Payments.AsNoTracking();
        // A payment cancelled before it existed has no user: it's nobody's to see.
        return query.SingleOrDefaultAsync(p => p.OrderId == orderId && p.UserId == UserId, ct);
    }

    private static PaymentResponse ToResponse(Payment p) =>
        new(p.OrderId, p.Status.ToString(), p.Provider, p.Status == PaymentStatus.Pending ? p.ClientSecret : null,
            p.AmountCents, p.Currency, p.FailureReason);
}
