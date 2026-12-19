# ShopScale — E-Commerce Microservices Platform: Design Document

> **For Claude Code:** This is the source of truth for the project's architecture. Read it fully before planning. Work **one phase at a time** (see §13) and read the Working Agreement (§0) before doing anything.

---

## 0. Working Agreement (read first)

This is a **portfolio project** for job interviews. The owner is a junior developer who is **new to C#/.NET** (comfortable with Python, TypeScript, Linux, Docker basics). The goal is that he can explain every part of the system in an interview.

- **Explain, don't just do.** When introducing a .NET concept, library, or pattern for the first time (DI, EF Core migrations, MassTransit consumers, saga state machines, etc.), briefly explain what it is and why it's used here.
- **Ask before deciding.** Anything not specified in this document is a design decision — present 2–3 options with trade-offs and a recommendation, then **wait for an answer**. Do not silently pick.
- **Small steps.** Prefer small, reviewable increments that build and run. Don't scaffold all services at once.
- **Don't deviate from decisions in §2** without raising it first and explaining why.
- **Keep this document updated.** When a new decision is made, propose an edit to this file (add to §2 or §14).
- Avoid commercial-licensed libraries: **no MediatR, no AutoMapper, MassTransit pinned to v8.x**.

---

## 1. Overview & Goals

An online store built as independently deployable microservices: users, product catalog/inventory, cart, orders, payments, notifications — behind an API gateway, communicating via REST and RabbitMQ, containerized with Docker, deployed to Kubernetes (k3s).

**Learning/portfolio goals the design must demonstrate:**
- Database-per-service and how services share data without shared databases
- Synchronous (REST) vs asynchronous (events/commands) communication
- Distributed transactions via an **orchestrated saga** with compensating actions
- Reliability: transactional outbox, idempotent consumers, retries, dead-letter queues
- Eventual consistency via **local projections** (read-only copies of other services' data)
- Observability: metrics, centralized logs, distributed tracing
- CI/CD and container orchestration with autoscaling

**Non-goals:** real payments (Stripe test mode only), multi-currency logic, product reviews/search engines, a polished frontend.

---

## 2. Decisions Log

| # | Decision | Rationale |
|---|---|---|
| D1 | **C# / .NET 10 (LTS)** for all backend services | Adds a new language to resume; strong microservices ecosystem; common in Israeli enterprise |
| D2 | **ASP.NET Core with Controllers** (not Minimal APIs) | Matches typical enterprise codebases |
| D3 | **MassTransit v8.x** over RabbitMQ | Industry-common; built-in saga state machines and EF Core outbox. v9 is commercial — stay on v8 |
| D4 | **Orchestrated saga** for checkout, owned by Order service; **plain events** for notifications | Flow lives in one place, easy to debug/explain; side effects don't need orchestration |
| D5 | **Database per service** — Postgres (EF Core + Npgsql) for User, Product, Order, Payment, Notification; **Redis** for Cart | Service autonomy; Redis fits ephemeral cart data with TTL |
| D6 | **Notification keeps a local contact projection** (`UserId → Email, Phone`) built from User events | Removes runtime dependency on User service; demonstrates projections/eventual consistency |
| D7 | **Order keeps a local product price projection** built from Product events; no sync call to Product at checkout | Checkout works even if Product is down; demonstrates versioned event handling |
| D8 | **Cart cleared only after order is confirmed**, and only the **ordered quantities are subtracted** | Failed payment doesn't lose the cart; items added during payment aren't wiped |
| D9 | **YARP** as API gateway; **no Consul/Eureka** | Docker/K8s DNS already provides service discovery; gateway logic stays in C# |
| D10 | **.NET Aspire** for local orchestration + hand-written **Dockerfiles and Docker Compose** | Aspire for dev experience and tracing dashboard; Dockerfiles/Compose because Docker skills are a project goal |
| D11 | **Grafana stack** (Prometheus, Loki, Jaeger/Tempo) via **OpenTelemetry**; **Serilog** for structured logs. No ELK | Much lighter than Elasticsearch; one UI |
| D12 | **GitHub Actions** → GHCR; **k3s** for production | K8s is more relevant than Swarm in the job market |
| D13 | Money as **integer minor units (cents)** + ISO currency code | Avoids floating-point errors |
| D14 | **Angular** minimal storefront (TypeScript, standalone components). Changed from Next.js before Phase 4c, at the owner's request. Angular is new to the owner, so its concepts are explained as they come up, like .NET's (§0) | Angular + ASP.NET Core is a common pairing in companies hiring .NET developers; still TypeScript; the backend remains the focus (a polished frontend is a non-goal, §1) |
| D15 | **One project per service**, organized by folders (`Controllers/`, `Domain/`, `Data/`, `Auth/`, `Contracts/`, …) | Fewest moving parts; easy to explain; layering can be added later if a service grows |
| D16 | User service uses **`AddIdentityCore<AppUser>`** + EF stores (users, roles, password hashing, lockout) and issues its **own RS256 JWTs**; no `MapIdentityApi` | Built-in Identity endpoints issue opaque tokens, which conflicts with RS256 + JWKS (§5) |
| D17 | **Refresh tokens:** random 256-bit, stored only as SHA-256 hash, rotated on every refresh, grouped in a family; reuse of a revoked token revokes the whole family. Concurrent rotation guarded by Postgres `xmin` | Stolen/replayed tokens are detected; a DB leak doesn't leak usable tokens |
| D18 | **Signing key** is an RSA PEM from configuration (user-secrets in dev, env var / K8s Secret in prod); `kid` = RFC 7638 thumbprint of the public key | Same mechanism in every environment; stable JWKS across restarts and replicas |
| D19 | All NuGet packages pinned to the **10.x** line (.NET 11 packages don't target net10.0) | Stay on the LTS release from D1. Also applies to libraries that follow .NET's versioning (e.g. Serilog.AspNetCore 11 pulls in Microsoft.Extensions 11) |
| D20 | **Serilog is the only logging pipeline**: console (readable text in Development, compact JSON elsewhere) + OTLP via `Serilog.Sinks.OpenTelemetry`. Traces and metrics use the OpenTelemetry SDK. All of it lives in `ServiceDefaults` | One place to configure logs; logs carry TraceId so they link to traces |
| D21 | **Aspire 17.x AppHost owns dev infrastructure**: its own Postgres (persistent container + data volume + pgAdmin), one database per service; secrets (JWT key) are AppHost secret parameters in its user-secrets | One command starts everything; Compose remains the separate hand-written path (D10) |
| D22 | `/health/live` and `/health/ready` are mapped **in every environment** (K8s probes need them); they return only Healthy/Unhealthy | The Aspire template maps them in Development only |
| D23 | Services validate JWTs via **`Auth:Authority` = User service URL**: User serves a minimal `/.well-known/openid-configuration` pointing to its JWKS; a shared `AddJwtAuthentication()` in ServiceDefaults (+ `admin` policy) | Keys are fetched and cached automatically and re-fetched on key rotation; one line per service |
| D24 | Products are **soft-deleted** (`IsDeleted`); every change increments `Version` | Old orders and the Phase 2 `ProductDeleted` event still refer to an existing row |
| D25 | **Many-to-many categories** (`ProductCategories` join table), managed through admin `POST/DELETE /categories`; products reference existing category ids | Flexible catalog; no accidental categories from typos |
| D26 | Catalog search = Postgres **`ILIKE`** substring match on name; **offset paging** (`page`, `pageSize` ≤ 100) returning `{ items, page, pageSize, totalCount }` | Simple and explainable; search engines are a non-goal |
| D27 | Stock in a separate **`Inventory`** table (`ProductId, Available, Reserved`, xmin concurrency token); `PUT /products/{id}/stock` **sets** `Available` | Stock updates don't conflict with catalog edits; Phase 2 reservations get their own home |
| D28 | Product seeds a **sample catalog in Development** (`SeedSampleData`), only into an empty database | Browsing works immediately for demos and later steps |
| D29 | The first **admin is created from configuration** (`Admin:Email`, `Admin:Password`) at User startup; existing accounts are promoted | Nothing hardcoded; works in every environment |
| D30 | **Cart stores only `productId → qty`**; the frontend gets names/prices from Product's batch lookup `GET /products?ids=a,b,c` (≤ 100 ids). Cart accepts any product id; Order rejects unknown/deleted products at checkout | Keeps §9.6 (no Cart → Product call); Cart keeps working when Product is down |
| D31 | `POST /cart/items` **adds** to the existing quantity; `PATCH` sets it. Limits: **50 lines, 99 per line** (configurable). Check-and-write runs as a **Redis Lua script** (atomic) | Matches "add to cart" twice; parallel requests can't exceed limits |
| D32 | `/internal/**` endpoints: not routed by the gateway **and** require an `X-Internal-Api-Key` header (shared secret from config, constant-time compare, fail closed if unset) | Defense in depth; simple to explain |
| D33 | ~~**Phase 1 only:** Order prices checkout lines with one call to Product's batch lookup, behind `IProductPriceSource`. Phase 2 swaps the implementation for the `ProductCatalog` projection (D7) | Documented, temporary exception to §9.6; checkout code doesn't change when it ends~~ **Retired in Phase 2 by D43.** |
| D34 | **Idempotency-Key stored on the order**, unique per `(UserId, IdempotencyKey)`; a repeat returns the original order (202). The unique index settles parallel duplicates | Checkout has no body to compare; the database is the source of truth |
| D35 | **Order status rules live on the `Order` entity**: customer cancels only `Submitted`/`AwaitingPayment` (repeat cancel is a no-op), admin moves only `Confirmed → Shipped → Delivered`; invalid changes → 409; xmin concurrency token | One place for the rules; final rules from day one, unit-tested |
| D36 | **Gateway validates JWTs too** (same `AddJwtAuthentication()`): requires a token on `/api/users`, `/api/cart`, `/api/orders`, `/api/payments` (except the Stripe webhook, D54); rejects any invalid token with 401 even on public routes, except `/api/auth/*` (clients refresh with a stale token). Services keep validating; admin checks stay in services | Bad tokens stop at the edge; defense in depth |
| D37 | **Public URLs = `/api` + the service's own path** (`/api/auth/login`, `/api/products`, `/api/cart`, `/api/orders`); the gateway strips `/api`, routes only listed prefixes (so `/internal/**` and `/.well-known/**` are unreachable), and rewrites `Location` headers to `/api/...` | Clean URLs; internal addresses never leak |
| D38 | **Rate limits** with ASP.NET Core's built-in fixed-window limiter, in memory per gateway instance: `/api/auth/*` 10/min per client IP (the real one behind a proxy, D76), checkout 5/min per user; 429 + `Retry-After` | No extra infrastructure; per-replica counting is acceptable here |
| D39 | **Migrations (and seeding) run at service startup when `Database:MigrateOnStartup=true`** (Development and Compose set it); EF Core locks the database while migrating | Same code path everywhere; safe with parallel replicas; no extra job/image |
| D40 | **One hand-written multi-stage Dockerfile per service**: restore (cached) → publish in `sdk:10.0` → run on `aspnet:10.0-noble-chiseled` (no shell, non-root uid 1654, port 8080) | Small, locked-down images; each service builds and ships on its own |
| D41 | **Secrets as files** in `/run/secrets` (Compose secrets now, K8s Secret volumes later), read by ASP.NET's key-per-file configuration in ServiceDefaults (`ConnectionStrings__UserDb` → `ConnectionStrings:UserDb`); `deploy/compose/init-secrets.sh` generates them (gitignored) | Not visible in `docker inspect`; multi-line PEM needs no escaping; same mechanism in K8s |
| D42 | **One Postgres server, one database + one login per service**, created by an init script; `CONNECT` revoked from `PUBLIC`, so a service can't open another's database. Redis requires a password | Real isolation for database-per-service at modest RAM cost |
| D43 | **Full-state `ProductUpdated`** replaces `ProductPriceChanged`: every product change (name, price, currency) publishes the whole state with its `Version`. Order's `ProductCatalog` projection applies an event only if it is newer; a `ProductDeleted` for an unknown product leaves a tombstone so a late `ProductCreated` can't bring it back | One event type to handle; renames reach the projection; order-independent and idempotent |
| D44 | **Opt-in messaging helper in ServiceDefaults**: `AddMessaging<TBuilder, TDbContext>("service", bus => ...)` sets up RabbitMQ, the EF Core outbox (`UseBusOutbox`, so controllers publish through it too) and inbox on every consumer, retries (3 immediate, then 5 s / 30 s / 2 min delayed redelivery, then `_error`), kebab-case queue names prefixed with the service, and tracing/metrics. Services without messaging don't call it | §9 rules live in one place; each service adds only its consumers |
| D45 | **RabbitMQ delayed-message-exchange plugin** for delayed redelivery and saga timeouts, via the `masstransit/rabbitmq` image (RabbitMQ 4.3 with the plugin and management UI enabled) in Aspire and Compose | No separate scheduler (Quartz/Hangfire) to run |
| D46 | **`[admin] POST /products/republish`** republishes every product's current state (`ProductUpdated`, or `ProductDeleted`) in batches. Under `/products` instead of §6.2's original `/admin/republish-catalog`, so the gateway's existing route covers it (D37). Used to bootstrap a new or rebuilt projection, and to recover events dropped on a fresh install (RabbitMQ drops a message no queue is bound for; Product therefore starts after Order) | Safe to run any time: consumers ignore versions they already have |
| D47 | **Checkout saga state in its own table** (`CheckoutSaga`: OrderId, CurrentState, timeout token) in Order's database. Saga steps change `Order.Status` only through the Order entity's rule methods (D35), in the same transaction as the saga row and outgoing messages | Customers see one status; the D35 rules stay in charge; MassTransit types stay out of the domain class |
| D48 | **The saga is the only writer of order status during checkout.** `POST /orders/{id}/cancel` checks the rules (409 if too late), publishes `OrderCancellationRequested` and returns **202**; the order shows `Cancelled` moments later. Repeat cancel → 202, no-op | A cancel can't race a payment timeout or a stock reply |
| D49 | **Cancel while reserving stock** (and before the saga starts) is allowed: the order is cancelled at once; if `StockReserved` arrives afterwards, the saga sends `ReleaseStock` | Stock never leaks; only one release, sent once the reservation is known to exist |
| D50 | **Pessimistic saga concurrency:** the saga row is locked (`SELECT … FOR UPDATE`) while a message is handled | Two messages for one order run one after the other; no optimistic-conflict retries |
| D51 | **Stock commands are sent to queue `product-stock`** (address in `src/Contracts`); Product **publishes** the replies, which only the saga subscribes to. Reservations live in Product's `StockReservations` table keyed by OrderId (items as jsonb), failed attempts included, so a repeated command gets the same reply | Commands have one known receiver; replies need no reply-address plumbing; idempotent by OrderId |
| D52 | **Until the Payment service exists (2c), `AwaitingPayment` only ends by timeout or cancel.** `Checkout:PaymentTimeout` configures the timeout (default 15 min), scheduled with the delayed-exchange plugin (D45) | Saga, stock and compensation are complete and testable before Stripe is added |
| D53 | **Fake payment gateway when no Stripe key is configured.** Payment talks to Stripe through `IPaymentGateway`; without `Stripe:SecretKey` it uses an in-process fake, and `POST /payments/order/{orderId}/simulate {"outcome":"succeeded"\|"failed"}` (owner only, 404 with real Stripe) stands in for the card step and the webhook. Only `sk_test_` keys are accepted | Anyone can run the full checkout without a Stripe account; the saga and Payment's rules are the same either way |
| D54 | **Stripe webhooks arrive through the gateway** at the anonymous route `POST /api/payments/webhook` (signature-checked by Payment). Locally, the `stripe/stripe-cli` container (`stripe listen --events payment_intent.succeeded,payment_intent.payment_failed`) forwards them: in Aspire when Stripe parameters are set, in Compose with `--profile stripe` | Same path Stripe would use in production; nothing extra to run by hand |
| D55 | **ClearCart is made idempotent in Redis**: it carries the OrderId, and the Lua script that subtracts the quantities also sets a `cart-cleared:{orderId}` marker (7-day TTL); a repeat finds the marker and does nothing. Cart uses `AddMessaging` without an outbox/inbox | Cart has no relational database for MassTransit's inbox; subtracting twice would remove items added during payment |
| D56 | **A declined payment can't turn into a lost one.** On `PaymentFailed` the saga also sends `CancelPayment` (Stripe would let the card be retried on the same PaymentIntent), and Payment still reports a success that arrives after a failure, so the saga refunds it (late `PaymentSucceeded` in `Cancelled` → `RefundPayment`). Commands go to queue `payment-commands`, ClearCart to `cart-commands` | Money taken for a cancelled order is always given back |
| D57 | **User events carry a contact `Version`** (`AppUser.ContactVersion`, +1 when name, email or phone changes; existing users start at 1). `UserContactChanged` carries the full state including Name (like D43). Registration, the admin seed and profile updates publish through the outbox in the same transaction as the change; an unchanged profile update publishes nothing. `[admin] POST /users/republish` sends `UserContactChanged` for every user (like D46). User waits for Notification at startup (like Product → Order) | Notification's projection can ignore stale events (§9.4); users from before Phase 2d can be backfilled; the projection can be rebuilt any time |
| D58 | **SMS goes to the log in Phase 2.** `ISmsSender` stays; the dev sender writes the text to the log when the contact has a phone. Twilio comes later, without touching the consumers | No account or secret needed; nothing receives SMS locally anyway |
| D59 | **Order emails have a plain-text and a simple HTML part**, built in C# (no template library); everything from outside is HTML-encoded. Sent over SMTP with MailKit (MIT); Mailpit (`axllent/mailpit`) in Aspire and Compose. `NotificationLog` has one row per (Kind, OrderId): checked before sending, added after; the email is sent before the commit, so delivery is at-least-once (a rare duplicate rather than a lost email) | Readable in Mailpit without a dependency; sending can't be part of a database transaction, and a lost email is worse than a duplicate |
| D60 | **Telemetry pipeline (Phase 3):** every service sends OTLP to one **OpenTelemetry Collector**, which forwards traces to **Tempo**, metrics to Prometheus (its OTLP receiver) and logs to Loki (its OTLP endpoint); Grafana (login required, §10) has all three as linked data sources. Tempo instead of Jaeger (D11 allows either). **OrderId/UserId**: order messages implement `IOrderMessage` (Contracts, excluded from the RabbitMQ topology); a consume filter adds `OrderId` to log lines and the span (`order.id`) and writes one "Handled {MessageType}" line per message; HTTP middleware adds `UserId` (`user.id`, from the token) and `OrderId` from an `{orderId}` route value, also to the request summary line | One address for the services; everything in one UI with logs↔traces links; a checkout is found by `{ span.order.id = "..." }` in Tempo and `\| OrderId = "..."` in Loki |
| D61 | **The payment outcome links to the checkout trace.** Payment stores the trace context of the CreatePayment handling with the payment; the webhook/simulate request adds an OpenTelemetry span link to it. A checkout is two traces: the checkout request (gateway → Order → Cart → saga → Product → Payment) and the payment outcome (→ Payment → saga → Product, Cart → Notification), joined by the link | The outcome comes minutes later from Stripe: a link says "caused by" without a trace that lasts minutes |
| D62 | **Dashboards and checkout metrics (Phase 3b):** three Grafana dashboards provisioned from JSON files in the repo (folder ShopScale, read-only in the UI): **Services** (rate, 5xx share, p95 per service and route, memory), **Messaging** (queue depth, `_error` queues, queues without a consumer, handled/failed messages per type) and **Checkout**. Order's meter `ShopScale.Order` has counters `shopscale.checkout.started/confirmed/cancelled{reason}/refunds` and a gauge `shopscale.checkout.sagas{state}` that a background service fills from a `GROUP BY CurrentState` query every 15 s (index on `CurrentState`). Cancel reasons are mapped to four fixed labels (out_of_stock, payment_timeout, payment_failed, customer); every counter series is reported at 0 at start-up so `increase()` doesn't miss the first one. Prometheus scrapes RabbitMQ's built-in `rabbitmq_prometheus` endpoint for queue depth and consumers | The gauge counts saga rows, so it is right after restarts and with several Order instances; counters show the flow over time. Caveat: a counter increments inside the saga step, so a step that fails and is retried can count twice: fine for dashboards, not for accounting. RabbitMQ already knows queue depth: no code needed |
| D63 | **CI (Phase 4a):** one GitHub Actions workflow (`.github/workflows/ci.yml`). A first job finds the services whose folders changed (`dorny/paths-filter`; a change to Contracts, ServiceDefaults, TestSupport, SDK settings or the workflow counts for all); a matrix job per changed service runs its own test project (Testcontainers on the runner's Docker) and builds its image. Pull requests build only; a push to `main` pushes `ghcr.io/<owner>/shopscale-<service>` tagged with the full commit SHA and `latest`. A fixed-name "CI result" job sums up the matrix for branch protection. Manual runs build everything | "Per service" (D12) without seven copies of the same file; untouched services aren't rebuilt; no images from unmerged branches; deployments pin the SHA, so a rollback is the previous SHA |
| D64 | **Kubernetes manifests (Phase 4b):** plain YAML with **Kustomize** in `deploy/k8s/`: `base/` (namespace, shared settings, Postgres/Redis/RabbitMQ as single-instance **StatefulSets** with the Compose images and a volume each, one Deployment + Service per .NET service) and `overlays/local/` (Mailpit, Traefik ingress on `localhost:8088`, image tag `latest`). Local cluster: **k3d** (k3s in Docker). Images are pulled from private GHCR with a pull secret made from a read:packages token. Secrets are not in the manifests: `up.sh` creates them from the Compose secret files (same host names) and mounts them at `/run/secrets` (D41), so no code changed. Like Compose's `depends_on`, a busybox init container waits for each service's dependencies (Product for Order, User for Notification: D46/D57). Pods don't mount a service-account token (they don't use the Kubernetes API, and its mount would collide with `/run/secrets`); .NET containers run as non-root with no capabilities | Kustomize is built into kubectl and has no template language: what you read is what's deployed; k3d is the same k3s as the planned server; StatefulSets keep the infrastructure explainable (operators later if needed); GHCR pulls test the same path the server uses |
| D65 | **Observability in Kubernetes (Phase 4c):** the D60 stack as own manifests in `deploy/k8s/base/observability/`: the collector as a Deployment; Prometheus, Loki, Tempo and Grafana as single-instance StatefulSets with a volume each; same images, settings and retention as Compose. **One copy of every config file:** small kustomizations next to the Compose files (`deploy/compose/observability`, `deploy/compose/postgres`) turn them into ConfigMaps, and the base lists those folders as resources (Kustomize may include other kustomizations, but not loose files outside its folder). Each pod sends its name as `service.instance.id` (downward API), which becomes Prometheus' `instance` label; dashboard queries on the saga gauge use `max` because every Order pod reports the same database counts. Grafana at `grafana.localhost:8088` in the local overlay, login required. Kubernetes' own metrics (pod CPU, replicas) come with the autoscaling step | Parity with Compose at the lowest RAM; nothing to keep in sync between two copies; config changes restart the pods that use them (content hash in the ConfigMap name); several pods of a service no longer overwrite each other's metrics |
| D66 | **Autoscaling (Phase 4d):** a HorizontalPodAutoscaler each for **Product** and the **Gateway** (the browse path: all traffic passes the gateway, catalog reads are the heaviest unthrottled requests), 1–4 pods, target **70% of the CPU request** (raised to 100m for these two; no CPU limit, so pods aren't throttled instead of scaled), scale-down after 2 minutes. Their Deployments have no `replicas` field, so `kubectl apply` doesn't reset the HPA's count. CPU comes from metrics-server (built into k3s). **kube-state-metrics** (read-only Role in the namespace, no cluster-wide access) reports pods and autoscaler state to Prometheus through a Kubernetes-only scrape file (`scrape_config_files` in the shared config); CPU per pod comes from .NET's runtime metrics, so Prometheus needs no access to the nodes. A Kubernetes-only **Autoscaling** dashboard. Load test: **k6** script `tests/load/browse.js` (anonymous browsing), run with Docker on the host through the ingress | CPU needs no extra components (KEDA or a metrics adapter would); least privilege for the one pod that talks to the Kubernetes API; k6 is a widely used, scriptable tool that fits the Grafana stack. Measured: 60 visitors (≈105 req/s) took Product from 1 to 4 pods and the gateway to 3 within a minute, 0 errors, p95 4 ms; both back to 1 pod about 2 minutes after the load ended |
| D67 | **Storefront serving (Phase 4e):** a client-side **SPA** (no server-side rendering), built to static files and served by **nginx** (`nginxinc/nginx-unprivileged`: uid 101, port 8080; read-only root filesystem in Kubernetes, with empty volumes for its generated config and `/tmp`). Pages and API share **one origin**, so the browser needs no CORS: in Kubernetes the ingress sends `/api` to the gateway and every other path to `web`; in Compose nginx itself forwards `/api` to the gateway (http://localhost:8081). Unknown paths serve `index.html` so Angular's router handles deep links; hashed JS/CSS files are cached for a year, `index.html` never. `ng serve` proxies `/api` to a running gateway (`API_URL`, default Compose's 8080). CI tests and builds `web/` like a service, image `shopscale-web` | SEO doesn't matter for a demo, and SSR would add a Node server and hydration; one origin removes CORS and lets the refresh cookie be `SameSite=Strict` (D70) |
| D68 | **Storefront UI and state:** **Angular Material** (Material 3 theme) for components; state in **signals** held by small injectable services, reads through `httpResource` (stable since Angular 22); no store library (NgRx). Catalog filters live in the URL query (`?category=&search=&page=`), bound to the page's inputs by the router. Unit tests with **Vitest** (jsdom) and Angular's `HttpTestingController` | Material gives a decent look with little CSS and is common in Angular shops; signals are Angular's built-in reactivity and enough for a handful of pages |
| D69 | **Storefront runtime config:** the app loads `/config.json` before it starts (`provideAppInitializer`). In the container nginx answers that path from environment variables (envsubst at startup), so **one image** serves every environment, like the .NET services' environment variables. `ng serve` uses `web/public/config.json` | Build-time `environment.ts` would bake values such as the Stripe publishable key into the image |
| D70 | **Browser tokens:** the access token lives **only in memory**. The refresh token travels as an **HttpOnly, Secure, `SameSite=Strict` cookie** (`shopscale_refresh`, `Path=/api/auth`), **opt-in per request**: a client that sends `X-Refresh-Token-Transport: cookie` on login, refresh and logout gets the cookie set (and deleted on logout or a failed refresh), the token is left out of the JSON body, and refresh/logout read it from the cookie. Without the header nothing changes (token in the body), so tests, `.http` files and the smoke test keep working, and the cookie is ignored. A reload calls `/auth/refresh` to get a new access token. Rotation and reuse detection stay as in D17 | Page JavaScript can never read the refresh token, so an XSS bug can't steal it; leaving it out of the body matters, or a script could read it from the refresh response. The header requirement also blocks cross-site request forgery (another site can't add a custom header without CORS permission, which the gateway never grants), on top of `SameSite=Strict` on one origin (D67). Browsers treat `localhost` as secure, so `Secure` works on http://localhost |
| D72 | **Storefront sessions and cart:** an HTTP **interceptor** adds the access token to `/api` calls (not `/api/auth`); on a 401 it refreshes once and retries, and a failed refresh logs out. Callers share one refresh in flight, and a **Web Lock** (`navigator.locks`) serialises refreshes across tabs, since two refreshes with the same single-use token look like theft (D17). A non-secret `localStorage` flag ("this browser has a session") decides whether to try a refresh at startup, so first-time visitors cause no 401. **Login required** for the cart (Cart stays per user): a route **guard** and "Add to cart" send visitors to `/login?returnUrl=…` (paths inside the app only). Forms use **Reactive Forms**; the server's validation messages (Identity's password rules, duplicate email) are shown as sent. The cart page joins Cart's `{ productId, qty }` with one `GET /products?ids=` (D30); totals per currency | Refresh-on-401 works whatever the token lifetime and after a laptop sleeps; a guest cart merged at login would add merge rules for little demo value; Reactive Forms are what most Angular codebases use |
| D73 | **Stripe in the local cluster:** `up.sh` creates a **`stripe-cli` Deployment** (overlays/local/stripe-cli.yaml, not part of the kustomization) only when `deploy/compose/secrets/stripe_secret_key` is set, and deletes it otherwise. It runs `stripe listen` and forwards payment events to the gateway's public webhook route, like Compose's `stripe` profile (D54); one replica, as user `nobody` with a read-only filesystem, the key from a Secret. The storefront's **publishable key** lives next to the other Stripe keys in `deploy/compose/secrets/stripe_publishable_key` (created empty by `init-secrets.sh`); Compose mounts it as a secret, the cluster as Secret `web-secrets` (optional), and a startup script in the nginx image puts a well-formed `pk_…` key into `/config.json` (D69) | Card payments work end to end in Kubernetes, not only in Compose; one place for all Stripe keys |
| D74 | **Checkout and order pages:** the cart's Checkout sends `POST /api/orders/checkout` with a new `Idempotency-Key` per attempt, kept after a network or server error (a retry can't create a second order, D34) and dropped after a definite 4xx. The order page **polls `GET /api/orders/{id}` every 2 seconds** until the order is final (paused while the tab is hidden) and shows the saga's steps. While AwaitingPayment it polls `GET /api/payments/order/{id}` until it exists and lets the payment's **`provider`** pick the UI: Stripe's Payment Element (D71, confirmed with `redirect: 'if_required'`) or the fake gateway's succeed/fail buttons (D53). Customers can cancel until payment succeeds; a declined card cancels the order (D56) and leaves the cart as it was. "My orders" lists orders newest first | Polling needs no backend change and the APIs were built for it (§6.5); server push (SSE/SignalR) would need streaming through the gateway and ingress and fan-out across Order pods |
| D75 | **README diagrams in Mermaid:** an architecture overview (services, their datastores, HTTP vs RabbitMQ traffic, Stripe, SMTP) and a sequence diagram of one paid checkout, written as ```` ```mermaid ```` blocks that GitHub draws; the failure paths are listed under the sequence diagram, with a link to §7 | Text next to the code: changes show up in diffs and need no drawing tool; GitHub renders it without image files |
| D76 | **Real client IP at the gateway:** ASP.NET Core's **forwarded headers middleware** runs first in the gateway and takes the client IP from `X-Forwarded-For`, using **only the right-most entry** (`ForwardLimit = 1`, the one our proxy appended), and **only when the connection comes from a known network**: `ForwardedHeaders:KnownNetworks` in appsettings, the private ranges `10/8`, `172.16/12`, `192.168/16` and loopback. Rate limits (D38) and request logs then see the real client. Covers Traefik → gateway (Kubernetes) and nginx → gateway (Compose storefront) | Proxy pods and containers get new IPs on every restart, so listing exact proxy IPs doesn't work; trusting any sender would let anyone who reaches the gateway directly choose their own rate limit bucket with a made-up header. Limit: a caller on a private network that reaches the gateway directly (Compose publishes port 8080 on the host) can still fake the header; in Kubernetes the gateway is only reachable through the ingress |
| D77 | **Hosting and deploys: local k3d, GitOps with Argo CD.** ShopScale runs on the local k3d cluster (D64), with a recorded demo instead of a public server. **Argo CD** (pinned release; Dex, notifications and ApplicationSets scaled to 0; UI at `argocd.localhost:8088`) runs in the cluster and keeps namespace `shopscale` in step with `deploy/k8s/overlays/local` on `main`: it checks git every 60 s, prunes what was removed from git and puts back changes made by hand (self-heal), with server-side apply. It reads the private repo with a **read-only deploy key** that `up.sh` generates (gitignored). After a green build of `main`, a CI job **writes the new images' commit SHA into the overlay's `images:` list and commits it** with the workflow's token (no new run is started), skipping a service whose tag is already a newer commit; Argo CD rolls the change out. `up.sh` still creates the cluster and the secrets (and stripe-cli, D73), then installs Argo CD and lets it deploy | No server cost or upkeep. GitHub can't reach a laptop, so the cluster pulls from git instead of CI pushing to the cluster; every deploy is a commit, so the history shows what ran when and a revert rolls back. SHA tags instead of `latest` mean a pod restart can't silently change versions. Argo CD's UI shows the sync in a demo; it uses about 200 MB. Manifest changes reach the cluster only once merged to `main` |
| D71 | **Card form:** Stripe's official **`@stripe/stripe-js`** loader and the **Payment Element**, mounted in one component, confirm the PaymentIntent with the `clientSecret` from `GET /api/payments/order/{orderId}`; the publishable key comes from `config.json` (D69). With no key (fake gateway, D53) the page shows "succeed"/"fail" buttons that call the simulate endpoint. Built in the storefront's third step | No community wrapper (ngx-stripe) whose versions must follow Angular's; the flow stays visible |

---

## 3. Tech Stack

| Concern | Technology |
|---|---|
| Runtime | .NET 10, ASP.NET Core (controllers) |
| Data access | EF Core + Npgsql; StackExchange.Redis |
| Messaging | RabbitMQ + MassTransit 8.x (saga state machines, EF Core outbox) |
| Gateway | YARP |
| Auth | ASP.NET Core Identity (User service), JWT (RS256) |
| Payments | Stripe.net (test mode) |
| Notifications | SendGrid (email), Twilio (SMS); Mailpit for local email |
| Observability | OpenTelemetry .NET (+ Collector), Serilog, Prometheus, Grafana, Loki, Tempo (D60) |
| Testing | xUnit, `WebApplicationFactory`, Testcontainers for .NET, MassTransit test harness |
| Local dev | .NET Aspire AppHost; Docker Compose |
| CI/CD | GitHub Actions, GHCR |
| Deployment | k3s (target environment: see §14) |
| Frontend | Angular 22, Angular Material, nginx (D14, D67, D68) |

---

## 4. Repository Structure (monorepo)

```
/
├── DESIGN.md
├── CLAUDE.md
├── ShopScale.slnx               # .NET 10 XML solution format
├── src/
│   ├── AppHost/                 # .NET Aspire orchestration (dev only)
│   ├── ServiceDefaults/         # shared OTel, health checks, Serilog setup
│   ├── Contracts/               # message contracts ONLY (records, no logic)
│   ├── Gateway/                 # YARP
│   └── Services/
│       ├── User/
│       ├── Product/
│       ├── Cart/
│       ├── Order/
│       ├── Payment/
│       └── Notification/
├── tests/                       # one test project per service
├── web/                         # Angular storefront (D14, D67)
├── deploy/
│   ├── compose/                 # docker-compose.yml (+ infra: postgres, redis, rabbitmq, observability)
│   └── k8s/                     # Kustomize: base/ + overlays/local/ (k3d), D64
└── .github/workflows/
```

**Rule:** the `Contracts` project is the *only* shared code between services (plus `ServiceDefaults` for cross-cutting setup). No shared domain models, no shared database code.

Internal layout of each service: one project with folders (D15).

---

## 5. Cross-Cutting Conventions

- **Routing:** clients call the gateway at `/api/` + the service's own path, e.g. `/api/products`, `/api/orders/checkout` (D37). Services never call each other through the gateway.
- **IDs:** GUIDs.
- **Money:** `long AmountCents` + `string Currency` (ISO 4217).
- **Auth:** JWT signed with RS256 by User service. User exposes a JWKS endpoint; Gateway and services validate tokens with the public key. Claims: `sub` (UserId), `email`, `role` (`customer` | `admin`).
- **Idempotency:** `POST /orders/checkout` requires an `Idempotency-Key` header. All message consumers must be idempotent (see §9).
- **Errors:** RFC 7807 `ProblemDetails` responses.
- **Health:** every service exposes `/health/live` and `/health/ready`.
- **Config/secrets:** environment variables / user-secrets in dev; K8s Secrets in prod. Never commit secrets.

---

## 6. Services

### 6.1 User Service — Postgres
**Owns:** users, credentials, roles, contact info.
```
POST /auth/register          POST /auth/login → { accessToken, refreshToken }
POST /auth/refresh           POST /auth/logout
# with header X-Refresh-Token-Transport: cookie, the refresh token is an HttpOnly cookie instead (D70)
GET  /users/me               PUT  /users/me
POST /users/republish        # admin: republish every user's contact (D57)
GET  /.well-known/jwks.json        GET /.well-known/openid-configuration
```
**Publishes:** `UserRegistered`, `UserContactChanged` (with `Version`, D57); `UserDeleted` once accounts can be deleted (§14)
**Consumes:** —

### 6.2 Product Service — Postgres
**Owns:** products, categories, inventory (`Available`, `Reserved` per product), stock reservations (keyed by OrderId).
```
GET  /products?category=&search=&ids=&page=&pageSize=     GET /products/{id}
GET  /categories                           [admin] POST /categories   DELETE /categories/{id}
[admin] POST /products   PUT /products/{id}   DELETE /products/{id}
[admin] PUT  /products/{id}/stock
[admin] POST /products/republish           # republishes all products (projection bootstrap, D46)
```
**Publishes:** `ProductCreated`, `ProductUpdated` (full state, D43), `ProductDeleted` (each with a monotonically increasing `Version`)
**Consumes (commands):** `ReserveStock`, `ReleaseStock`, `CommitStock`
**Stock rules:**
- `ReserveStock`: all-or-nothing. If every item is available → `Available -= qty`, `Reserved += qty`, save reservation, reply `StockReserved`; else reply `StockReservationFailed` with failing items. Duplicate for same OrderId → re-send the original reply, no change.
- `ReleaseStock`: reverse an uncommitted reservation; no-op if none.
- `CommitStock`: `Reserved -= qty`, mark reservation committed; no-op if already committed.

### 6.3 Cart Service — Redis
**Owns:** carts. Key `cart:{userId}` (hash of `productId → qty`), sliding TTL (e.g. 30 days).
```
GET    /cart                     POST   /cart/items { productId, qty }
PATCH  /cart/items/{productId}   DELETE /cart/items/{productId}
DELETE /cart
GET    /internal/cart/{userId}   # internal, used by Order at checkout (not routed by gateway)
```
**Consumes (commands):** `ClearCart` — subtracts the given quantities; removes an item when qty ≤ 0 (D8); once per OrderId (D55).
Responses contain only `{ productId, qty }`; names and prices come from `GET /products?ids=` (D30). Limits and atomic updates: D31. Internal endpoint protection: D32.

### 6.4 Order Service — Postgres
**Owns:** orders, order lines (with price snapshot), checkout saga state, **product price projection**.
```
POST /orders/checkout   (Idempotency-Key header) → 202 { orderId, status: "Submitted" }
GET  /orders            GET /orders/{id}
POST /orders/{id}/cancel          # 202; only allowed before payment succeeds; the saga cancels it (D48)
[admin] PATCH /orders/{id}/status # Shipped, Delivered
```
**Checkout:** fetch cart from Cart service (internal endpoint), price each line from the local `ProductCatalog` projection (reject unknown/deleted products), snapshot lines into the order, start the saga.
Until the saga exists (Phase 2b) the order stays `Submitted`. Errors: empty cart, unavailable products or mixed currencies → 422; Cart unreachable → 503. Checkout doesn't need Product to be up. Idempotency: D34. Status rules: D35.
**Projection table `ProductCatalog`:** `ProductId, Name, PriceCents, Currency, Version, IsDeleted`. Apply an event only if `event.Version > stored.Version`; a delete for an unknown product is stored as a tombstone (D43).
**Publishes:** `OrderConfirmed`, `OrderCancelled`, `OrderShipped`
**Consumes:** `ProductCreated`, `ProductUpdated`, `ProductDeleted`, saga replies (§7)

### 6.5 Payment Service — Postgres
**Owns:** payment records (`OrderId, PaymentIntentId, ClientSecret, Status`), processed Stripe event IDs.
```
GET  /payments/order/{orderId}   → { clientSecret, status }   # owner only; 404 until created; frontend polls
POST /payments/webhook           # Stripe only: signature-verified, no JWT, deduplicated by Stripe event id
POST /payments/order/{orderId}/simulate   # fake gateway only (no Stripe key, D53): "succeeded" | "failed"
```
**Consumes (commands):** `CreatePayment` (create Stripe PaymentIntent, Stripe idempotency key = OrderId), `CancelPayment` (cancel PaymentIntent), `RefundPayment`
**Publishes (replies):** `PaymentSucceeded`, `PaymentFailed`

### 6.6 Notification Service — Postgres
**Owns:** `UserContacts` projection, `NotificationLog` (for idempotency).
**No public API.**
**Consumes:** `UserRegistered`, `UserContactChanged`, `UserDeleted` (maintain projection; newest `Version` wins, a delete erases the details); `OrderConfirmed`, `OrderCancelled` (send email, plus SMS if a phone is known); `OrderShipped` once shipping exists.
**Missing contact:** if an order event arrives before the user's contact row exists, throw → MassTransit delayed redelivery (5s, 30s, 2min) → error queue. A deleted user gets nothing.
**Senders:** behind interfaces (`IEmailSender`, `ISmsSender`); SMTP (MailKit) → Mailpit in dev, SMS to the log (D58); SendGrid/Twilio in prod. Emails: D59.

### 6.7 Gateway — YARP
Routes `/api/{auth,users,products,categories,cart,orders,payments}/**` to services (D37; `POST /api/payments/webhook` needs no token, D54); validates JWT (D36); rate-limits auth endpoints and checkout (D38); does not route `/internal/**`; propagates trace context.

---

## 7. Checkout Saga (Order Service, MassTransit state machine)

**Correlation ID:** `OrderId`. Saga state persisted in Order's Postgres via EF Core (table `CheckoutSaga`, D47; row-locked, D50). The saga is started by an internal `OrderSubmitted` message that checkout publishes through the outbox, together with the new order. Each state ignores late or repeated messages it doesn't act on.

**States:** `Submitted → ReservingStock → AwaitingPayment → Confirmed`, and `Cancelled` (final). `Confirmed` and `Cancelled` are final.

| From | Trigger | Actions | To |
|---|---|---|---|
| (start) | checkout accepted | send `ReserveStock` | ReservingStock |
| ReservingStock | `StockReserved` | send `CreatePayment`; schedule `PaymentTimeout` (15 min) | AwaitingPayment |
| ReservingStock | `StockReservationFailed` | publish `OrderCancelled` (reason: out of stock) | Cancelled |
| AwaitingPayment | `PaymentSucceeded` | unschedule timeout; send `CommitStock`; send `ClearCart` (ordered items); publish `OrderConfirmed` | Confirmed |
| AwaitingPayment | `PaymentFailed` | unschedule timeout; send `CancelPayment` (D56); send `ReleaseStock`; publish `OrderCancelled` | Cancelled |
| AwaitingPayment | `PaymentTimeout` | send `CancelPayment`; send `ReleaseStock`; publish `OrderCancelled` | Cancelled |
| AwaitingPayment | user cancel | same as timeout | Cancelled |
| (start) / ReservingStock | user cancel | cancel now; release later if needed (D49) | Cancelled |
| Cancelled | `StockReserved` (late or repeated) | send `ReleaseStock` | Cancelled |
| Cancelled | `PaymentSucceeded` (late) | send `RefundPayment` | Cancelled |

**Frontend flow:** checkout → poll `GET /payments/order/{id}` for `clientSecret` → confirm card with Stripe.js → poll `GET /orders/{id}` until `Confirmed` or `Cancelled`. Show the order's snapshotted total before the card step.

---

## 8. Message Contracts (`src/Contracts`)

All messages are C# `record`s. Every message includes `MessageId` metadata via MassTransit. Field names below are required.

**Commands**
| Message | Sent by → to | Fields |
|---|---|---|
| `ReserveStock` | Order → Product | OrderId, Items[ProductId, Qty] |
| `ReleaseStock` | Order → Product | OrderId |
| `CommitStock` | Order → Product | OrderId |
| `CreatePayment` | Order → Payment | OrderId, UserId, AmountCents, Currency |
| `CancelPayment` | Order → Payment | OrderId |
| `RefundPayment` | Order → Payment | OrderId |
| `ClearCart` | Order → Cart | OrderId, UserId, Items[ProductId, Qty] (OrderId: D55) |

**Replies**
| Message | From | Fields |
|---|---|---|
| `StockReserved` | Product | OrderId |
| `StockReservationFailed` | Product | OrderId, Reason, FailedItems[ProductId, Requested, Available] |
| `PaymentSucceeded` | Payment | OrderId, PaymentId |
| `PaymentFailed` | Payment | OrderId, Reason |

**Events**
| Message | Publisher | Fields |
|---|---|---|
| `UserRegistered` | User | UserId, Email, Phone?, Name, Version (D57) |
| `UserContactChanged` | User | UserId, Email, Phone?, Name, Version (full state, D57) |
| `UserDeleted` | User | UserId, Version |
| `ProductCreated` | Product | ProductId, Name, PriceCents, Currency, Version |
| `ProductUpdated` | Product | ProductId, Name, PriceCents, Currency, Version (full state, D43) |
| `ProductDeleted` | Product | ProductId, Version |
| `OrderConfirmed` | Order | OrderId, UserId, TotalCents, Currency, Items[ProductId, Name, Qty, UnitPriceCents] |
| `OrderCancelled` | Order | OrderId, UserId, Reason |
| `OrderShipped` | Order | OrderId, UserId |

**Contract rule:** only additive changes (new optional fields). Breaking changes require a new message type.

---

## 9. Reliability Rules

1. **Transactional outbox** (MassTransit EF Core outbox) in every Postgres-backed service that publishes or sends: DB changes and outgoing messages commit atomically. Inbox/deduplication enabled for consumers.
2. **Idempotent consumers:** delivery is at-least-once. Every consumer must produce the same result when a message is delivered twice (keyed by OrderId, UserId+Version, Stripe event id, or MessageId).
3. **Retries:** immediate retries for transient errors, then delayed redelivery, then the `_error` queue. No infinite retries.
4. **Versioned projections:** ignore events whose `Version` is ≤ the stored version.
5. **Timeouts:** every saga wait state that depends on an external actor has a scheduled timeout.
6. **No synchronous call chains:** the only service-to-service HTTP call is Order → Cart at checkout.

---

## 10. Security

- Passwords hashed via ASP.NET Core Identity; short-lived access tokens (~15 min) + rotating refresh tokens.
- Admin endpoints require `role=admin`.
- Stripe webhook verified with the signing secret.
- Rate limiting at the gateway on `/auth/*` and `/orders/checkout`.
- Grafana, RabbitMQ management UI, and Aspire dashboard are never publicly exposed without authentication.

---

## 11. Observability

- `ServiceDefaults` wires up OpenTelemetry (traces, metrics) and Serilog (JSON logs) for every service.
- Trace context propagates through HTTP **and** RabbitMQ, so the checkout request appears as a single trace across services; the later payment outcome is a second trace linked to it (D61).
- Every log line includes `TraceId` and, where relevant, `OrderId`/`UserId` (D60). Spans carry `order.id`/`user.id`.
- Compose and Kubernetes: services → OpenTelemetry Collector → Tempo / Prometheus / Loki → Grafana (D60, D65), from the same config files. Aspire keeps its own dashboard for development.
- Dashboards (D62, Compose and Kubernetes, Grafana folder ShopScale): **Services** (request rate, 5xx share, p95 latency per service and route, memory), **Messaging** (queue depth, `_error` queues, queues without a consumer, handled/failed messages), **Checkout** (sagas by state, checkouts per minute, cancellations by reason, refunds). Edit the JSON in `deploy/compose/observability/grafana/dashboards/`, not in the UI.

---

## 12. Testing Strategy

- **Unit:** domain logic (stock rules, price projection versioning, cart subtraction).
- **Integration:** each service against real Postgres/Redis/RabbitMQ via Testcontainers; API tests via `WebApplicationFactory`.
- **Saga:** MassTransit test harness covering every row of the table in §7, including duplicate and late messages.
- **End-to-end (later):** a scripted checkout against the Compose environment using Stripe test cards.
- **Storefront:** Vitest unit tests for pages, pipes and services, with Angular's `HttpTestingController` answering the HTTP calls (D68); in CI when `web/` changes.
- **Load:** k6 script `tests/load/browse.js` (anonymous catalog browsing) to demonstrate autoscaling (D66); run by hand, not in CI.
- CI runs unit and integration tests for changed services on every PR.

---

## 13. Phases

Each phase ends with something runnable and demoable. **Plan and implement one phase at a time.**

### Phase 1 — Core (sync only)
Solution skeleton, ServiceDefaults, Aspire AppHost, Docker Compose with Postgres/Redis, Gateway, User (register/login/JWT/JWKS), Product (catalog CRUD + stock, no messaging yet), Cart, Order (order creation without saga, status `Submitted`).
**Start with the User service alone** as a plain ASP.NET Core API to learn C#/.NET basics before anything distributed.
**Done when:** a user can register, log in, browse products, build a cart, and create an order through the gateway, all running via `docker compose up`.

### Phase 2 — Async & Saga
RabbitMQ + MassTransit (with outbox) in all services; Contracts project; product price projection in Order; checkout saga; Payment service with Stripe test mode + webhook; Notification service with contact projection and Mailpit.
**Done when:** a full checkout with a Stripe test card results in a confirmed order, committed stock, a partially cleared cart, and an email in Mailpit — and a declined card or timeout correctly releases stock and cancels the order.

### Phase 3 — Observability
Prometheus, Grafana, Loki, Tempo in Compose (D60); dashboards; end-to-end tracing across HTTP and messaging.
3a: telemetry pipeline, OrderId/UserId on logs and spans, payment-outcome link (D61). 3b: dashboards and checkout metrics (D62). **Done.**
**Done when:** one checkout is visible as a single trace across all involved services, and logs are searchable by OrderId in Grafana.

### Phase 4 — CI/CD & Production
GitHub Actions per service (path filters, tests, image build, push to GHCR); K8s manifests; deploy to k3s; HorizontalPodAutoscaler on at least one service; minimal Angular storefront (D14); README with architecture diagram and demo video.
4a: CI: tests and images per changed service, pushed to GHCR from `main` (D63). 4b: Kubernetes manifests (Kustomize), running on a local k3d cluster (D64). 4c: the observability stack and dashboards in the cluster (D65). 4d: autoscaling of Product and the gateway on CPU, with a k6 load test (D66). 4e: the Angular storefront (D67–D71) in three steps: catalog and product pages with the nginx image in Compose, Kubernetes and CI (done); login, register and the cart, with the refresh-token cookie (D70, D72; done); checkout with Stripe, and my orders (D73, D74; done). 4f: README architecture and checkout diagrams in Mermaid (D75; done); the demo video is still open (script in docs/demo.md). 4g: local hosting, deployed by Argo CD from git; CI commits new image tags after each build of `main` (D77).
**Done when:** a push to `main` deploys automatically, and autoscaling can be demonstrated under load.

---

## 14. Open Questions

- **Concurrent checkouts:** should a user be blocked from starting a second checkout while one is pending? Decide in Phase 2.
- **Changing email in `PUT /users/me`:** not supported yet (only name/phone). Needs a uniqueness check and probably re-verification; it would publish `UserContactChanged` like a name/phone change (D57).
- **Deleting an account:** no endpoint yet. `UserDeleted` (with `Version`) is defined and Notification already handles it (erases the contact); User would publish it, and other services' data for that user needs a decision (keep orders, anonymise?).
- **Alerts:** none yet (decided in Phase 3b). Candidates for Phase 4: a message in an `_error` queue, a queue without a consumer, 5xx share above a threshold, sagas stuck in AwaitingPayment; where to send them (email via Mailpit/real SMTP, Slack?) is open.
- **Saga tests and the real repository:** MassTransit's test harness swaps the EF saga repository for an in-memory one, so the saga tests don't exercise the Postgres repository or its locking (D50). A test with the real repository (Testcontainers Postgres) would close the gap.
- **Client IP on a real host:** the gateway now trusts `X-Forwarded-For` from private networks (D76), but in k3s the ServiceLB (klipper-lb) in front of Traefik replaces the client address with its own (SNAT), so Traefik sees one internal IP for everyone. Before a public deployment, set `externalTrafficPolicy: Local` on Traefik's Service (or use a load balancer that sends PROXY protocol) so the real IP reaches Traefik.
- **`OrderShipped`:** no shipping step exists yet; Notification will send a "shipped" email once Order publishes it.
