#!/usr/bin/env bash
# Starts ShopScale on a local k3d cluster (D64): creates the cluster if needed, creates the
# secrets, installs Argo CD and points it at this overlay on main (D77), then waits until every
# service is ready. Safe to run again.
#
# Needs: k3d, kubectl, Docker, ssh-keygen, and in deploy/k8s/overlays/local/secrets/ (gitignored):
# - ghcr_token: a GitHub token (classic) with only the read:packages scope (the images are private);
# - argocd_deploy_key: an SSH key Argo CD reads the private repo with. The first run creates it
#   and stops, so you can add the public half to GitHub as a read-only deploy key.
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
compose_secrets="$here/../../../compose/secrets"
ghcr_token="$here/secrets/ghcr_token"
ghcr_user="${GHCR_USER:-bennyberg}"
deploy_key="$here/secrets/argocd_deploy_key"
repo_url=git@github.com:bennyberg/e-commerce-platform.git
cluster=shopscale
ns=shopscale

if [[ ! -s "$ghcr_token" ]]; then
  echo "Missing $ghcr_token: create a GitHub token (classic) with only the read:packages scope and save it there." >&2
  exit 1
fi

if [[ ! -s "$deploy_key" ]]; then
  ssh-keygen -q -t ed25519 -N "" -C "shopscale-argocd" -f "$deploy_key"
  echo "Created an SSH key for Argo CD. Add its public half to GitHub as a read-only deploy key, then run up.sh again:" >&2
  echo "  gh repo deploy-key add $deploy_key.pub --title shopscale-argocd" >&2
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

# 3. Argo CD (D77), which then applies this overlay from main on GitHub, not from this folder:
# manifest changes reach the cluster once they're merged. Server-side apply: the CRDs are too big
# for the client-side "last-applied" annotation.
kubectl apply --server-side --force-conflicts -k "$here/../../argocd" >/dev/null
kubectl wait --for condition=established --timeout=60s crd/applications.argoproj.io >/dev/null
# Repository credentials: a Secret with this label is how Argo CD finds them.
kubectl -n argocd create secret generic repo-shopscale --from-literal=type=git --from-literal=url="$repo_url" \
  --from-file=sshPrivateKey="$deploy_key" --dry-run=client -o yaml \
  | kubectl label --local -f - argocd.argoproj.io/secret-type=repository -o yaml \
  | kubectl apply --server-side --force-conflicts -f - >/dev/null
kubectl -n argocd rollout status statefulset/argocd-application-controller --timeout=5m
kubectl -n argocd rollout status deployment/argocd-repo-server --timeout=5m
kubectl apply -f "$here/../../argocd/application.yaml"

# Argo CD creates the workloads within a minute or so; the first start also pulls every image.
echo "waiting for Argo CD's first sync..."
for _ in $(seq 60); do
  kubectl -n "$ns" get deployment/gateway >/dev/null 2>&1 && break
  sleep 5
done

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
echo "Argo CD: http://argocd.localhost:8088 (user admin, password: kubectl -n argocd get secret argocd-initial-admin-secret -o jsonpath='{.data.password}' | base64 -d)"
