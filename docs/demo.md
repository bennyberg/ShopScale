# ShopScale demo list

A script for recording the demo video on the local k3d cluster (see "Run on Kubernetes" in the
[README](../README.md)). The target length is about 10 minutes. Anything marked ⏩ takes real time to run (CI, the
load test): start it early and cut or speed it up when you edit.

## Before recording

- [ ] The cluster is up and the Argo CD app is Synced and Healthy (`deploy/k8s/overlays/local/up.sh`).
- [ ] The Stripe keys are set, so the real card form appears and `stripe-cli` is running (see "Payments" in the README).
- [ ] Pull the k6 image ahead of time: `docker pull grafana/k6:2.4.0`.
- [ ] Have a fresh email ready for registering (e.g. `demo1@example.com`).
- [ ] Prepare a tiny visible change on a branch and open its PR, without merging yet. For example, change the
      storefront's toolbar title. Scene 8 uses it.
- [ ] Open these tabs and log in where needed:
  - the GitHub README
  - the shop at http://localhost:8088
  - Mailpit at http://mailpit.localhost:8088
  - Grafana at http://grafana.localhost:8088
  - Argo CD at http://argocd.localhost:8088
  - the GitHub Actions tab
- [ ] Open two terminals. Turn off desktop notifications. Zoom the browser to about 125%.

## Scenes

### 1. What it is (30 s)

Use the README's Architecture diagram: 7 .NET services behind a YARP gateway, each with its own database, talking
over HTTP and RabbitMQ, with an Angular storefront.

- ⏩ **Merge the prepared PR now**, so CI is building while you record scenes 2–7.

### 2. Storefront (1 min)

- Browse the catalog: category chips, search, paging. Open a product page.
- Click "Add to cart" while logged out. It sends you to the login page.

### 3. Account (45 s)

- Register, which logs you in and returns you to the product. Add 2 products to the cart.
- Reload the page: you're still logged in.
- Optional: in DevTools → Application → Cookies, show that `shopscale_refresh` is HttpOnly. Page scripts can't
  read it.

### 4. Happy checkout (1.5 min)

- Cart → Checkout. The order page shows the saga's steps: stock reserved → awaiting payment.
- Pay with card `4242 4242 4242 4242`. The order becomes **Confirmed** within about a second, and the cart is empty.
- Switch to Mailpit: the confirmation email is there.
- Copy the **order id** from the URL (`/orders/<id>`). Scene 6 uses it.

### 5. Failure paths (1 min)

- Add an item and check out. Pay with the declined test card `4000 0000 0000 0002`. The order becomes **Cancelled**
  with the reason shown, the stock is released, and the cart is kept.
- Mailpit shows the cancellation email.
- Optional: start a third order and press **Cancel**. Customers can cancel until the payment succeeds.
- Show "My orders": everything you bought, newest first.

### 6. Observability (1.5 min)

In Grafana:

- Open the **Checkout** dashboard: confirmed and cancelled checkouts, and cancellations by reason.
- Go to Explore → Tempo and search `{ span.order.id = "<order id>" }`. The checkout trace runs gateway → Order →
  Cart → saga → Product → Payment. The payment trace links back to it.
- Click "Logs for this span": the logs for that order from every service.
- Open the **Messaging** dashboard: queue depths, and the `_error` queues at 0.

### 7. Autoscaling (1 min on screen, about 4 min in reality ⏩)

- Terminal 1: `kubectl -n shopscale get hpa --watch`.
- Terminal 2:
  ```bash
  docker run --rm -i --network host -e VUS=60 grafana/k6:2.4.0 run - < tests/load/browse.js
  ```
- Show Grafana's **Autoscaling** dashboard. Product grows to 4 pods and the gateway to 2–3. Finish on k6's
  summary: p95 latency and error rate.

### 8. GitOps deploy (1.5 min; CI takes several minutes ⏩)

- Actions tab: the run from your merge. Tests and images run only for what changed, then "Update image tags".
- Show the bot's commit `Deploy <sha> to the local cluster`.
- Argo CD UI: the app syncs to that commit and the new `web` pod rolls out. Reload the shop: your change is live.
- Optional: revert the deploy commit and show it rolling back.

### 9. Edge protections (30 s, optional)

Send 11 logins in a row and the last one gets 429. Show that a made-up `X-Forwarded-For` doesn't get around the
limit:

```bash
for i in $(seq 11); do curl -s -o /dev/null -w "%{http_code} " -X POST -H "Content-Type: application/json" \
  -d '{}' -H "X-Forwarded-For: 198.51.100.$i" http://localhost:8088/api/auth/login; done
```

### 10. Code glance (1 min, optional)

- [CheckoutStateMachine.cs](../src/Services/Order/Order.Api/Checkout/Saga/CheckoutStateMachine.cs): the saga.
- Mention the transactional outbox and the integration tests with Testcontainers that CI runs.

### 11. Wrap-up (20 s)

Recap the stack: .NET 10, MassTransit, Kubernetes, OpenTelemetry/Grafana, Angular, Stripe, Argo CD. End on the
repo link.

## Things to watch out for

- **The 429 limit:** login, register and refresh share a limit of 10 a minute per IP. Through the ingress, all your
  browser traffic looks like one IP. If you retake scenes 3 and 9 back to back, wait a minute in between.
- **Self-heal undoes hand edits:** Argo CD reverts edits made with `kubectl edit` or `kubectl scale`. Don't use them
  on camera. Autoscaling is fine.
- **Card form taking a while:** the Stripe form can take a second to appear after "Awaiting payment". Wait for it
  before clicking.
