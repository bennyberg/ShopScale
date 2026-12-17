namespace ShopScale.OrderService.Checkout;

/// <summary>Settings under "Checkout" in configuration.</summary>
public class CheckoutOptions
{
    public const string SectionName = "Checkout";

    /// <summary>How long a reserved order waits for payment before it's cancelled and stock is released (§7).</summary>
    public TimeSpan PaymentTimeout { get; set; } = TimeSpan.FromMinutes(15);
}
