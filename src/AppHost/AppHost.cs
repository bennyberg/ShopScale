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

// ---------- Secrets ----------

// RS256 private key (PEM) for signing JWTs. Set it once with:
//   dotnet user-secrets --project src/AppHost set "Parameters:jwt-private-key" "$(openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:2048)"
var jwtPrivateKey = builder.AddParameter("jwt-private-key", secret: true);

// ---------- Services ----------

builder.AddDotnetProject("user", "../Services/User/User.Api/User.Api.csproj")
    .WithReference(userDb)              // injects ConnectionStrings__UserDb
    .WaitFor(userDb)                    // don't start until the database accepts connections
    .WithEnvironment("Jwt__PrivateKeyPem", jwtPrivateKey)
    .WithHttpHealthCheck("/health/ready");

builder.Build().Run();
