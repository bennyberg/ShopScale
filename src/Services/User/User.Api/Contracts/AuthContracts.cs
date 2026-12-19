using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace ShopScale.User.Api.Contracts;

// HTTP request/response DTOs for this service only. (Not the shared src/Contracts project,
// which is for RabbitMQ messages.) [ApiController] validates the attributes automatically
// and returns a 400 ValidationProblemDetails when they fail.

public record RegisterRequest(
    [Required, EmailAddress, MaxLength(256)] string Email,
    [Required] string Password,
    [Required, MaxLength(200)] string Name,
    [Phone, MaxLength(32)] string? Phone);

public record LoginRequest(
    [Required] string Email,
    [Required] string Password);

/// <summary>Body of /auth/refresh and /auth/logout. Empty for browsers that use the cookie (D70).</summary>
public record RefreshRequest(string? RefreshToken);

/// <summary>RefreshToken is left out (null, not written) when it was set as a cookie instead (D70).</summary>
public record TokenResponse(
    string AccessToken,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RefreshToken);
