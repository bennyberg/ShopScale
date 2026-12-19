#!/usr/bin/env bash
# Starts ShopScale on a local k3d cluster (D64): creates the cluster if needed, creates the
# secrets, applies the manifests and waits until every service is ready. Safe to run again.
#
# Needs: k3d, kubectl, Docker, and a GitHub token that can read packages (the images are private):
# a classic token with only the read:packages scope, saved to deploy/k8s/overlays/local/secrets/ghcr_token.
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
compose_secrets="$here/../../../compose/secrets"
ghcr_token="$here/secrets/ghcr_token"
ghcr_user="${GHCR_USER:-bennyberg}"
cluster=shopscale
ns=shopscale

if [[ ! -s "$ghcr_token" ]]; then
  echo "Missing $ghcr_token: create a GitHub token (classic) with only the read:packages scope and save it there." >&2
  exit 1
fi

# 1. The cluster. k3d writes its kubeconfig entry and switches kubectl to it (context k3d-shopscale).
if ! k3d cluster list "$cluster" >/dev/null 2>&1; then
  k3d cluster create --config "$here/k3d-cluster.yaml" --wait
fi
kubectl config use-context "k3d-$cluster" >/dev/null

# 2. Secrets. The same generated files as Compose (its init-secrets.sh only adds missing ones); the host
# names in the connection strings (postgres, redis, rabbitmq) are also the Kubernetes Service names.
"$here/../../../compose/init-secrets.sh" >/dev/null
kubectl apply -f "$here/../../base/namespace.yaml" >/dev/null

# secret <name> <key>=<file>...: creates or updates a Secret from files. Server-side apply, so the
# values aren't copied into a "last-applied" annotation; nothing is printed.
secret() {
  local name=$1; shift
  local args=()
  for pair in "$@"; do args+=("--from-file=${pair%%=*}=$compose_secrets/${pair#*=}"); done
  kubectl -n "$ns" create secret generic "$name" "${args[@]}" --dry-run=client -o yaml \
    | kubectl apply --server-side --force-conflicts -f - >/dev/null
}

secret postgres-secrets postgres_password=postgres_password \
  user_db_password=user_db_password product_db_password=product_db_password \
  order_db_password=order_db_password payment_db_password=payment_db_password \
  notification_db_password=notification_db_password
secret redis-secrets redis_password=redis_password
secret rabbitmq-secrets 20-shopscale.conf=rabbitmq_conf
# Service secrets: the key is the configuration key, as the file name is in Compose (D41).
secret user-secrets ConnectionStrings__UserDb=user_db_connection ConnectionStrings__RabbitMq=rabbitmq_connection \
  Jwt__PrivateKeyPem=jwt_private_key Admin__Password=admin_password
secret notification-secrets ConnectionStrings__NotificationDb=notification_db_connection \
  ConnectionStrings__RabbitMq=rabbitmq_connection
secret product-secrets ConnectionStrings__ProductDb=product_db_connection ConnectionStrings__RabbitMq=rabbitmq_connection
secret cart-secrets ConnectionStrings__CartRedis=cart_redis_connection ConnectionStrings__RabbitMq=rabbitmq_connection \
  Internal__ApiKey=internal_api_key
secret order-secrets ConnectionStrings__OrderDb=order_db_connection ConnectionStrings__RabbitMq=rabbitmq_connection \
  Internal__ApiKey=internal_api_key
secret payment-secrets ConnectionStrings__PaymentDb=payment_db_connection ConnectionStrings__RabbitMq=rabbitmq_connection \
  Stripe__SecretKey=stripe_secret_key Stripe__WebhookSecret=stripe_webhook_secret

secret grafana-secrets grafana_admin_password=grafana_admin_password
secret web-secrets stripe_publishable_key=stripe_publishable_key

# Lets the cluster pull the private images from GHCR.
kubectl -n "$ns" create secret docker-registry ghcr-pull --docker-server=ghcr.io \
  --docker-username="$ghcr_user" --docker-password="$(cat "$ghcr_token")" --dry-run=client -o yaml \
  | kubectl apply --server-side --force-conflicts -f - >/dev/null

echo "secrets created"

# 3. Everything else, then wait. First start pulls the images, so it can take a few minutes.
kubectl apply -k "$here"

# With a Stripe key: forward Stripe's webhooks to the gateway, like Compose's stripe profile (D54).
# Not part of the kustomization, because it exists only when the key does.
if [ -s "$compose_secrets/stripe_secret_key" ]; then
  secret stripe-cli-secrets api-key=stripe_secret_key
  kubectl apply -f "$here/stripe-cli.yaml"
else
  kubectl -n "$ns" delete deployment/stripe-cli secret/stripe-cli-secrets --ignore-not-found
fi
for workload in $(kubectl -n "$ns" get statefulset,deployment -o name); do
  kubectl -n "$ns" rollout status "$workload" --timeout=10m
done

echo
echo "Shop:    http://localhost:8088"
echo "API:     http://localhost:8088/api/products"
echo "Mail:    http://mailpit.localhost:8088"
echo "Grafana: http://grafana.localhost:8088 (user admin, password: cat deploy/compose/secrets/grafana_admin_password)"
echo "Admin:   admin@shopscale.local, password: cat deploy/compose/secrets/admin_password"
