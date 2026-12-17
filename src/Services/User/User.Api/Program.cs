using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using OpenTelemetry.Trace;
using ShopScale.User.Api.Auth;
using ShopScale.User.Api.Data;
using ShopScale.User.Api.Domain;

var builder = WebApplication.CreateBuilder(args);

// Shared setup from src/ServiceDefaults: Serilog, OpenTelemetry, health checks, HttpClient defaults.
builder.AddServiceDefaults();

// ---------- Services (dependency injection registrations) ----------

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails(); // RFC 7807 error bodies (DESIGN.md §5)
builder.Services.AddSingleton(TimeProvider.System);

// EF Core + Postgres. AddDbContext registers UserDbContext as "scoped": one instance per HTTP request.
builder.Services.AddDbContext<UserDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("UserDb")));
// Show every SQL command as a span inside the request's trace.
builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing.AddNpgsql());

// ASP.NET Core Identity, "core" flavour: user/role management, password hashing, lockout.
// No cookies, no built-in endpoints; we issue our own JWTs.
builder.Services
    .AddIdentityCore<AppUser>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    })
    .AddRoles<IdentityRole<Guid>>()
    .AddEntityFrameworkStores<UserDbContext>()
    .AddSignInManager();

// JWT settings + keys + token services.
builder.Services.AddOptions<JwtOptions>()
    .Bind(builder.Configuration.GetSection(JwtOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddSingleton<SigningKeyProvider>();
builder.Services.AddSingleton<TokenService>();
builder.Services.AddScoped<RefreshTokenService>();

// This service also validates its own access tokens (for /users/me).
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<SigningKeyProvider, IOptions<JwtOptions>>((bearer, keys, jwt) =>
    {
        bearer.MapInboundClaims = false; // keep "sub"/"role" claim names as they are in the token
        bearer.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Value.Issuer,
            ValidAudience = jwt.Value.Audience,
            IssuerSigningKey = keys.PublicKey,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            NameClaimType = AuthConstants.SubjectClaim,
            RoleClaimType = AuthConstants.RoleClaim,
            ClockSkew = TimeSpan.FromSeconds(30),
        };
    });
builder.Services.AddAuthorization();

// RabbitMQ + outbox (ServiceDefaults). User only publishes: UserRegistered and UserContactChanged
// go out through the outbox, in the same transaction as the change (D44, D57).
builder.AddMessaging<WebApplicationBuilder, UserDbContext>("user");

// Adds the database to /health/ready (ServiceDefaults maps the endpoints).
builder.Services.AddHealthChecks().AddDbContextCheck<UserDbContext>("database");

// ---------- HTTP pipeline (middleware, runs in this order for each request) ----------

var app = builder.Build();

app.UseServiceDefaults();   // request logging + /health/live and /health/ready
app.UseExceptionHandler();  // unhandled exceptions -> 500 ProblemDetails
app.UseStatusCodePages();   // empty 4xx/5xx responses (e.g. 401 from JwtBearer) -> ProblemDetails

if (app.Environment.IsDevelopment())
    app.MapOpenApi();

// Apply migrations (and seed) at startup when enabled: Development and Docker Compose turn it on
// (D39). EF Core takes a database lock while migrating, so parallel replicas are safe.
if (app.Configuration.GetValue("Database:MigrateOnStartup", false))
    await DatabaseInitializer.InitializeAsync(app.Services, app.Configuration, app.Logger);

app.UseAuthentication();
app.UseRequestContextTelemetry(); // UserId (and OrderId from the route) on logs and spans (D60)
app.UseAuthorization();

app.MapControllers();

app.Run();

// Makes the auto-generated Program class visible to the test project (WebApplicationFactory<Program>).
public partial class Program;
