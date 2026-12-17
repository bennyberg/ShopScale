using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;
using ShopScale.Contracts.Payments;
using ShopScale.PaymentService.Controllers;
using ShopScale.PaymentService.Domain;
using ShopScale.Testing;

namespace ShopScale.Payment.Tests;

/// <summary>Payment commands and the fake gateway's simulate endpoint (DESIGN.md §6.5, D53).</summary>
public class PaymentTests(PaymentApiFactory factory) : IClassFixture<PaymentApiFactory>
{
    private ITestHarness Harness => factory.Services.GetRequiredService<ITestHarness>();

    [Fact]
    public async Task Create_payment_makes_a_pending_payment_only_its_owner_can_see()
    {
        var (orderId, owner) = await CreatePaymentAsync(amountCents: 4200);

        var response = await owner.GetAsync($"/payments/order/{orderId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var payment = (await response.Content.ReadFromJsonAsync<PaymentResponse>())!;
        Assert.Equal(("Pending", "fake", 4200L, "USD"), (payment.Status, payment.Provider, payment.AmountCents, payment.Currency));
        Assert.Equal($"fake_pi_{orderId:N}_secret", payment.ClientSecret);

        var stranger = Client(Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/payments/order/{orderId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync($"/payments/order/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync($"/payments/order/{orderId}")).StatusCode);
    }

    [Fact]
    public async Task Repeated_create_payment_keeps_the_first_payment()
    {
        var (orderId, owner) = await CreatePaymentAsync(amountCents: 1000);
        var userId = (await factory.FindAsync(orderId))!.UserId;

        await factory.SendAsync(new CreatePayment(orderId, userId, 9999, "USD"));

        Assert.Equal(1000, (await factory.FindAsync(orderId))!.AmountCents);
    }

    [Fact]
    public async Task Simulated_success_reports_payment_succeeded_once()
    {
        var (orderId, owner) = await CreatePaymentAsync();

        var first = await SimulateAsync(owner, orderId, "succeeded");
        var second = await SimulateAsync(owner, orderId, "succeeded");

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (first.StatusCode, second.StatusCode));
        var reply = await Harness.ConsumedAsync<PaymentSucceeded>(m => m.OrderId == orderId);
        Assert.Equal($"fake_pi_{orderId:N}", reply.PaymentId);
        await Task.Delay(1500); // longer than the outbox's polling: a second reply would show by now
        Assert.Equal(1, Harness.ConsumedCount<PaymentSucceeded>(m => m.OrderId == orderId));
        var payment = (await second.Content.ReadFromJsonAsync<PaymentResponse>())!;
        Assert.Equal("Succeeded", payment.Status);
        Assert.Null(payment.ClientSecret); // nothing left to pay
    }

    [Fact]
    public async Task Decline_reports_payment_failed_and_a_later_success_is_still_reported()
    {
        var (orderId, owner) = await CreatePaymentAsync();

        Assert.Equal(HttpStatusCode.OK, (await SimulateAsync(owner, orderId, "failed")).StatusCode);
        var failed = await Harness.ConsumedAsync<PaymentFailed>(m => m.OrderId == orderId);
        Assert.Equal("Card declined (simulated)", failed.Reason);

        // Stripe lets the customer retry the card; money taken must always reach Order (D56).
        Assert.Equal(HttpStatusCode.OK, (await SimulateAsync(owner, orderId, "succeeded")).StatusCode);
        await Harness.ConsumedAsync<PaymentSucceeded>(m => m.OrderId == orderId);
    }

    [Fact]
    public async Task Simulate_rejects_unknown_outcomes_and_cancelled_payments()
    {
        var (orderId, owner) = await CreatePaymentAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await SimulateAsync(owner, orderId, "maybe")).StatusCode);

        await factory.SendAsync(new CancelPayment(orderId));

        Assert.Equal(HttpStatusCode.Conflict, (await SimulateAsync(owner, orderId, "succeeded")).StatusCode);
    }

    [Fact]
    public async Task Cancel_payment_cancels_a_pending_payment()
    {
        var (orderId, _) = await CreatePaymentAsync();

        await factory.SendAsync(new CancelPayment(orderId));

        Assert.Equal(PaymentStatus.Cancelled, (await factory.FindAsync(orderId))!.Status);
    }

    [Fact]
    public async Task Cancel_before_create_prevents_the_payment()
    {
        var orderId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        await factory.SendAsync(new CancelPayment(orderId));
        await factory.SendAsync(new CreatePayment(orderId, userId, 500, "USD"));

        var payment = (await factory.FindAsync(orderId))!;
        Assert.Equal(PaymentStatus.Cancelled, payment.Status);
        Assert.Null(payment.ProviderPaymentId);
        Assert.Equal(HttpStatusCode.NotFound, (await Client(userId).GetAsync($"/payments/order/{orderId}")).StatusCode);
    }

    [Fact]
    public async Task Refund_refunds_a_succeeded_payment_and_ignores_others()
    {
        var (paid, owner) = await CreatePaymentAsync();
        await SimulateAsync(owner, paid, "succeeded");
        var (pending, _) = await CreatePaymentAsync();

        await factory.SendAsync(new RefundPayment(paid));
        await factory.SendAsync(new RefundPayment(pending));
        await factory.SendAsync(new RefundPayment(Guid.NewGuid())); // unknown: no-op

        Assert.Equal(PaymentStatus.Refunded, (await factory.FindAsync(paid))!.Status);
        Assert.Equal(PaymentStatus.Pending, (await factory.FindAsync(pending))!.Status);
    }

    // ---------- helpers ----------

    [Fact]
    public async Task Outcome_span_links_back_to_the_checkout_trace()
    {
        using var spans = new SpanCapture("Microsoft.AspNetCore");
        var (orderId, owner) = await CreatePaymentAsync();
        var traceParent = (await factory.FindAsync(orderId))!.CheckoutTraceParent;
        Assert.NotNull(traceParent); // the CreatePayment handling's trace context (D61)

        await SimulateAsync(owner, orderId, "succeeded");

        var outcome = await spans.WithTagAsync("order.id", orderId.ToString());
        var link = Assert.Single(outcome.Links);
        Assert.Equal(ActivityContext.Parse(traceParent, null).TraceId, link.Context.TraceId);
        Assert.NotEqual(outcome.TraceId, link.Context.TraceId); // a trace of its own, linked
    }

    private async Task<(Guid OrderId, HttpClient Owner)> CreatePaymentAsync(long amountCents = 2500)
    {
        var orderId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        await factory.SendAsync(new CreatePayment(orderId, userId, amountCents, "USD"));
        return (orderId, Client(userId));
    }

    private HttpClient Client(Guid userId)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Jwt.CreateToken(userId, "customer"));
        return client;
    }

    private static Task<HttpResponseMessage> SimulateAsync(HttpClient client, Guid orderId, string outcome) =>
        client.PostAsJsonAsync($"/payments/order/{orderId}/simulate", new SimulateRequest(outcome));
}
