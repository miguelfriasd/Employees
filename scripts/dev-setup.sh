#!/usr/bin/env sh
# One-time local setup: creates .env and the secret file docker compose needs (the local SQL Server's sa password).
# Safe to re-run: existing files are left untouched.
# ALAS uses the same database: run ../ALAS/scripts/dev-setup.sh afterwards so it copies the password.
set -eu
cd "$(dirname "$0")/.."

[ -f .env ] || { cp .env.example .env; echo "Created .env"; }

mkdir -p secrets
chmod 700 secrets

write_secret() {
  if [ ! -f "secrets/$1" ]; then
    printf '%s' "$2" > "secrets/$1"
    chmod 644 "secrets/$1"
    echo "Created secrets/$1"
  fi
}

random() { head -c "$1" /dev/urandom | base64 | tr -d '\n/+='; }

# SQL Server refuses weak sa passwords (upper, lower and a digit are required): the suffix guarantees them.
write_secret db_password "$(random 24)Aa1"

echo
echo "Done. Start the stack with:  docker compose up -d --build"
echo "Then run ../ALAS/scripts/dev-setup.sh so ALAS gets the database password."
