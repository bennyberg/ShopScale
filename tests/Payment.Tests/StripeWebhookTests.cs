using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MassTransit.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShopScale.Contracts.Payments;
using ShopScale.PaymentService.Controllers;
using ShopScale.PaymentService.Data;
using ShopScale.PaymentService.Domain;
using ShopScale.Testing;

namespace ShopScale.Payment.Tests;

/// <summary>
/// POST /payments/webhook with events signed the way Stripe signs them: an HMAC-SHA256 of
/// "{timestamp}.{body}" with the webhook secret (D54). No Stripe account needed.
/// </summary>
public class StripeWebhookTests(StripeModeFactory factory) : IClassFixture<StripeModeFactory>
{
    private ITestHarness Harness => factory.Services.GetRequiredService<ITestHarness>();

    [Fact]
    public async Task Signed_succeeded_event_reports_payment_succeeded()
    {
        var orderId = await CreatePaymentAsync();

        var response = await PostEventAsync(Event("payment_intent.succeeded", orderId));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var reply = await Harness.ConsumedAsync<PaymentSucceeded>(m => m.OrderId == orderId);
        Assert.Equal(IntentId(orderId), reply.PaymentId);
        Assert.Equal(PaymentStatus.Succeeded, (await factory.FindAsync(orderId))!.Status);
    }

    [Fact]
    public async Task Same_event_twice_is_handled_once()
    {
        var orderId = await CreatePaymentAsync();
        var stripeEvent = Event("payment_intent.succeeded", orderId);

        Assert.Equal(HttpStatusCode.OK, (await PostEventAsync(stripeEvent)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostEventAsync(stripeEvent)).StatusCode);

        await Harness.ConsumedAsync<PaymentSucceeded>(m => m.OrderId == orderId);
        await Task.Delay(1500);
        Assert.Equal(1, Harness.ConsumedCount<PaymentSucceeded>(m => m.OrderId == orderId));
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        Assert.Equal(1, await db.ProcessedWebhookEvents.CountAsync(e => e.EventId == stripeEvent.Id));
    }

    [Fact]
    public async Task Failed_event_reports_the_decline_reason()
    {
        var orderId = await CreatePaymentAsync();

        await PostEventAsync(Event("payment_intent.payment_failed", orderId, failureMessage: "Your card was declined."));

        var reply = await Harness.ConsumedAsync<PaymentFailed>(m => m.OrderId == orderId);
        Assert.Equal("Your card was declined.", reply.Reason);
    }

    [Theory]
    [InlineData("whsec_someone_elses_secret")]
    [InlineData(null)]
    public async Task Bad_or_missing_signature_is_rejected_and_changes_nothing(string? signingSecret)
    {
        var orderId = await CreatePaymentAsync();

        var response = await PostEventAsync(Event("payment_intent.succeeded", orderId), signingSecret, sign: signingSecret is not null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(PaymentStatus.Pending, (await factory.FindAsync(orderId))!.Status);
    }

    [Fact]
    public async Task Other_event_types_are_acknowledged_and_ignored()
    {
        var orderId = await CreatePaymentAsync();

        var response = await PostEventAsync(Event("payment_intent.created", orderId));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(PaymentStatus.Pending, (await factory.FindAsync(orderId))!.Status);
    }

    [Fact]
    public async Task Simulate_is_not_available_with_real_stripe()
    {
        var userId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        await factory.SendAsync(new CreatePayment(orderId, userId, 100, "USD"));
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Jwt.CreateToken(userId, "customer"));

        var response = await client.PostAsJsonAsync($"/payments/order/{orderId}/simulate", new SimulateRequest("succeeded"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---------- helpers ----------

    private record StripeEvent(string Id, string Json);

    private static string IntentId(Guid orderId) => $"fake_pi_{orderId:N}";

    private async Task<Guid> CreatePaymentAsync()
    {
        var orderId = Guid.NewGuid();
        await factory.SendAsync(new CreatePayment(orderId, Guid.NewGuid(), 1500, "USD"));
        return orderId;
    }

    /// <summary>A minimal Stripe event, shaped like the real ones Stripe.net parses.</summary>
    private static StripeEvent Event(string type, Guid orderId, string? failureMessage = null)
    {
        var id = $"evt_test_{Guid.NewGuid():N}";
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["id"] = id,
            ["object"] = "event",
            ["api_version"] = "2025-01-27.acacia",
            ["created"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ["livemode"] = false,
            ["pending_webhooks"] = 1,
            ["type"] = type,
            ["data"] = new Dictionary<string, object?>
            {
                ["object"] = new Dictionary<string, object?>
                {
                    ["id"] = IntentId(orderId),
                    ["object"] = "payment_intent",
                    ["amount"] = 1500,
                    ["currency"] = "usd",
                    ["status"] = type == "payment_intent.succeeded" ? "succeeded" : "requires_payment_method",
                    ["metadata"] = new Dictionary<string, string> { ["orderId"] = orderId.ToString() },
                    ["last_payment_error"] = failureMessage is null ? null
                        : new Dictionary<string, object?> { ["message"] = failureMessage, ["type"] = "card_error" },
                },
            },
        });
        return new StripeEvent(id, json);
    }

    private Task<HttpResponseMessage> PostEventAsync(StripeEvent stripeEvent, string? secret = StripeModeFactory.WebhookSecret, bool sign = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/payments/webhook")
        {
            Content = new StringContent(stripeEvent.Json, Encoding.UTF8, "application/json"),
        };
        if (sign)
        {
            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var signature = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret!), Encoding.UTF8.GetBytes($"{timestamp}.{stripeEvent.Json}"));
            request.Headers.Add("Stripe-Signature", $"t={timestamp},v1={Convert.ToHexStringLower(signature)}");
        }
        return factory.CreateClient().SendAsync(request);
    }
}
