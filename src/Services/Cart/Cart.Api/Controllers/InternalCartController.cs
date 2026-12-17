using Microsoft.AspNetCore.Mvc;
using ShopScale.CartService.Cart;
using ShopScale.CartService.Contracts;
using ShopScale.CartService.Internal;

namespace ShopScale.CartService.Controllers;

/// <summary>
/// Used only by the Order service at checkout (DESIGN.md §6.3, §9.6). Not routed by the gateway,
/// and requires the internal API key (D32).
/// </summary>
[ApiController]
[Route("internal/cart")]
[RequireInternalApiKey]
public class InternalCartController(CartStore carts) : ControllerBase
{
    [HttpGet("{userId:guid}")]
    public async Task<CartResponse> Get(Guid userId) => CartController.ToResponse(await carts.GetAsync(userId));
}
