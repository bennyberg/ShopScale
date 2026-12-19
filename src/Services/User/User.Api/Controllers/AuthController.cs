using MassTransit;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.Options;
using ShopScale.User.Api.Auth;
using ShopScale.User.Api.Contracts;
using ShopScale.User.Api.Data;
using ShopScale.User.Api.Domain;

namespace ShopScale.User.Api.Controllers;

[ApiController]
[Route("auth")]
public class AuthController(
    UserManager<AppUser> userManager,
    SignInManager<AppUser> signInManager,
    TokenService tokenService,
    RefreshTokenService refreshTokens,
    UserDbContext db,
    IPublishEndpoint publisher,
    IOptions<JwtOptions> jwtOptions,
    TimeProvider clock) : ControllerBase
{
    [HttpPost("register")]
    [ProducesResponseType<UserResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken ct)
    {
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            UserName = request.Email,
            Email = request.Email,
            Name = request.Name,
            PhoneNumber = request.Phone,
        };

        // UserManager saves after each call. One transaction around them all means the user, its
        // role and the UserRegistered event (in the outbox) are stored together or not at all.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var result = await userManager.CreateAsync(user, request.Password);
        if (!result.Succeeded)
        {
            if (result.Errors.Any(e => e.Code is "DuplicateEmail" or "DuplicateUserName"))
                return Problem(statusCode: StatusCodes.Status409Conflict, title: "Email is already registered.");

            // Password policy failures and similar: report them as validation errors.
            foreach (var error in result.Errors)
                ModelState.AddModelError(error.Code, error.Description);
            return ValidationProblem(ModelState);
        }

        await userManager.AddToRoleAsync(user, Roles.Customer);
        await publisher.Publish(UserEvents.Registered(user), ct);
        await db.SaveChangesAsync(ct); // writes the event to the outbox
        await transaction.CommitAsync(ct);

        var response = new UserResponse(user.Id, user.Email, user.Name, user.PhoneNumber, [Roles.Customer]);
        return Created("/users/me", response);
    }

    [HttpPost("login")]
    [ProducesResponseType<TokenResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken ct)
    {
        var user = await userManager.FindByEmailAsync(request.Email);
        if (user is null)
            return InvalidCredentials();

        // Checks the password hash and counts failures; after 5 failures the account is locked out.
        var result = await signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (!result.Succeeded)
            return InvalidCredentials(); // same answer for wrong password and lockout: don't leak account state

        return TokensResult(await CreateTokensAsync(user, ct));
    }

    [HttpPost("refresh")]
    [ProducesResponseType<TokenResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Refresh(
        // EmptyBodyBehavior.Allow: a browser using the cookie sends no body at all.
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RefreshRequest? request,
        CancellationToken ct)
    {
        var token = SentRefreshToken(request);
        if (token is null)
            return InvalidRefreshToken();

        var result = await refreshTokens.RotateAsync(token, ct);
        if (result.Outcome != RefreshOutcome.Success)
            return InvalidRefreshToken();

        var user = await userManager.FindByIdAsync(result.UserId.ToString());
        if (user is null)
            return InvalidRefreshToken();

        var roles = await userManager.GetRolesAsync(user);
        return TokensResult(new TokenResponse(tokenService.CreateAccessToken(user, roles), result.NewToken!));
    }

    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RefreshRequest? request,
        CancellationToken ct)
    {
        var token = SentRefreshToken(request);
        if (token is not null)
            await refreshTokens.RevokeAsync(token, ct);
        if (RefreshCookie.IsRequested(Request))
            RefreshCookie.Delete(Response);
        return NoContent();
    }

    /// <summary>The token from the body, else (in cookie mode only) from the cookie (D70).</summary>
    private string? SentRefreshToken(RefreshRequest? request) =>
        !string.IsNullOrEmpty(request?.RefreshToken) ? request.RefreshToken
        : RefreshCookie.IsRequested(Request) ? RefreshCookie.Read(Request)
        : null;

    /// <summary>
    /// 200 with the tokens. In cookie mode the refresh token goes into the HttpOnly cookie and is
    /// left out of the body, so page scripts never see it.
    /// </summary>
    private OkObjectResult TokensResult(TokenResponse tokens)
    {
        if (!RefreshCookie.IsRequested(Request))
            return Ok(tokens);

        var expires = clock.GetUtcNow().AddDays(jwtOptions.Value.RefreshTokenDays);
        RefreshCookie.Write(Response, tokens.RefreshToken!, expires);
        return Ok(tokens with { RefreshToken = null });
    }

    /// <summary>401; in cookie mode also deletes the cookie, which no longer works.</summary>
    private ObjectResult InvalidRefreshToken()
    {
        if (RefreshCookie.IsRequested(Request))
            RefreshCookie.Delete(Response);
        return Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Invalid refresh token.");
    }

    private async Task<TokenResponse> CreateTokensAsync(AppUser user, CancellationToken ct)
    {
        var roles = await userManager.GetRolesAsync(user);
        return new TokenResponse(
            tokenService.CreateAccessToken(user, roles),
            await refreshTokens.IssueAsync(user.Id, ct));
    }

    private ObjectResult InvalidCredentials() =>
        Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Invalid email or password.");
}
