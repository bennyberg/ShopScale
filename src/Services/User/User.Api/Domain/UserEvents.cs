using ShopScale.Contracts.Users;

namespace ShopScale.User.Api.Domain;

/// <summary>Builds the published events from a user, so every publisher sends the same shape.</summary>
public static class UserEvents
{
    public static UserRegistered Registered(AppUser u) => new(u.Id, u.Email!, u.PhoneNumber, u.Name, u.ContactVersion);

    public static UserContactChanged ContactChanged(AppUser u) => new(u.Id, u.Email!, u.PhoneNumber, u.Name, u.ContactVersion);
}
