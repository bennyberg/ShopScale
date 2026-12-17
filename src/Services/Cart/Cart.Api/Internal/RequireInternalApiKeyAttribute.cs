using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace ShopScale.CartService.Internal;

/// <summary>
/// Protects /internal/** endpoints (D32). The gateway never routes them, and on top of that the
/// caller must send the shared key in the X-Internal-Api-Key header. If no key is configured,
/// every request is refused ("fail closed").
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class RequireInternalApiKeyAttribute : Attribute, IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var expected = context.HttpContext.RequestServices
            .GetRequiredService<IOptions<InternalApiOptions>>().Value.ApiKey;
        var provided = context.HttpContext.Request.Headers[InternalApiOptions.HeaderName].ToString();

        if (string.IsNullOrEmpty(expected) || !FixedTimeEquals(expected, provided))
        {
            context.Result = new ObjectResult(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Missing or invalid internal API key.",
            })
            { StatusCode = StatusCodes.Status401Unauthorized };
        }
    }

    /// <summary>
    /// Compares in constant time, so an attacker can't guess the key byte by byte
    /// by measuring how long a wrong key takes to be rejected.
    /// </summary>
    private static bool FixedTimeEquals(string expected, string provided) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(provided));
}
