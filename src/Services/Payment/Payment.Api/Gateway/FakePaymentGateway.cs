namespace ShopScale.PaymentService.Gateway;

/// <summary>
/// Stand-in for Stripe when no keys are configured (D53), so the whole system runs for anyone.
/// Nothing is charged; the outcome comes from POST /payments/order/{id}/simulate instead of a
/// Stripe webhook. Ids are derived from the OrderId, so repeating a call gives the same intent.
/// </summary>
public class FakePaymentGateway : IPaymentGateway
{
    public string Name => "fake";

    public Task<GatewayIntent> CreateIntentAsync(Guid orderId, long amountCents, string currency, CancellationToken ct) =>
        Task.FromResult(new GatewayIntent($"fake_pi_{orderId:N}", $"fake_pi_{orderId:N}_secret"));

    public Task<CancelResult> CancelIntentAsync(Guid orderId, string intentId, CancellationToken ct) =>
        Task.FromResult(CancelResult.Cancelled);

    public Task RefundAsync(Guid orderId, string intentId, CancellationToken ct) => Task.CompletedTask;
}
