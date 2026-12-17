using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ShopScale.Gateway;

/// <summary>"RateLimits" configuration section (D38).</summary>
public class RateLimitSettings
{
    public WindowSettings Auth { get; set; } = new() { PermitLimit = 10, WindowSeconds = 60 };
    public WindowSettings Checkout { get; set; } = new() { PermitLimit = 5, WindowSeconds = 60 };

    public class WindowSettings
    {
        public int PermitLimit { get; set; }
        public int WindowSeconds { get; set; }
    }
}

/// <summary>
/// Rate limits at the edge (DESIGN.md §10, D38), with ASP.NET Core's built-in limiter.
/// Fixed window: N requests per window, then 429 until the window ends.
/// Counters are in memory, so each gateway replica counts on its own.
/// </summary>
public static class RateLimiting
{
    public const string AuthPolicy = "auth";
    public const string CheckoutPolicy = "checkout";

    public static IServiceCollection AddGatewayRateLimits(this IServiceCollection services, RateLimitSettings settings)
    {
        services.AddRateLimiter(options =>
        {
            // Login, register, refresh: per client IP, to slow down password guessing.
            options.AddPolicy(AuthPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                partitionKey: ClientIp(http),
                factory: _ => Window(settings.Auth)));

            // Checkout: per signed-in user (the route already requires a token).
            options.AddPolicy(CheckoutPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                partitionKey: http.User.FindFirst("sub")?.Value ?? ClientIp(http),
                factory: _ => Window(settings.Checkout)));

            options.OnRejected = async (context, ct) =>
            {
                var response = context.HttpContext.Response;
                response.StatusCode = StatusCodes.Status429TooManyRequests;
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();

                await response.WriteAsJsonAsync(new ProblemDetails
                {
                    Status = StatusCodes.Status429TooManyRequests,
                    Title = "Too many requests. Try again later.",
                }, options: null, contentType: "application/problem+json", ct);
            };
        });

        return services;
    }

    private static FixedWindowRateLimiterOptions Window(RateLimitSettings.WindowSettings w) => new()
    {
        PermitLimit = w.PermitLimit,
        Window = TimeSpan.FromSeconds(w.WindowSeconds),
        QueueLimit = 0, // reject at once instead of making callers wait
    };

    // Behind a load balancer this is the balancer's IP until forwarded headers are configured (Phase 4).
    private static string ClientIp(HttpContext http) => http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}
