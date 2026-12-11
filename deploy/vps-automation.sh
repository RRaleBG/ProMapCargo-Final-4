#!/usr/bin/env bash
# Automatic jobs of ProMap Cargo on the VPS (run once as root; safe to run again):
#   - promapcargo-backup.timer: daily 02:30 backup of company data and uploads (deploy/vps-backup.sh)
#   - the API is restarted after apt updated the .NET runtime (apt hook), so it never runs on a
#     deleted runtime;
#   - unattended-upgrades (Ubuntu security updates) on, with no automatic reboot.
# Docker images are pinned (docker-compose.yml): PostgreSQL/PostGIS and OSRM change only on purpose.
set -euo pipefail
B=/var/www/promapcargo
install -m 755 "$(dirname "$0")/vps-backup.sh" "$B/vps-backup.sh"

cat >/etc/systemd/system/promapcargo-backup.service <<EOF
[Unit]
Description=ProMap Cargo daily backup
After=docker.service

[Service]
Type=oneshot
ExecStart=$B/vps-backup.sh
EOF
cat >/etc/systemd/system/promapcargo-backup.timer <<'EOF'
[Unit]
Description=ProMap Cargo daily backup (02:30)

[Timer]
OnCalendar=*-*-* 02:30:00
Persistent=true

[Install]
WantedBy=timers.target
EOF

# Restart the API when an apt run changed the installed .NET runtimes.
cat >/usr/local/sbin/promapcargo-dotnet-check <<'EOF'
#!/bin/sh
state=/var/lib/promapcargo-dotnet-runtimes
now="$(dotnet --list-runtimes 2>/dev/null | sort)"
if [ -f "$state" ] && [ "$now" != "$(cat "$state")" ]; then
  systemctl try-restart promapcargo.service && logger -t promapcargo ".NET runtime updated: API restarted"
fi
printf '%s\n' "$now" >"$state"
EOF
chmod 755 /usr/local/sbin/promapcargo-dotnet-check
echo 'DPkg::Post-Invoke { "/usr/local/sbin/promapcargo-dotnet-check || true"; };' >/etc/apt/apt.conf.d/99-promapcargo-dotnet
/usr/local/sbin/promapcargo-dotnet-check

# Security updates by themselves; a reboot stays a decision of the administrator.
if ! dpkg -s unattended-upgrades >/dev/null 2>&1; then apt-get install -y -q unattended-upgrades >/dev/null; fi
if [ ! -f /etc/apt/apt.conf.d/20auto-upgrades ]; then
  cat >/etc/apt/apt.conf.d/20auto-upgrades <<'EOF'
APT::Periodic::Update-Package-Lists "1";
APT::Periodic::Unattended-Upgrade "1";
EOF
fi
echo "auto-upgrades: $(tr '\n' ' ' </etc/apt/apt.conf.d/20auto-upgrades)"

systemctl daemon-reload
systemctl enable --now promapcargo-backup.timer >/dev/null
systemctl list-timers promapcargo-backup.timer --no-pager | sed -n 1,2p
echo "unattended-upgrades: $(systemctl is-enabled unattended-upgrades 2>/dev/null || echo ?)"
echo "certbot timer: $(systemctl is-active certbot.timer 2>/dev/null || echo ?)"
