// .NET Aspire AppHost: development only (DESIGN.md D10).
// `dotnet run --project src/AppHost` starts every resource below, wires connection strings
// and OpenTelemetry into the services, and opens the dashboard (logs, traces, metrics).
// Docker Compose (deploy/compose) is the separate, hand-written way to run the system.

var builder = DistributedApplication.CreateBuilder(args);

// ---------- Infrastructure ----------

// One Postgres server; each service gets its own database on it (database-per-service, D5).
// The admin password is generated once and kept in this project's user-secrets.
var postgres = builder.AddPostgres("postgres")
    .WithImageTag("17")
    .WithDataVolume()                   // data survives restarts
    .WithPgAdmin()                      // web UI for the database, linked from the dashboard
    .WithLifetime(ContainerLifetime.Persistent); // keep the container running between AppHost runs

var userDb = postgres.AddDatabase("UserDb", databaseName: "shopscale_user");
var productDb = postgres.AddDatabase("ProductDb", databaseName: "shopscale_product");
var orderDb = postgres.AddDatabase("OrderDb", databaseName: "shopscale_order");

// Redis for carts (D5). Carts expire on their own, but a data volume keeps them across restarts.
var cartRedis = builder.AddRedis("CartRedis")
    .WithDataVolume()
    .WithLifetime(ContainerLifetime.Persistent);

// ---------- Secrets ----------

// RS256 private key (PEM) for signing JWTs. Set it once with:
//   dotnet user-secrets --project src/AppHost set "Parameters:jwt-private-key" "$(openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:2048)"
var jwtPrivateKey = builder.AddParameter("jwt-private-key", secret: true);

// The admin account the User service creates at startup (D29). Set once with:
//   dotnet user-secrets --project src/AppHost set "Parameters:admin-email" "admin@shopscale.local"
//   dotnet user-secrets --project src/AppHost set "Parameters:admin-password" "<a strong password>"
var adminEmail = builder.AddParameter("admin-email");
var adminPassword = builder.AddParameter("admin-password", secret: true);

// Shared key for /internal/** endpoints (D32). Set once with:
//   dotnet user-secrets --project src/AppHost set "Parameters:internal-api-key" "$(openssl rand -hex 32)"
var internalApiKey = builder.AddParameter("internal-api-key", secret: true);

// ---------- Services ----------

var user = builder.AddDotnetProject("user", "../Services/User/User.Api/User.Api.csproj")
    .WithReference(userDb)              // injects ConnectionStrings__UserDb
    .WaitFor(userDb)                    // don't start until the database accepts connections
    .WithEnvironment("Jwt__PrivateKeyPem", jwtPrivateKey)
    .WithEnvironment("Admin__Email", adminEmail)
    .WithEnvironment("Admin__Password", adminPassword)
    .WithHttpHealthCheck("/health/ready");

var product = builder.AddDotnetProject("product", "../Services/Product/Product.Api/Product.Api.csproj")
    .WithReference(productDb)
    .WaitFor(productDb)
    .WaitFor(user)                      // needs User's signing keys to validate tokens
    .WithEnvironment("Auth__Authority", user.GetEndpoint("http"))
    .WithHttpHealthCheck("/health/ready");

var cart = builder.AddDotnetProject("cart", "../Services/Cart/Cart.Api/Cart.Api.csproj")
    .WithReference(cartRedis)           // injects ConnectionStrings__CartRedis
    .WaitFor(cartRedis)
    .WaitFor(user)
    .WithEnvironment("Auth__Authority", user.GetEndpoint("http"))
    .WithEnvironment("Internal__ApiKey", internalApiKey)
    .WithHttpHealthCheck("/health/ready");

var order = builder.AddDotnetProject("order", "../Services/Order/Order.Api/Order.Api.csproj")
    .WithReference(orderDb)
    .WithReference(cart)                // service discovery: http://cart -> Cart's real URL
    .WithReference(product)             // Phase 1 only: prices from Product (D33)
    .WaitFor(orderDb)
    .WaitFor(cart)
    .WaitFor(product)
    .WithEnvironment("Auth__Authority", user.GetEndpoint("http"))
    .WithEnvironment("Internal__ApiKey", internalApiKey) // presented to Cart's /internal endpoint
    .WithHttpHealthCheck("/health/ready");

// ---------- Gateway: the only entry point for clients (http://localhost:5080/api/...) ----------

builder.AddDotnetProject("gateway", "../Gateway/Gateway.csproj")
    .WithReference(user)                // service discovery for every cluster in its YARP config
    .WithReference(product)
    .WithReference(cart)
    .WithReference(order)
    .WaitFor(user)
    .WaitFor(product)
    .WaitFor(cart)
    .WaitFor(order)
    .WithEnvironment("Auth__Authority", user.GetEndpoint("http"))
    .WithHttpHealthCheck("/health/ready");

builder.Build().Run();
