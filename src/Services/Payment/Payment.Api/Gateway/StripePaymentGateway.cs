using Stripe;

namespace ShopScale.PaymentService.Gateway;

/// <summary>
/// Stripe in test mode, via Stripe.net. Each call carries an idempotency key built from the
/// OrderId: if a command is retried after Stripe already did the work, Stripe returns the same
/// result instead of doing it twice (e.g. one PaymentIntent per order, never two).
/// </summary>
public class StripePaymentGateway(IStripeClient stripe, ILogger<StripePaymentGateway> logger) : IPaymentGateway
{
    public string Name => "stripe";

    public async Task<GatewayIntent> CreateIntentAsync(Guid orderId, long amountCents, string currency, CancellationToken ct)
    {
        var intent = await new PaymentIntentService(stripe).CreateAsync(new PaymentIntentCreateOptions
        {
            Amount = amountCents,
            Currency = currency.ToLowerInvariant(),
            // Card-style methods that need no redirect, so confirming needs no return URL.
            AutomaticPaymentMethods = new PaymentIntentAutomaticPaymentMethodsOptions { Enabled = true, AllowRedirects = "never" },
            Metadata = new Dictionary<string, string> { ["orderId"] = orderId.ToString() },
        }, new RequestOptions { IdempotencyKey = $"create-payment-{orderId}" }, ct);

        return new GatewayIntent(intent.Id, intent.ClientSecret);
    }

    public async Task<CancelResult> CancelIntentAsync(Guid orderId, string intentId, CancellationToken ct)
    {
        var intents = new PaymentIntentService(stripe);
        try
        {
            await intents.CancelAsync(intentId, null, new RequestOptions { IdempotencyKey = $"cancel-payment-{orderId}" }, ct);
            return CancelResult.Cancelled;
        }
        catch (StripeException ex)
        {
            // Stripe refuses to cancel an intent that already succeeded (or was already cancelled).
            var intent = await intents.GetAsync(intentId, cancellationToken: ct);
            logger.LogInformation("Cancel of {IntentId} refused ({Error}); intent is {Status}", intentId, ex.StripeError?.Code, intent.Status);
            if (intent.Status == "succeeded")
                return CancelResult.AlreadySucceeded;
            if (intent.Status == "canceled")
                return CancelResult.Cancelled;
            throw;
        }
    }

    public Task RefundAsync(Guid orderId, string intentId, CancellationToken ct) =>
        new RefundService(stripe).CreateAsync(new RefundCreateOptions { PaymentIntent = intentId },
            new RequestOptions { IdempotencyKey = $"refund-payment-{orderId}" }, ct);
}
