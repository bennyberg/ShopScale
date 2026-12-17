using ShopScale.CartService.Messaging;
using ShopScale.Contracts.Cart;
using ShopScale.CartService.Cart;
using ShopScale.CartService.Internal;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

// Shared setup from src/ServiceDefaults: Serilog, OpenTelemetry, health checks, HttpClient defaults.
builder.AddServiceDefaults();
// Validates JWTs issued by the User service (keys fetched from Auth:Authority).
builder.AddJwtAuthentication();

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();

builder.Services.AddOptions<CartOptions>()
    .Bind(builder.Configuration.GetSection(CartOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.Configure<InternalApiOptions>(builder.Configuration.GetSection(InternalApiOptions.SectionName));

// One ConnectionMultiplexer for the whole app: it is thread-safe and designed to be shared
// (it keeps its own pooled connections). AbortOnConnectFail=false lets the service start
// while Redis is down; /health/ready reports it until Redis is back.
builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
{
    var connectionString = builder.Configuration.GetConnectionString("CartRedis")
        ?? throw new InvalidOperationException("Connection string 'CartRedis' is missing.");
    var redisOptions = ConfigurationOptions.Parse(connectionString);
    redisOptions.AbortOnConnectFail = false;
    return ConnectionMultiplexer.Connect(redisOptions);
});
builder.Services.AddSingleton<CartStore>();
builder.Services.AddHealthChecks().AddCheck<RedisHealthCheck>("redis");

// RabbitMQ (ServiceDefaults), without outbox/inbox: Cart has no relational database. The checkout
// saga's ClearCart arrives on queue "cart-commands".
builder.AddMessaging("cart", bus =>
    bus.AddConsumer<ClearCartConsumer>().Endpoint(e => e.Name = CartQueue.Name));

var app = builder.Build();

app.UseServiceDefaults();   // request logging + /health/live and /health/ready
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
    app.MapOpenApi();

app.UseAuthentication();
app.UseRequestContextTelemetry(); // UserId (and OrderId from the route) on logs and spans (D60)
app.UseAuthorization();
app.MapControllers();

app.Run();

// Visible to the test project (WebApplicationFactory<Program>).
public partial class Program;
