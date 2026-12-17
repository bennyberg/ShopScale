#!/usr/bin/env bash
# Phase 1 "done" check (DESIGN.md §13), still valid in Phase 2: through the gateway only, a new user registers, logs in,
# browses products, builds a cart and creates an order. Needs curl and python3.
#   ./deploy/compose/smoke-test.sh [gateway-url]     (default http://localhost:8080)
set -euo pipefail

base="${1:-http://localhost:8080}/api"
email="smoke-$(date +%s)-$RANDOM@example.com"
password="Sm0ke-Test-Passw0rd!"

json() { python3 -c "import sys, json; d = json.load(sys.stdin); print($1)"; }
step() { printf '%-34s' "$1"; }
ok() { echo "ok  $*"; }

# call <method> <path> [body] [extra curl args...] -> prints body; fails on unexpected status
call() {
  local method=$1 path=$2 body=${3:-} expected=${EXPECT:-200}
  shift 3 || shift $#
  local args=(-s -o "$body_file" -w '%{http_code}' -X "$method" "$base$path" "$@")
  [[ -n "$body" ]] && args+=(-H 'Content-Type: application/json' -d "$body")
  local status
  status=$(curl "${args[@]}") || status="no response (is the stack running?)"
  if [[ "$status" != "$expected" ]]; then
    { echo "FAILED: $method $path returned $status (expected $expected)"; cat "$body_file" 2>/dev/null; echo; } >&2
    exit 1
  fi
  cat "$body_file"
}
body_file=$(mktemp)
trap 'rm -f "$body_file"' EXIT

step "1. register";   EXPECT=201 call POST /auth/register "{\"email\":\"$email\",\"password\":\"$password\",\"name\":\"Smoke Test\"}" >/dev/null; ok "$email"
step "2. log in";     token=$(call POST /auth/login "{\"email\":\"$email\",\"password\":\"$password\"}" | json 'd["accessToken"]'); ok
auth=(-H "Authorization: Bearer $token")
# Every value is assigned to a variable first: a failure inside $(...) used directly as an
# argument would NOT stop the script, even with set -e.
step "3. browse products"
products=$(call GET "/products?pageSize=2" "")
total=$(echo "$products" | json 'd["totalCount"]')
names=$(echo "$products" | json '", ".join(p["name"] for p in d["items"])')
read -r -a ids <<< "$(echo "$products" | json '" ".join(p["id"] for p in d["items"])')"
ok "$total products, using: $names"

step "4. add to cart"
call POST /cart/items "{\"productId\":\"${ids[0]}\",\"qty\":2}" "${auth[@]}" >/dev/null
cart=$(call POST /cart/items "{\"productId\":\"${ids[1]}\",\"qty\":1}" "${auth[@]}")
lines=$(echo "$cart" | json 'len(d["items"])')
ok "$lines lines"

step "5. checkout"
key=$(python3 -c 'import uuid; print(uuid.uuid4())')
checkout=$(EXPECT=202 call POST /orders/checkout "" "${auth[@]}" -H "Idempotency-Key: $key")
order_id=$(echo "$checkout" | json 'd["orderId"]')
ok "$order_id"

step "6. view order"
order=$(call GET "/orders/$order_id" "" "${auth[@]}")
summary=$(echo "$order" | json '"%s, total %.2f %s" % (d["status"], d["totalCents"] / 100, d["currency"])')
ok "$summary"
step "7. internal API hidden";  EXPECT=404 call GET /internal/cart/00000000-0000-0000-0000-000000000000 "" "${auth[@]}" >/dev/null; ok "404"

echo "Phase 1 smoke test passed."
