namespace ShopScale.PaymentService.Gateway;

/// <summary>Settings under "Stripe". Both come from secrets (D41), test-mode keys only.</summary>
public class StripeOptions
{
    public const string SectionName = "Stripe";

    /// <summary>sk_test_... Empty means: use the fake gateway (D53).</summary>
    public string? SecretKey { get; set; }

    /// <summary>whsec_... from the Stripe dashboard or `stripe listen --print-secret`. Required with a SecretKey.</summary>
    public string? WebhookSecret { get; set; }

    public bool Enabled => !string.IsNullOrWhiteSpace(SecretKey);
}
