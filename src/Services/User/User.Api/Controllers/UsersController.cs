using MassTransit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using ShopScale.User.Api.Auth;
using ShopScale.User.Api.Contracts;
using ShopScale.User.Api.Domain;

namespace ShopScale.User.Api.Controllers;

[ApiController]
[Route("users")]
[Authorize] // every action needs a valid access token
public class UsersController(UserManager<AppUser> userManager, IPublishEndpoint publisher) : ControllerBase
{
    [HttpGet("me")]
    [ProducesResponseType<UserResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMe()
    {
        var user = await FindCurrentUserAsync();
        if (user is null)
            return Problem(statusCode: StatusCodes.Status404NotFound, title: "User not found.");

        return Ok(await ToResponseAsync(user));
    }

    [HttpPut("me")]
    [ProducesResponseType<UserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateMe(UpdateProfileRequest request, CancellationToken ct)
    {
        var user = await FindCurrentUserAsync();
        if (user is null)
            return Problem(statusCode: StatusCodes.Status404NotFound, title: "User not found.");

        // Nothing changed: no new version, no event.
        if (!user.TryChangeContact(request.Name, request.Phone))
            return Ok(await ToResponseAsync(user));

        // Publishing adds the event to the outbox in this DbContext; UpdateAsync's save stores it
        // together with the user (D44). Identity checks the user's ConcurrencyStamp, so of two
        // updates racing from the same version, the second fails instead of reusing the version.
        await publisher.Publish(UserEvents.ContactChanged(user), ct);
        var result = await userManager.UpdateAsync(user);
        if (!result.Succeeded)
        {
            if (result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.ConcurrencyFailure)))
                return Problem(statusCode: StatusCodes.Status409Conflict, title: "The profile was changed at the same time. Try again.");

            foreach (var error in result.Errors)
                ModelState.AddModelError(error.Code, error.Description);
            return ValidationProblem(ModelState);
        }

        return Ok(await ToResponseAsync(user));
    }

    private Task<AppUser?> FindCurrentUserAsync()
    {
        // "sub" holds the UserId; it was validated as part of the JWT.
        var userId = User.FindFirst(AuthConstants.SubjectClaim)?.Value;
        return userId is null ? Task.FromResult<AppUser?>(null) : userManager.FindByIdAsync(userId);
    }

    private async Task<UserResponse> ToResponseAsync(AppUser user) =>
        new(user.Id, user.Email!, user.Name, user.PhoneNumber, [.. await userManager.GetRolesAsync(user)]);
}
