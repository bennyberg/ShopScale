using Microsoft.AspNetCore.Identity;

namespace ShopScale.User.Api.Domain;

/// <summary>
/// The user entity. IdentityUser&lt;Guid&gt; already provides Id, Email, UserName,
/// PasswordHash, PhoneNumber, lockout fields, etc. We only add what Identity lacks.
/// </summary>
public class AppUser : IdentityUser<Guid>
{
    public required string Name { get; set; }
}
