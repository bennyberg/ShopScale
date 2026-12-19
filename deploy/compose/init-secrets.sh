#!/usr/bin/env bash
# Creates the secret files Docker Compose mounts into the containers (DESIGN.md D41).
# Safe to run again: existing files are kept, so existing databases keep their passwords.
# Use --force to regenerate everything (then also reset the volumes: docker compose down -v).
set -euo pipefail

cd "$(dirname "$0")"
dir=secrets
force=false
[[ "${1:-}" == "--force" ]] && force=true

mkdir -p "$dir"
chmod 700 "$dir" # only you can open the folder on this machine...

write() { # write <file> <value>
  local file="$dir/$1"
  if [[ -f "$file" && "$force" == false ]]; then return; fi
  printf '%s' "$2" > "$file"
  # ...but the files must be readable by the container users (postgres, uid 1654). Plain Compose
  # bind-mounts secret files with their host permissions, so 0644 inside a 0700 folder.
  chmod 644 "$file"
  echo "created $file"
}

password() { openssl rand -hex 24; }

# Postgres: one admin password, plus one login per service database (D42).
write postgres_password "$(password)"
for svc in user product order payment notification; do
  write "${svc}_db_password" "$(password)"
done

# Connection strings use the service's own login (read back from the files, so they always match).
for svc in user product order payment notification; do
  pw=$(cat "$dir/${svc}_db_password")
  write "${svc}_db_connection" "Host=postgres;Port=5432;Database=shopscale_${svc};Username=${svc}_svc;Password=${pw}"
done

write redis_password "$(password)"
write cart_redis_connection "redis:6379,password=$(cat "$dir/redis_password")"

# RabbitMQ: a config file the broker loads at startup, and the matching connection string.
write rabbitmq_password "$(password)"
rabbit_pw=$(cat "$dir/rabbitmq_password")
write rabbitmq_conf "default_user = shopscale
default_pass = ${rabbit_pw}
"
write rabbitmq_connection "amqp://shopscale:${rabbit_pw}@rabbitmq:5672"

# Stripe test mode (D53): left empty, Payment uses the fake gateway. To use Stripe, put your
# sk_test_... key into secrets/stripe_secret_key and the webhook secret into
# secrets/stripe_webhook_secret (README: "Real Stripe payments").
write stripe_secret_key ""
write stripe_webhook_secret ""
# The storefront's card form needs the publishable key (pk_test_...) of the same Stripe account (D71).
# Not really secret, but kept next to the other Stripe keys.
write stripe_publishable_key ""

write jwt_private_key "$(openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:2048 2>/dev/null)"
write admin_password "Adm-$(openssl rand -hex 12)-9x"
write internal_api_key "$(openssl rand -hex 32)"
write grafana_admin_password "$(password)"

echo "Secrets are in deploy/compose/$dir (gitignored). Admin password: cat deploy/compose/$dir/admin_password"
echo "Grafana (http://localhost:3000, user admin): cat deploy/compose/$dir/grafana_admin_password"
