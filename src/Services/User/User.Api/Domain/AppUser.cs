using Microsoft.AspNetCore.Identity;

namespace ShopScale.User.Api.Domain;

/// <summary>
/// The user entity. IdentityUser&lt;Guid&gt; already provides Id, Email, UserName,
/// PasswordHash, PhoneNumber, lockout fields, etc. We only add what Identity lacks.
/// </summary>
public class AppUser : IdentityUser<Guid>
{
    public required string Name { get; set; }

    /// <summary>
    /// Increases by one whenever Name, Email or PhoneNumber changes, and goes out on every user
    /// event as Version. Other services' copies keep only the newest version (DESIGN.md §9.4, D57).
    /// </summary>
    public long ContactVersion { get; private set; } = 1;

    /// <summary>
    /// Sets the contact details and bumps <see cref="ContactVersion"/> if anything changed.
    /// Returns false if nothing changed (then no event needs to go out).
    /// </summary>
    public bool TryChangeContact(string name, string? phone)
    {
        if (name == Name && phone == PhoneNumber)
            return false;
        Name = name;
        PhoneNumber = phone;
        ContactVersion++;
        return true;
    }
}
