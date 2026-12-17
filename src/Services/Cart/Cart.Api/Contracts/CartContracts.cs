using System.ComponentModel.DataAnnotations;

namespace ShopScale.CartService.Contracts;

/// <summary>A cart line. Names and prices come from Product's GET /products?ids=... (D30).</summary>
public record CartItemResponse(Guid ProductId, int Qty);

public record CartResponse(IReadOnlyList<CartItemResponse> Items);

// The quantity ranges here are only a first check; the configurable limits (CartOptions) are
// enforced atomically in Redis.
public record AddCartItemRequest(
    [Required] Guid? ProductId,
    [Range(1, 1000)] int Qty);

public record SetQuantityRequest([Range(1, 1000)] int Qty);
