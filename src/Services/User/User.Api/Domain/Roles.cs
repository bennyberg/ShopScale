namespace ShopScale.User.Api.Domain;

public static class Roles
{
    public const string Customer = "customer";
    public const string Admin = "admin";

    public static readonly string[] All = [Customer, Admin];
}
