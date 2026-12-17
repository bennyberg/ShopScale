using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using ShopScale.CartService.Cart;
using ShopScale.CartService.Contracts;
using static Microsoft.Extensions.Hosting.JwtAuthenticationExtensions;

namespace ShopScale.CartService.Controllers;

/// <summary>The signed-in user's own cart. The user id always comes from the token, never from the URL.</summary>
[ApiController]
[Route("cart")]
[Authorize]
public class CartController(CartStore carts, IOptions<CartOptions> options) : ControllerBase
{
    private Guid UserId => Guid.Parse(User.FindFirst(SubjectClaim)!.Value);

    [HttpGet]
    public async Task<CartResponse> Get() => ToResponse(await carts.GetAsync(UserId));

    /// <summary>Adds to the quantity already in the cart (D31).</summary>
    [HttpPost("items")]
    public async Task<IActionResult> AddItem(AddCartItemRequest request)
    {
        var (outcome, _) = await carts.AddAsync(UserId, request.ProductId!.Value, request.Qty);
        return outcome switch
        {
            AddOutcome.CartFull => Conflict($"The cart can hold at most {options.Value.MaxLines} different products."),
            AddOutcome.QuantityLimitExceeded => Conflict($"At most {options.Value.MaxQuantityPerLine} units of one product."),
            _ => Ok(ToResponse(await carts.GetAsync(UserId))),
        };
    }

    /// <summary>Sets the exact quantity of a product that is already in the cart.</summary>
    [HttpPatch("items/{productId:guid}")]
    public async Task<IActionResult> SetQuantity(Guid productId, SetQuantityRequest request)
    {
        if (request.Qty > options.Value.MaxQuantityPerLine)
        {
            ModelState.AddModelError(nameof(request.Qty), $"At most {options.Value.MaxQuantityPerLine} units of one product.");
            return ValidationProblem(ModelState);
        }

        var outcome = await carts.SetQuantityAsync(UserId, productId, request.Qty);
        return outcome == SetOutcome.NotInCart
            ? Problem(statusCode: StatusCodes.Status404NotFound, title: "This product is not in the cart.")
            : Ok(ToResponse(await carts.GetAsync(UserId)));
    }

    /// <summary>Removing a product that isn't in the cart is not an error (idempotent).</summary>
    [HttpDelete("items/{productId:guid}")]
    public async Task<IActionResult> RemoveItem(Guid productId)
    {
        await carts.RemoveAsync(UserId, productId);
        return NoContent();
    }

    [HttpDelete]
    public async Task<IActionResult> Clear()
    {
        await carts.ClearAsync(UserId);
        return NoContent();
    }

    private ObjectResult Conflict(string title) => Problem(statusCode: StatusCodes.Status409Conflict, title: title);

    internal static CartResponse ToResponse(IReadOnlyList<CartLine> lines) =>
        new(lines.Select(l => new CartItemResponse(l.ProductId, l.Qty)).ToList());
}
