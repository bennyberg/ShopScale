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
var paymentDb = postgres.AddDatabase("PaymentDb", databaseName: "shopscale_payment");
var notificationDb = postgres.AddDatabase("NotificationDb", databaseName: "shopscale_notification");

// Redis for carts (D5). Carts expire on their own, but a data volume keeps them across restarts.
var cartRedis = builder.AddRedis("CartRedis")
    .WithDataVolume()
    .WithLifetime(ContainerLifetime.Persistent);

// RabbitMQ for events and commands between services (D3). The masstransit/rabbitmq image is
// RabbitMQ with the delayed-message-exchange plugin (D45) and the management UI already enabled.
// Aspire generates the password once and keeps it in user-secrets, like Postgres's.
var rabbitMq = builder.AddRabbitMQ("RabbitMq")
    .WithImage("masstransit/rabbitmq", "4.3.3")
    .WithHttpEndpoint(targetPort: 15672, name: "management") // management UI, linked from the dashboard
    .WithDataVolume()
    .WithLifetime(ContainerLifetime.Persistent);

// Mailpit: a fake mail server for development. It accepts every email over SMTP and shows it in
// a web inbox (linked from the dashboard as "http"). Nothing is ever delivered to a real address.
var mailpit = builder.AddContainer("mailpit", "axllent/mailpit", "v1.35.1")
    .WithHttpEndpoint(targetPort: 8025, name: "http")
    .WithEndpoint(targetPort: 1025, name: "smtp", scheme: "tcp");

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

// Notification: no HTTP API, only messages in and emails out (§6.6).
var mailpitSmtp = mailpit.GetEndpoint("smtp");
var notification = builder.AddDotnetProject("notification", "../Services/Notification/Notification.Api/Notification.Api.csproj")
    .WithReference(notificationDb)
    .WithReference(rabbitMq)
    .WaitFor(notificationDb)
    .WaitFor(rabbitMq)
    .WaitFor(mailpit)
    .WithEnvironment("Smtp__Host", mailpitSmtp.Property(EndpointProperty.Host))
    .WithEnvironment("Smtp__Port", mailpitSmtp.Property(EndpointProperty.Port))
    .WithHttpHealthCheck("/health/ready");

var user = builder.AddDotnetProject("user", "../Services/User/User.Api/User.Api.csproj")
    .WithReference(userDb)              // injects ConnectionStrings__UserDb
    .WithReference(rabbitMq)            // publishes UserRegistered / UserContactChanged (D57)
    .WaitFor(userDb)                    // don't start until the database accepts connections
    .WaitFor(rabbitMq)
    // Notification's queue must exist before User publishes its first event (the admin, on a
    // fresh database): RabbitMQ drops a message no queue is bound for. Same as Product → Order.
    // Recovery: POST /api/users/republish (D57).
    .WaitFor(notification)
    .WithEnvironment("Jwt__PrivateKeyPem", jwtPrivateKey)
    .WithEnvironment("Admin__Email", adminEmail)
    .WithEnvironment("Admin__Password", adminPassword)
    .WithHttpHealthCheck("/health/ready");

var cart = builder.AddDotnetProject("cart", "../Services/Cart/Cart.Api/Cart.Api.csproj")
    .WithReference(cartRedis)           // injects ConnectionStrings__CartRedis
    .WithReference(rabbitMq)            // ClearCart from the checkout saga
    .WaitFor(cartRedis)
    .WaitFor(rabbitMq)
    .WaitFor(user)
    .WithEnvironment("Auth__Authority", user.GetEndpoint("http"))
    .WithEnvironment("Internal__ApiKey", internalApiKey)
    .WithHttpHealthCheck("/health/ready");

var order = builder.AddDotnetProject("order", "../Services/Order/Order.Api/Order.Api.csproj")
    .WithReference(orderDb)
    .WithReference(rabbitMq)            // Product's events fill Order's own price catalog (D43)
    .WithReference(cart)                // service discovery: http://cart -> Cart's real URL
    .WaitFor(orderDb)
    .WaitFor(rabbitMq)
    .WaitFor(cart)
    .WithEnvironment("Auth__Authority", user.GetEndpoint("http"))
    .WithEnvironment("Internal__ApiKey", internalApiKey) // presented to Cart's /internal endpoint
    .WithHttpHealthCheck("/health/ready");

var product = builder.AddDotnetProject("product", "../Services/Product/Product.Api/Product.Api.csproj")
    .WithReference(productDb)
    .WithReference(rabbitMq)            // injects ConnectionStrings__RabbitMq
    .WaitFor(productDb)
    .WaitFor(rabbitMq)
    .WaitFor(user)                      // needs User's signing keys to validate tokens
    // Order's queue must exist before Product publishes its first events (seeding a fresh
    // database): RabbitMQ drops a message no queue is bound for. Order's /health/ready includes
    // MassTransit's bus check, so "healthy" means its queue is bound. Recovery: D46.
    .WaitFor(order)
    .WithEnvironment("Auth__Authority", user.GetEndpoint("http"))
    .WithHttpHealthCheck("/health/ready");

// Stripe test mode is optional (D53): without these two secrets Payment uses its fake gateway.
//   dotnet user-secrets --project src/AppHost set "Parameters:stripe-secret-key" "sk_test_..."
//   dotnet user-secrets --project src/AppHost set "Parameters:stripe-webhook-secret" "whsec_..."
var stripeEnabled = !string.IsNullOrWhiteSpace(builder.Configuration["Parameters:stripe-secret-key"]);

var payment = builder.AddDotnetProject("payment", "../Services/Payment/Payment.Api/Payment.Api.csproj")
    .WithReference(paymentDb)
    .WithReference(rabbitMq)
    .WaitFor(paymentDb)
    .WaitFor(rabbitMq)
    .WaitFor(user)
    .WithEnvironment("Auth__Authority", user.GetEndpoint("http"))
    .WithHttpHealthCheck("/health/ready");

ParameterResource? stripeSecretKey = null;
if (stripeEnabled)
{
    stripeSecretKey = builder.AddParameter("stripe-secret-key", secret: true).Resource;
    var stripeWebhookSecret = builder.AddParameter("stripe-webhook-secret", secret: true);
    payment
        .WithEnvironment("Stripe__SecretKey", stripeSecretKey)
        .WithEnvironment("Stripe__WebhookSecret", stripeWebhookSecret);
}

// ---------- Gateway: the only entry point for clients (http://localhost:5080/api/...) ----------

var gateway = builder.AddDotnetProject("gateway", "../Gateway/Gateway.csproj")
    .WithReference(user)                // service discovery for every cluster in its YARP config
    .WithReference(product)
    .WithReference(cart)
    .WithReference(order)
    .WithReference(payment)
    .WaitFor(user)
    .WaitFor(product)
    .WaitFor(cart)
    .WaitFor(order)
    .WaitFor(payment)
    .WithEnvironment("Auth__Authority", user.GetEndpoint("http"))
    .WithHttpHealthCheck("/health/ready");

// With Stripe keys: the Stripe CLI forwards webhook events to the gateway's public route (D54),
// the same path Stripe would call in production.
if (stripeSecretKey is not null)
{
    builder.AddContainer("stripe-cli", "stripe/stripe-cli", "v1.56.4")
        .WithEnvironment("STRIPE_API_KEY", stripeSecretKey)
        .WithArgs(context =>
        {
            context.Args.Add("listen");
            context.Args.Add("--events"); // the CLI requires the list; these are the two Payment handles
            context.Args.Add("payment_intent.succeeded,payment_intent.payment_failed");
            context.Args.Add("--forward-to");
            context.Args.Add(ReferenceExpression.Create($"{gateway.GetEndpoint("http")}/api/payments/webhook"));
        })
        .WaitFor(gateway);
}

builder.Build().Run();
