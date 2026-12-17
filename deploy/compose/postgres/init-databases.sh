#!/usr/bin/env bash
# Runs once, when the Postgres data volume is empty (the official image runs every script in
# /docker-entrypoint-initdb.d). Creates one database and one login per service (D42):
# each service owns its own database and cannot connect to the others.
# Safe to run again on an existing volume, e.g. after a new service was added: services that
# already have their login are skipped (README: "Upgrading a stack").
set -euo pipefail

create_service_db() { # create_service_db <service>
  local service=$1
  local password
  if [[ -n "$(psql --username "$POSTGRES_USER" --dbname postgres -tAc \
        "SELECT 1 FROM pg_roles WHERE rolname = '${service}_svc'")" ]]; then
    echo "database for ${service} already set up, skipped"
    return
  fi
  password=$(cat "/run/secrets/${service}_db_password")

  psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname postgres \
       -v role="${service}_svc" -v db="shopscale_${service}" -v pw="$password" <<'SQL'
CREATE ROLE :"role" LOGIN PASSWORD :'pw';
CREATE DATABASE :"db" OWNER :"role";
-- By default every role may connect to every database; only the owner should.
REVOKE CONNECT, TEMPORARY ON DATABASE :"db" FROM PUBLIC;
SQL
  echo "created database shopscale_${service} for role ${service}_svc"
}

for service in user product order payment notification; do
  create_service_db "$service"
done
