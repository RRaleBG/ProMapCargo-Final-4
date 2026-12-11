#!/usr/bin/env bash
# Daily backup on the VPS (systemd timer promapcargo-backup.timer, 02:30, from deploy/vps-automation.sh):
# company data from the database (the routing graph rows are left out: they come from the PC,
# scripts/vps-sync-data.ps1) and the uploaded files. Kept KEEP_DAYS days in backups/.
# The PC copies the newest ones every morning (scripts/vps-pull-backup.ps1).
set -euo pipefail
B=/var/www/promapcargo
cd "$B"
KEEP_DAYS="${KEEP_DAYS:-14}"
stamp="$(date +%Y%m%d-%H%M)"
mkdir -p backups

docker exec promapcargo-postgres pg_dump -U promap -d promapcargo -Fc \
  --exclude-table-data=osm_nodes --exclude-table-data=osm_ways --exclude-table-data=osm_way_nodes \
  --exclude-table-data=road_edges --exclude-table-data=turn_restrictions \
  --exclude-table-data=compiled_turn_restrictions --exclude-table-data='routing_*' \
  -f /tmp/promap-backup.dump
docker cp promapcargo-postgres:/tmp/promap-backup.dump "backups/promapcargo-$stamp.dump"
docker exec promapcargo-postgres rm -f /tmp/promap-backup.dump

tar -czf "backups/uploads-$stamp.tar.gz" -C data/uploads .

find backups -maxdepth 1 -type f \( -name 'promapcargo-*.dump' -o -name 'uploads-*.tar.gz' \) -mtime +"$KEEP_DAYS" -delete
find backups -maxdepth 1 -type f -name 'predeploy-*.dump' -mtime +"$KEEP_DAYS" -delete
chmod 640 backups/*
chgrp vpsadmin backups/* 2>/dev/null || true
echo "$(date -Is) backup ok: promapcargo-$stamp.dump ($(du -h "backups/promapcargo-$stamp.dump" | cut -f1))"
