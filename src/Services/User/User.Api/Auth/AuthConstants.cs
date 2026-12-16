namespace ShopScale.User.Api.Auth;

public static class AuthConstants
{
    // We keep the short JWT claim names as-is (MapInboundClaims = false in Program.cs)
    // instead of letting ASP.NET rename them to long XML-style URIs.
    public const string SubjectClaim = "sub";
    public const string RoleClaim = "role";
}
