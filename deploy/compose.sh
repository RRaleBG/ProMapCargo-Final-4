#!/usr/bin/env bash
# docker compose with the production files; Caddy only when .env says PROXY=caddy.
#   bash deploy/compose.sh up -d --build      bash deploy/compose.sh logs -f api
set -euo pipefail
cd "$(dirname "$0")/.."
files=(-f docker-compose.yml -f docker-compose.prod.yml)
if grep -qE '^PROXY=caddy' .env 2>/dev/null; then files+=(-f docker-compose.caddy.yml); fi
exec docker compose "${files[@]}" "$@"