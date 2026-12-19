using Microsoft.AspNetCore.Authentication;
using ShopScale.Gateway;
using Yarp.ReverseProxy.Transforms;

var builder = WebApplication.CreateBuilder(args);

// Shared setup: Serilog, OpenTelemetry (incl. trace context propagation), health checks.
builder.AddServiceDefaults();
// Same JWT validation as the services (keys from the User service), D36.
builder.AddJwtAuthentication();

builder.Services.AddProblemDetails();
builder.Services.AddForwardedClientIp(
    builder.Configuration.GetSection("ForwardedHeaders").Get<ForwardedHeadersSettings>() ?? new ForwardedHeadersSettings());
builder.Services.AddGatewayRateLimits(
    builder.Configuration.GetSection("RateLimits").Get<RateLimitSettings>() ?? new RateLimitSettings());

// YARP: routes and clusters come from the "ReverseProxy" section of appsettings.json.
// Cluster addresses like http://user are resolved by service discovery.
builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddServiceDiscoveryDestinationResolver()
    .AddTransforms(transforms => transforms.AddResponseTransform(LocationHeaderTransform.Apply));

var app = builder.Build();

app.UseForwardedHeaders();  // first, so logs and rate limits see the real client IP (D76)
app.UseServiceDefaults();   // request logging + /health/live and /health/ready
app.UseExceptionHandler();
app.UseStatusCodePages();   // the gateway's own 401/404s get a ProblemDetails body

app.UseAuthentication();
app.UseRequestContextTelemetry(); // UserId (and OrderId from the route) on logs and spans (D60)
app.Use(RejectInvalidTokens);
app.UseAuthorization();     // routes with AuthorizationPolicy "default" need a valid token
app.UseRateLimiter();       // after authentication, so the checkout limit can use the user id

app.MapReverseProxy();

app.Run();

/// <summary>
/// A request that carries a token which fails validation (expired, tampered, wrong issuer) is
/// rejected here with 401, even on public routes, so bad tokens never travel further (D36).
/// Exception: /api/auth/*. A client refreshing its session often still sends the expired token.
/// </summary>
static async Task RejectInvalidTokens(HttpContext context, Func<Task> next)
{
    var sentToken = context.Request.Headers.Authorization.Count > 0;
    var isAuthRoute = context.Request.Path.StartsWithSegments("/api/auth");

    if (sentToken && !isAuthRoute && context.User.Identity?.IsAuthenticated != true)
    {
        await context.ChallengeAsync(); // 401 + WWW-Authenticate: Bearer error="invalid_token"
        return;
    }

    await next();
}

// Visible to the test project (WebApplicationFactory<Program>).
public partial class Program;
