# ShopScale

An e-commerce platform built as .NET 10 microservices: a portfolio project.
Architecture, decisions and phases are in [DESIGN.md](DESIGN.md).

[![CI](https://github.com/bennyberg/e-commerce-platform/actions/workflows/ci.yml/badge.svg)](https://github.com/bennyberg/e-commerce-platform/actions/workflows/ci.yml)

**Status:** complete for now. All four phases planned in [DESIGN.md](DESIGN.md) are done; ideas for later are
under "Open Questions" (§14) there, and a script for a demo video is in [docs/demo.md](docs/demo.md).

- **Phase 1, core services:** User (register, login, RS256 JWT + JWKS, refresh tokens), Product (catalog,
  categories, stock, admin endpoints), Cart (Redis), Order (checkout, order history, cancel, admin status), the YARP
  gateway, shared ServiceDefaults, an Aspire AppHost and Docker Compose.
- **Phase 2, messaging and the checkout saga:** RabbitMQ + MassTransit with the transactional outbox. Order keeps its
  own price catalog from Product's events. The checkout saga reserves stock and cancels on out-of-stock, customer
  cancel or payment timeout. Payment (Stripe test mode, or a fake gateway without keys; see "Payments") confirms the
  order, and a declined card cancels it and releases the stock. Notification emails the customer when an order is
  confirmed or cancelled (Mailpit locally, see "Emails").
- **Phase 3, observability:** logs, traces and metrics from every service flow into Grafana; a checkout's logs and
  traces can be found by its OrderId, and dashboards show the services, the message queues and the checkouts (see
  "Observability").
- **Phase 4, delivery:** CI per changed service with images on GHCR, Kubernetes manifests on a local k3d cluster
  with the observability stack, autoscaling of Product and the gateway under a k6 load test, the Angular storefront
  (catalog, login, cart, Stripe checkout, my orders), and GitOps deploys: Argo CD rolls out what CI builds on
  `main` (see "Run on Kubernetes" and "CI").

## Architecture

Six services, each owning its own data, behind one gateway. Requests the user waits for are HTTP (solid
arrows); everything else travels as messages through RabbitMQ (dashed arrows), so a slow or stopped service
doesn't block the others. Details and the reasons behind each choice: [DESIGN.md](DESIGN.md).

```mermaid
flowchart LR
    browser(["Browser"])

    subgraph entry ["Entry: ingress (Kubernetes) or nginx (Compose)"]
        web["Storefront<br/>Angular, served by nginx"]
        gateway["Gateway (YARP)<br/>checks JWTs, rate limits"]
    end

    subgraph services ["Services (.NET 10), each with its own database"]
        user["<b>User</b><br/>accounts, login, signs JWTs<br/><i>Postgres</i>"]
        product["<b>Product</b><br/>catalog, stock<br/><i>Postgres</i>"]
        cart["<b>Cart</b><br/><i>Redis</i>"]
        order["<b>Order</b><br/>orders, checkout saga<br/><i>Postgres</i>"]
        payment["<b>Payment</b><br/><i>Postgres</i>"]
        notification["<b>Notification</b><br/>emails, SMS<br/><i>Postgres</i>"]
    end

    rabbit{{"RabbitMQ<br/>MassTransit, outbox"}}
    stripe(["Stripe"])
    mail(["SMTP<br/>Mailpit locally"])

    browser -- "pages" --> web
    browser -- "/api/..." --> gateway
    browser -- "card details (Stripe.js)" --> stripe
    gateway --> user & product & cart & order & payment
    order -- "cart at checkout" --> cart
    payment -- "PaymentIntents" --> stripe
    stripe -- "webhook" --> gateway
    notification --> mail

    user -.-> rabbit
    product <-.-> rabbit
    order <-.-> rabbit
    payment <-.-> rabbit
    rabbit -.-> cart
    rabbit -.-> notification
```

What the dashed arrows carry:

- **User → Notification:** `UserRegistered`, `UserContactChanged`, so Notification has its own copy of contact details.
- **Product → Order:** `ProductCreated/Updated/Deleted`, so Order prices a checkout from its own copy of the catalog
  and doesn't need Product to be up.
- **Order ↔ Product, Payment, Cart:** the checkout saga's commands and replies (below).
- **Order → Notification:** `OrderConfirmed`, `OrderCancelled`, which become emails.

Not drawn: every service also sends logs, traces and metrics through an OpenTelemetry Collector to Loki, Tempo and
Prometheus, shown in Grafana (see "Observability" below).

### One checkout, step by step

Checkout answers at once (202). The checkout saga in Order then drives the rest through RabbitMQ, while the
storefront polls the order every 2 seconds and shows each step. All browser calls go through the gateway (left out
here).

```mermaid
sequenceDiagram
    autonumber
    actor B as Browser
    participant O as Order (saga)
    participant C as Cart
    participant P as Product
    participant Pay as Payment
    participant S as Stripe
    participant N as Notification

    B->>O: POST /api/orders/checkout (Idempotency-Key)
    O->>C: GET /internal/cart/{userId}
    C-->>O: items and quantities
    Note over O: prices each line from its catalog copy,<br/>saves the order and starts the saga<br/>(one transaction, outbox)
    O-->>B: 202 Accepted { orderId }

    O-)P: ReserveStock
    P-)O: StockReserved
    O-)Pay: CreatePayment
    Pay->>S: create PaymentIntent
    Note over O: AwaitingPayment, 15-minute timeout starts

    B->>Pay: GET /api/payments/order/{orderId}
    Pay-->>B: clientSecret
    B->>S: confirm the card (Stripe's Payment Element)
    S->>Pay: webhook payment_intent.succeeded (signed)
    Pay-)O: PaymentSucceeded

    O-)P: CommitStock
    O-)C: ClearCart (the ordered items)
    O-)N: OrderConfirmed
    N->>N: confirmation email
    Note over B,O: the next poll shows Confirmed
```

Solid arrows are HTTP; open arrows (`-)`) are RabbitMQ messages. When something goes wrong, the saga cancels the
order and undoes what was done ([DESIGN.md §7](DESIGN.md#7-checkout-saga-order-service-masstransit-state-machine)):

- **Out of stock** (step 6 is `StockReservationFailed` instead): cancelled, nothing to undo.
- **Card declined**, **no payment within 15 minutes**, or **the customer cancels**: the reserved stock is released
  and the PaymentIntent cancelled.
- **A payment that arrives after the order was cancelled** is refunded.
- Every message may arrive twice or late; each step ignores repeats, so the result is the same.

## Prerequisites

- .NET SDK 10.0.4xx (pinned in `global.json`)
- Docker (running)
- `openssl` (to generate a JWT signing key)
- For storefront development only: Node.js 24 (`nvm install 24`; `web/.nvmrc` pins it)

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

The console prints a dashboard link (logs, traces, metrics, pgAdmin, RabbitMQ management UI, Mailpit inbox).

**Clients use the gateway:** http://localhost:5080/api/... (e.g. `/api/auth/login`, `/api/products`,
`/api/cart`, `/api/orders/checkout`). It checks tokens, applies rate limits and never exposes `/internal/**`.
The services' own ports below are for development and debugging only.

| Service | URL | Requests to try |
|---|---|---|
| User | http://localhost:5090 | [User.Api.http](src/Services/User/User.Api/User.Api.http) |
| Product | http://localhost:5100 | [Product.Api.http](src/Services/Product/Product.Api/Product.Api.http) |
| Cart | http://localhost:5110 | [Cart.Api.http](src/Services/Cart/Cart.Api/Cart.Api.http) |
| Order | http://localhost:5120 | [Order.Api.http](src/Services/Order/Order.Api/Order.Api.http) |
| Payment | http://localhost:5130 | |
| Notification | http://localhost:5140 | none: no HTTP API, only `/health/*` |

In Development, Product starts with a sample catalog. Admin endpoints need an access token from
logging in as the admin account configured above.

Stop with Ctrl+C. The Postgres, Redis and RabbitMQ containers keep running between runs (data in Docker volumes).

**Upgrading a database created before Phase 2:** its products were seeded before any events existed, so Order's
price catalog starts empty and checkout answers 422. Fill it once as admin: `POST /api/products/republish`
(also in [Product.Api.http](src/Services/Product/Product.Api/Product.Api.http)). Likewise, users who registered
before the Notification service existed get no emails until you run `POST /api/users/republish` once as admin.

## Run the whole system with Docker Compose

Everything runs in containers; only the storefront (http://localhost:8081), the gateway (http://localhost:8080) and
the Mailpit inbox (http://localhost:8025) are published.

```bash
./deploy/compose/init-secrets.sh                                   # once: generates secrets (gitignored)
docker compose -f deploy/compose/docker-compose.yml up --build -d
./deploy/compose/smoke-test.sh                                     # register → login → browse → cart → order
```

- Admin login: `admin@shopscale.local` / `cat deploy/compose/secrets/admin_password`
- Logs: `docker compose -f deploy/compose/docker-compose.yml logs -f gateway` (JSON lines), or Grafana (below)
- Stop: `docker compose -f deploy/compose/docker-compose.yml down` (add `-v` to delete the data)
- Change the port or admin email: copy `deploy/compose/.env.example` to `.env`
- Upgrading a stack created before Phase 2: run `init-secrets.sh` again (it only adds missing secrets), then
  `up --build -d`, then add the databases of new services to the existing Postgres volume and restart them:
  `docker compose -f deploy/compose/docker-compose.yml exec postgres bash /docker-entrypoint-initdb.d/init-databases.sh`
  (skips existing ones), and republish the catalog and the users once as admin, as described above.
  Phase 3 adds a Grafana password: run `init-secrets.sh` again before `up --build -d`

## Run on Kubernetes (local k3d)

The same system on a local Kubernetes cluster: [k3d](https://k3d.io) runs k3s inside Docker. The manifests are in
`deploy/k8s/` (Kustomize: `base/` for everything, `overlays/local/` for this cluster). The cluster pulls the images
CI pushed to GHCR, so it runs what `main` built, not your local changes.

Deploys are GitOps (D77): **Argo CD** runs in the cluster and applies `deploy/k8s/overlays/local` from `main` on
GitHub. After CI builds new images on `main`, it commits their commit SHA into that overlay; Argo CD notices within a
minute and rolls the new pods out. So a merged PR reaches the cluster by itself, and reverting the
"Deploy … to the local cluster" commit rolls it back. Changes made with `kubectl` to anything Argo CD manages are
undone (self-heal); change the files and merge instead.

1. Install k3d (one binary; Linux/WSL): download `k3d-linux-amd64` from the
   [k3d releases](https://github.com/k3d-io/k3d/releases), then `install -m 755 k3d-linux-amd64 ~/.local/bin/k3d`.
2. The images are private: create a GitHub token (Settings → Developer settings → Personal access tokens → Tokens
   (classic)) with **only** the `read:packages` scope, and save it to `deploy/k8s/overlays/local/secrets/ghcr_token`
   (gitignored).
3. Argo CD reads the private repo with an SSH deploy key. The first `up.sh` run creates it in the same folder and stops;
   add its public half to GitHub as a **read-only** deploy key (`gh repo deploy-key add
   deploy/k8s/overlays/local/secrets/argocd_deploy_key.pub --title shopscale-argocd`), then run `up.sh` again.
4. Start everything (creates the cluster and the secrets, installs Argo CD, which then deploys everything; waits; a
   few minutes the first time):

```bash
deploy/k8s/overlays/local/up.sh
```

- Storefront: http://localhost:8088
- API: http://localhost:8088/api/products (`deploy/compose/smoke-test.sh http://localhost:8088` runs the smoke test)
- Emails: http://mailpit.localhost:8088
- Grafana: http://grafana.localhost:8088 (user `admin`, password: `cat deploy/compose/secrets/grafana_admin_password`),
  with the same data sources, dashboards and queries as in Compose (see "Observability" below)
- Secrets come from `deploy/compose/secrets` (created if missing), so the admin password and Stripe keys are the
  same as in Compose. With a Stripe key set, up.sh also starts a `stripe-cli` pod that forwards Stripe's webhooks to
  the gateway, so card payments complete in the cluster too (D73).
- Look around: `kubectl -n shopscale get pods`, `kubectl -n shopscale logs deploy/order`,
  `kubectl -n shopscale describe pod <name>`
- Argo CD: http://argocd.localhost:8088 (user `admin`, password:
  `kubectl -n argocd get secret argocd-initial-admin-secret -o jsonpath='{.data.password}' | base64 -d`): what's
  deployed, at which commit, and each sync
- New CI build of `main`: nothing to do, Argo CD deploys it. To trigger a check now: the app's "Refresh" button
- Stop and delete everything, data included: `k3d cluster delete shopscale`

### Autoscaling demo

Product and the gateway each have a HorizontalPodAutoscaler: 1 to 4 pods, adding pods when their CPU goes above
70% of what they request, removing them 2 minutes after the load drops. To watch it:

1. Open Grafana → Dashboards → ShopScale → **Autoscaling** (http://grafana.localhost:8088), or run
   `kubectl -n shopscale get hpa --watch` in a second terminal.
2. Start the load test: 60 simulated visitors browsing the catalog for about 4 minutes, with [k6](https://k6.io)
   in Docker:

```bash
docker run --rm -i --network host -e VUS=60 grafana/k6:2.4.0 run - < tests/load/browse.js
```

Within a minute Product goes to 4 pods and the gateway to 2–3; when the test ends, k6 prints the request rate,
latency percentiles and error rate (the run fails above 1% errors or a p95 of 1 s). `VUS` changes the number of
visitors, `HOLD` (e.g. `HOLD=5m`) the length of the peak.

## Payments

**In the storefront** checkout and payment happen on the order page: with the fake gateway it shows "Simulate
successful payment" and "Simulate declined card" buttons; with Stripe it shows Stripe's card form (test card
`4242 4242 4242 4242`, any future date, any CVC). For the card form, put the publishable key of the same Stripe
account (`pk_test_...`) into `deploy/compose/secrets/stripe_publishable_key` (created empty by `init-secrets.sh`),
then restart the storefront (`docker compose ... up -d web`, or `deploy/k8s/overlays/local/up.sh` and
`kubectl -n shopscale rollout restart deployment web`). The steps below do the same through the API.

**Without Stripe keys (default)** Payment uses a fake gateway (D53). After checkout, poll
`GET /api/payments/order/{orderId}` until it answers, then decide the card's fate yourself:

```bash
curl -X POST http://localhost:8080/api/payments/order/$ORDER_ID/simulate \
  -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" -d '{"outcome":"succeeded"}'   # or "failed"
```

`GET /api/orders/{orderId}` then shows `Confirmed` (or `Cancelled`). Unpaid orders are cancelled after 15 minutes.

**With Stripe test mode** you need a Stripe account's test secret key (`sk_test_...`; live keys are refused).
Stripe's webhook events are forwarded to the gateway by the Stripe CLI container (D54), and Payment checks their
signature with the CLI's webhook secret (`whsec_...`). Never paste the keys into chat or commit them.

- Aspire:
  ```bash
  dotnet user-secrets --project src/AppHost set "Parameters:stripe-secret-key" "sk_test_..."
  # the CLI's webhook secret is stable per key; print it once:
  docker run --rm -e STRIPE_API_KEY="sk_test_..." stripe/stripe-cli:v1.56.4 listen --print-secret
  dotnet user-secrets --project src/AppHost set "Parameters:stripe-webhook-secret" "whsec_..."
  ```
  The AppHost then starts the `stripe-cli` container and gives Payment both secrets.
- Docker Compose: put the key into `deploy/compose/secrets/stripe_secret_key` (created empty by `init-secrets.sh`),
  then write the webhook secret straight into its file and start with the `stripe` profile:
  ```bash
  docker compose -f deploy/compose/docker-compose.yml --profile stripe run --rm --entrypoint sh stripe-cli \
    -c 'STRIPE_API_KEY="$(cat /run/secrets/stripe_secret_key)" stripe listen --print-secret' \
    > deploy/compose/secrets/stripe_webhook_secret
  docker compose -f deploy/compose/docker-compose.yml --profile stripe up -d
  ```

To pay without the storefront, confirm the PaymentIntent with a [Stripe test card](https://docs.stripe.com/testing)
through the Stripe CLI:

1. Find the PaymentIntent id. `GET /api/payments/order/{orderId}` returns a `clientSecret` such as
   `pi_3Qabc_secret_xyz`. The id is the part before `_secret_`: `pi_3Qabc`.
2. Confirm it with a test payment method: `pm_card_visa` (the card `4242 4242 4242 4242`, always succeeds) or
   `pm_card_chargeDeclined` (always declined). If the Stripe CLI isn't installed, run it in a one-off container:
   ```bash
   read -rs STRIPE_API_KEY && export STRIPE_API_KEY   # paste the sk_test_ key; it isn't echoed
   docker run --rm -e STRIPE_API_KEY stripe/stripe-cli:v1.56.4 \
     payment_intents confirm pi_3Qabc --payment-method pm_card_visa
   ```
   `-e STRIPE_API_KEY` with no value copies the variable from your shell, so the key never appears on the command line.

Stripe then sends the webhook, the `stripe-cli` container forwards it, and `GET /api/orders/{orderId}` shows
`Confirmed` (or `Cancelled` for the declined card).

## Emails

When an order is confirmed or cancelled, the Notification service emails the customer. Locally every email goes
to [Mailpit](https://mailpit.axllent.org/), a fake mail server with a web inbox: nothing reaches a real address.

- Aspire: the `mailpit` resource's `http` link in the dashboard
- Docker Compose: http://localhost:8025 (`MAILPIT_PORT` in `.env` changes it)

Customers with a phone number also get a text; in development it's only written to the Notification log (D58):
look for `SMS to` in the dashboard or in `docker compose -f deploy/compose/docker-compose.yml logs notification`.

## Observability

In Docker Compose every service sends its traces, metrics and logs to an OpenTelemetry Collector, which stores them
in Tempo, Prometheus and Loki. Look at all three in **Grafana: http://localhost:3000**, user `admin`, password:
`cat deploy/compose/secrets/grafana_admin_password` (`GRAFANA_PORT` in `.env` changes the port).
Aspire doesn't run this stack; its own dashboard shows the same data during development.

Follow one order (Grafana → Explore):

- **Traces** (data source Tempo, TraceQL): `{ span.order.id = "<OrderId>" }`. The checkout request is one trace
  (gateway → Order → Cart → saga → Product → Payment); the payment outcome is a second one (Payment → saga →
  Product, Cart → Notification) with a link back to the checkout trace (D61). "Logs for this span" opens its logs.
- **Logs** (data source Loki): `{service_name=~".+"} | OrderId = "<OrderId>"`. Each line's "View trace" opens its
  trace. Other filters: `| UserId = "<UserId>"`, `{service_name="payment"}`, `|= "error"`.
- **Metrics** (data source Prometheus), e.g. requests per second per service:
  `sum by (job) (rate(http_server_request_duration_seconds_count[5m]))`.

Dashboards (Grafana → Dashboards → folder **ShopScale**):

- **Services**: requests per second, 5xx share and p95 latency per service and per route; memory. Pick one service
  at the top.
- **Messaging**: messages waiting per queue, messages in `_error` queues (failed after all retries: should be 0),
  queues without a consumer, messages handled and failed per message type.
- **Checkout**: sagas awaiting payment / reserving stock right now, checkouts started, confirmed and cancelled per
  minute, cancellations by reason, refunds.

They are files in `deploy/compose/observability/grafana/dashboards/` and read-only in Grafana: change the JSON and
restart Grafana (Compose) or run `up.sh` again (Kubernetes uses the same files). Metrics arrive every 15 s, so a new checkout shows up after up to half a minute.

## Storefront (Angular)

A minimal shop in [web/](web/), written in Angular with Angular Material (DESIGN.md D14, D67–D71). So far: the
catalog (category filter, search, paging) and product pages, registering and logging in, the cart, checkout with
payment (Stripe's card form, or the fake gateway's buttons; see "Payments" below), and "My orders" with each order's
progress shown live as the checkout saga runs.
The login stays across reloads: the refresh token is an HttpOnly cookie the page's JavaScript can't read (D70).

- In Compose and Kubernetes it runs as the `web` container: nginx serves the built app on the same address as the
  API (see the URLs above), so the browser needs no CORS.
- To work on it with live reload, start the backend (Compose or Aspire), then:

```bash
cd web
nvm use              # Node 24, from .nvmrc
npm ci               # once, and after package-lock.json changes
npm start            # http://localhost:4200; /api goes to Compose's gateway on 8080
API_URL=http://localhost:5080 npm start   # the same against Aspire's gateway
```

## Tests

```bash
dotnet test   # needs Docker: integration tests start a throwaway Postgres with Testcontainers;
              # RabbitMQ is replaced by MassTransit's in-memory test harness
cd web && npx ng test --watch=false   # storefront unit tests (Vitest, no browser needed)
```

## CI

GitHub Actions ([.github/workflows/ci.yml](.github/workflows/ci.yml)) runs on every pull request and every push to
`main`. It works out which services changed (a change to `src/Contracts`, `src/ServiceDefaults` or the test helpers
counts for all of them) and, for each one, runs its test project and builds its Docker image. A change under `web/`
runs the storefront's unit tests and builds its nginx image (`shopscale-web`). On `main` the images
are pushed to GitHub's registry as `ghcr.io/bennyberg/shopscale-<service>`, tagged with the commit SHA and `latest`,
and a last job ("Update image tags") commits the new SHAs to `deploy/k8s/overlays/local/kustomization.yaml`, which
Argo CD deploys to the local cluster (D77). "Run workflow" on the Actions tab builds and deploys every service.

