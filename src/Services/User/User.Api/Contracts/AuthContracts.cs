using System.ComponentModel.DataAnnotations;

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

public record RefreshRequest([Required] string RefreshToken);

public record TokenResponse(string AccessToken, string RefreshToken);
