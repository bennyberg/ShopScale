# ShopScale

An e-commerce platform built as .NET 10 microservices: a portfolio project.
Architecture, decisions and phases are in [DESIGN.md](DESIGN.md).

**Status:** Phase 1 in progress. The User service (register, login, RS256 JWT + JWKS, refresh tokens) is done,
and the shared ServiceDefaults and Aspire AppHost are set up.

## Prerequisites

- .NET SDK 10.0.4xx (pinned in `global.json`)
- Docker (running)
- `openssl` (to generate a JWT signing key)

## Run everything with Aspire (recommended for development)

One-time setup: give the AppHost a JWT signing key.

```bash
dotnet user-secrets --project src/AppHost set "Parameters:jwt-private-key" \
  "$(openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:2048)"
```

Start:

```bash
ASPIRE_ALLOW_UNSECURED_TRANSPORT=true dotnet run --project src/AppHost --launch-profile http
```

The console prints a dashboard link (logs, traces, metrics, pgAdmin). The User service listens on
http://localhost:5090. Try the requests in [User.Api.http](src/Services/User/User.Api/User.Api.http).

Stop with Ctrl+C. The Postgres container keeps running between runs (its data is kept in a Docker volume).

## Run the User service without Aspire

```bash
cp deploy/compose/.env.example deploy/compose/.env        # then set a password
docker compose -f deploy/compose/docker-compose.yml up -d # Postgres on localhost:5433

cd src/Services/User/User.Api
dotnet user-secrets set "ConnectionStrings:UserDb" \
  "Host=localhost;Port=5433;Database=shopscale_user;Username=shopscale;Password=<your password>"
dotnet user-secrets set "Jwt:PrivateKeyPem" "$(openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:2048)"
dotnet run
```

## Tests

```bash
dotnet test   # needs Docker: integration tests start a throwaway Postgres with Testcontainers
```
