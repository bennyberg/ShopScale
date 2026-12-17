using System.ComponentModel.DataAnnotations;

namespace ShopScale.CartService.Cart;

/// <summary>Settings from the "Cart" configuration section (D31).</summary>
public class CartOptions
{
    public const string SectionName = "Cart";

    /// <summary>A cart expires after this many days without any activity (sliding TTL, DESIGN.md §6.3).</summary>
    [Range(1, 365)] public int TtlDays { get; set; } = 30;

    [Range(1, 1000)] public int MaxLines { get; set; } = 50;
    [Range(1, 1000)] public int MaxQuantityPerLine { get; set; } = 99;
}
