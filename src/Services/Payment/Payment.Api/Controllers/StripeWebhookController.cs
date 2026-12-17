using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using ShopScale.PaymentService.Data;
using ShopScale.PaymentService.Domain;
using ShopScale.PaymentService.Gateway;
using ShopScale.PaymentService.Payments;
using Stripe;

namespace ShopScale.PaymentService.Controllers;

/// <summary>
/// POST /payments/webhook: Stripe tells us how a payment ended (§6.5). No JWT: instead the
/// Stripe-Signature header must be a valid signature of the body with our webhook secret, so
/// only Stripe can call it. Each event id is handled once (Stripe retries until it gets a 2xx).
/// </summary>
[ApiController]
[Route("payments/webhook")]
[AllowAnonymous]
public class StripeWebhookController(
    PaymentDbContext db, PaymentOutcomes outcomes, IOptions<StripeOptions> options,
    TimeProvider clock, ILogger<StripeWebhookController> logger) : ControllerBase
{
    public const string Succeeded = "payment_intent.succeeded";
    public const string PaymentFailed = "payment_intent.payment_failed";

    [HttpPost]
    public async Task<IActionResult> Receive(CancellationToken ct)
    {
        if (!options.Value.Enabled)
            return NotFound(); // fake gateway: there is no Stripe to call us

        // Stripe.net fails with a NullReferenceException (not a StripeException) without the header.
        var signature = Request.Headers["Stripe-Signature"].ToString();
        if (string.IsNullOrEmpty(signature))
            return BadRequest();

        using var reader = new StreamReader(Request.Body);
        var json = await reader.ReadToEndAsync(ct);

        Event stripeEvent;
        try
        {
            stripeEvent = EventUtility.ConstructEvent(json, signature, options.Value.WebhookSecret,
                throwOnApiVersionMismatch: false); // the CLI or dashboard may send a newer API version
        }
        catch (StripeException ex)
        {
            logger.LogWarning("Rejected webhook: {Reason}", ex.Message);
            return BadRequest();
        }

        if (await db.ProcessedWebhookEvents.AnyAsync(e => e.EventId == stripeEvent.Id, ct))
            return Ok(); // seen before
        db.ProcessedWebhookEvents.Add(new ProcessedWebhookEvent(stripeEvent.Id, stripeEvent.Type, clock.GetUtcNow()));

        if (stripeEvent.Type is Succeeded or PaymentFailed && stripeEvent.Data.Object is PaymentIntent intent)
        {
            var payment = await db.Payments.SingleOrDefaultAsync(p => p.ProviderPaymentId == intent.Id, ct);
            if (payment is null)
                logger.LogWarning("Webhook {EventId} for unknown PaymentIntent {IntentId}", stripeEvent.Id, intent.Id);
            else if (stripeEvent.Type == Succeeded)
                await outcomes.SucceededAsync(payment, ct);
            else
                await outcomes.FailedAsync(payment, intent.LastPaymentError?.Message ?? "Payment failed", ct);
        }

        try
        {
            await db.SaveChangesAsync(ct); // event id + payment status + reply (outbox), all or nothing
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Ok(); // the same event arrived twice at once; the other request handled it
        }
        return Ok();
    }
}
