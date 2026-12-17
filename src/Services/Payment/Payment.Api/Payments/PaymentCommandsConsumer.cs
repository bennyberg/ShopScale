using System.Diagnostics;
using MassTransit;
using ShopScale.Contracts.Payments;
using ShopScale.PaymentService.Data;
using ShopScale.PaymentService.Domain;
using ShopScale.PaymentService.Gateway;

namespace ShopScale.PaymentService.Payments;

/// <summary>
/// Handles the checkout saga's payment commands (§6.5) on queue "payment-commands". Each command
/// looks at the order's payment row first, so a repeated command does nothing new. Calls to Stripe
/// carry idempotency keys, so a retry after a crash doesn't charge or create anything twice.
/// The outbox filter saves the changes after Consume returns.
/// </summary>
public class PaymentCommandsConsumer(
    PaymentDbContext db, IPaymentGateway gateway, TimeProvider clock, ILogger<PaymentCommandsConsumer> logger)
    : IConsumer<CreatePayment>, IConsumer<CancelPayment>, IConsumer<RefundPayment>
{
    public async Task Consume(ConsumeContext<CreatePayment> context)
    {
        var m = context.Message;
        if (await db.Payments.FindAsync([m.OrderId], context.CancellationToken) is { } existing)
        {
            logger.LogDebug("Payment for order {OrderId} already exists ({Status})", m.OrderId, existing.Status);
            return;
        }

        var intent = await gateway.CreateIntentAsync(m.OrderId, m.AmountCents, m.Currency, context.CancellationToken);
        db.Payments.Add(Payment.Create(m.OrderId, m.UserId, m.AmountCents, m.Currency,
            gateway.Name, intent.Id, intent.ClientSecret, clock.GetUtcNow(),
            checkoutTraceParent: Activity.Current?.Id)); // "00-<trace id>-<span id>-01" (D61)
    }

    public async Task Consume(ConsumeContext<CancelPayment> context)
    {
        var orderId = context.Message.OrderId;
        var payment = await db.Payments.FindAsync([orderId], context.CancellationToken);
        if (payment is null)
        {
            db.Payments.Add(Payment.CancelledBeforeCreated(orderId, clock.GetUtcNow()));
            return;
        }
        if (payment.Status is not (PaymentStatus.Pending or PaymentStatus.Failed))
            return; // already final

        var result = await gateway.CancelIntentAsync(orderId, payment.ProviderPaymentId!, context.CancellationToken);
        if (result == CancelResult.AlreadySucceeded)
        {
            // The customer paid just before the cancel. Stripe's "succeeded" webhook reports it,
            // and the saga (already Cancelled) answers with RefundPayment (§7).
            logger.LogWarning("Payment for cancelled order {OrderId} had already succeeded; awaiting refund", orderId);
            return;
        }
        payment.TryMarkCancelled(clock.GetUtcNow());
    }

    public async Task Consume(ConsumeContext<RefundPayment> context)
    {
        var orderId = context.Message.OrderId;
        var payment = await db.Payments.FindAsync([orderId], context.CancellationToken);
        if (payment?.Status != PaymentStatus.Succeeded)
        {
            logger.LogDebug("Refund for order {OrderId}: nothing to refund ({Status})", orderId, payment?.Status);
            return;
        }

        await gateway.RefundAsync(orderId, payment.ProviderPaymentId!, context.CancellationToken);
        payment.TryMarkRefunded(clock.GetUtcNow());
    }
}
