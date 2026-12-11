#!/usr/bin/env bash
# Daily backup on the VPS (cron from deploy/vps-setup.sh, 02:30): company data from the
# database (the routing graph rows are left out: rebuilt from OSM, see scripts/backup-db.ps1)
# and the uploaded files. Kept KEEP_DAYS days in backups/.
# Copy them off the server too (BACKUP_REMOTE in .env, e.g. user@host:/backups/promap, via rsync over SSH).
set -euo pipefail
cd "$(dirname "$0")/.."
KEEP_DAYS="${KEEP_DAYS:-14}"
stamp="$(date +%Y%m%d-%H%M)"
mkdir -p backups

docker exec promap-postgres pg_dump -U promap -d promapcargo -Fc \
  --exclude-table-data=osm_nodes --exclude-table-data=osm_ways --exclude-table-data=osm_way_nodes \
  --exclude-table-data=road_edges --exclude-table-data=turn_restrictions \
  --exclude-table-data=compiled_turn_restrictions --exclude-table-data='routing_*' \
  -f /tmp/promap-backup.dump
docker cp promap-postgres:/tmp/promap-backup.dump "backups/promapcargo-$stamp.dump"
docker exec promap-postgres rm -f /tmp/promap-backup.dump

project="$(grep -E '^COMPOSE_PROJECT_NAME=' .env 2>/dev/null | cut -d= -f2)"
project="${project:-promapcargo}"
docker run --rm -v "${project}_uploads:/data:ro" -v "$PWD/backups:/backup" alpine \
  tar -czf "/backup/uploads-$stamp.tar.gz" -C /data .

find backups -maxdepth 1 -type f \( -name 'promapcargo-*.dump' -o -name 'uploads-*.tar.gz' \) -mtime +"$KEEP_DAYS" -delete

remote="$(grep -E '^BACKUP_REMOTE=' .env 2>/dev/null | cut -d= -f2- || true)"
if [[ -n "$remote" ]]; then
  rsync -a "backups/promapcargo-$stamp.dump" "backups/uploads-$stamp.tar.gz" "$remote/"
fi
echo "$(date -Is) backup ok: promapcargo-$stamp.dump ($(du -h "backups/promapcargo-$stamp.dump" | cut -f1))"
