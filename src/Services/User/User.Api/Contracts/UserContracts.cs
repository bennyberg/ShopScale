using System.ComponentModel.DataAnnotations;

namespace ShopScale.User.Api.Contracts;

public record UserResponse(Guid Id, string Email, string Name, string? Phone, IReadOnlyList<string> Roles);

public record UpdateProfileRequest(
    [Required, MaxLength(200)] string Name,
    [Phone, MaxLength(32)] string? Phone);
