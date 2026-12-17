# ShopScale

An e-commerce platform built as .NET 10 microservices: a portfolio project.
Architecture, decisions and phases are in [DESIGN.md](DESIGN.md).

**Status:** Phase 1 complete; Phase 2 in progress. Done: User service (register, login, RS256 JWT + JWKS, refresh
tokens), Product service (catalog, categories, stock, admin endpoints), Cart service (Redis), Order service (checkout,
order history, cancel, admin status), YARP gateway, shared ServiceDefaults, Aspire AppHost, Docker Compose.
Phase 2 so far: RabbitMQ + MassTransit with the transactional outbox; Product publishes product events and Order
keeps its own price catalog from them, so checkout no longer calls Product. The checkout saga reserves stock,
cancels on out-of-stock, customer cancel or payment timeout, and releases stock when needed.
Next: the Payment service (Stripe test mode), which completes the saga, then notifications.

## Prerequisites

- .NET SDK 10.0.4xx (pinned in `global.json`)
- Docker (running)
- `openssl` (to generate a JWT signing key)

## Run everything with Aspire (recommended for development)

One-time setup: give the AppHost a JWT signing key and the admin account's credentials.

```bash
dotnet user-secrets --project src/AppHost set "Parameters:jwt-private-key" \
  "$(openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:2048)"
dotnet user-secrets --project src/AppHost set "Parameters:admin-email" "admin@shopscale.local"
dotnet user-secrets --project src/AppHost set "Parameters:admin-password" "<a strong password>"
dotnet user-secrets --project src/AppHost set "Parameters:internal-api-key" "$(openssl rand -hex 32)"
```

Start:

```bash
ASPIRE_ALLOW_UNSECURED_TRANSPORT=true dotnet run --project src/AppHost --launch-profile http
```

The console prints a dashboard link (logs, traces, metrics, pgAdmin, RabbitMQ management UI).

**Clients use the gateway:** http://localhost:5080/api/... (e.g. `/api/auth/login`, `/api/products`,
`/api/cart`, `/api/orders/checkout`). It checks tokens, applies rate limits and never exposes `/internal/**`.
The services' own ports below are for development and debugging only.

| Service | URL | Requests to try |
|---|---|---|
| User | http://localhost:5090 | [User.Api.http](src/Services/User/User.Api/User.Api.http) |
| Product | http://localhost:5100 | [Product.Api.http](src/Services/Product/Product.Api/Product.Api.http) |
| Cart | http://localhost:5110 | [Cart.Api.http](src/Services/Cart/Cart.Api/Cart.Api.http) |
| Order | http://localhost:5120 | [Order.Api.http](src/Services/Order/Order.Api/Order.Api.http) |

In Development, Product starts with a sample catalog. Admin endpoints need an access token from
logging in as the admin account configured above.

Stop with Ctrl+C. The Postgres, Redis and RabbitMQ containers keep running between runs (data in Docker volumes).

**Upgrading a database created before Phase 2:** its products were seeded before any events existed, so Order's
price catalog starts empty and checkout answers 422. Fill it once as admin: `POST /api/products/republish`
(also in [Product.Api.http](src/Services/Product/Product.Api/Product.Api.http)).

## Run the whole system with Docker Compose

Everything runs in containers; only the gateway is published, on http://localhost:8080.

```bash
./deploy/compose/init-secrets.sh                                   # once: generates secrets (gitignored)
docker compose -f deploy/compose/docker-compose.yml up --build -d
./deploy/compose/smoke-test.sh                                     # register → login → browse → cart → order
```

- Admin login: `admin@shopscale.local` / `cat deploy/compose/secrets/admin_password`
- Logs: `docker compose -f deploy/compose/docker-compose.yml logs -f gateway` (JSON lines)
- Stop: `docker compose -f deploy/compose/docker-compose.yml down` (add `-v` to delete the data)
- Change the port or admin email: copy `deploy/compose/.env.example` to `.env`
- Upgrading a stack created before Phase 2: run `init-secrets.sh` again (it only adds the new RabbitMQ secrets),
  `up --build -d`, then republish the catalog once as admin, as described above

## Tests

```bash
dotnet test   # needs Docker: integration tests start a throwaway Postgres with Testcontainers;
              # RabbitMQ is replaced by MassTransit's in-memory test harness
```
