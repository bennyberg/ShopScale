using MassTransit;
using ShopScale.Contracts.Payments;
using ShopScale.PaymentService.Domain;

namespace ShopScale.PaymentService.Payments;

/// <summary>
/// Records what happened to a payment and tells Order's saga. Used by the Stripe webhook and by the
/// fake gateway's simulate endpoint, so both follow the same rules. The caller saves the changes;
/// the reply goes into the outbox in the same transaction.
/// </summary>
public class PaymentOutcomes(IPublishEndpoint publisher, TimeProvider clock, ILogger<PaymentOutcomes> logger)
{
    public async Task<bool> SucceededAsync(Payment payment, CancellationToken ct)
    {
        if (!payment.TryMarkSucceeded(clock.GetUtcNow()))
            return Ignored(payment, "succeeded");
        await publisher.Publish(new PaymentSucceeded(payment.OrderId, payment.ProviderPaymentId!), ct);
        return true;
    }

    public async Task<bool> FailedAsync(Payment payment, string reason, CancellationToken ct)
    {
        if (!payment.TryMarkFailed(reason, clock.GetUtcNow()))
            return Ignored(payment, "failed");
        await publisher.Publish(new PaymentFailed(payment.OrderId, reason), ct);
        return true;
    }

    private bool Ignored(Payment payment, string outcome)
    {
        logger.LogInformation("Payment for order {OrderId} is {Status}; ignored '{Outcome}'", payment.OrderId, payment.Status, outcome);
        return false;
    }
}
