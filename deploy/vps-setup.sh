#!/usr/bin/env bash
# One-time setup of the VPS for ProMap Cargo (run as root or with sudo). Safe on a server that
# already hosts other sites: it only ADDS things (Docker if missing, a user, the app folder,
# an nginx site for the ProMap domain, a cron entry) and never changes the other sites,
# the firewall or SSH unless --harden is given.
#
#   bash vps-setup.sh --domain promapcargo.rajcicrados.rs --email promapcargo@rajcicrados.rs \
#        --repo git@github.com:RRaleBG/ProMapCargo-Final-4.git --ssh-key 'ssh-ed25519 AAAA... promap-deploy'
#
# Options:
#   --proxy nginx|caddy  nginx (default when nginx runs on the server): adds deploy/nginx/promapcargo.conf
#                        and a Let's Encrypt certificate with certbot. caddy: only on an empty server
#                        (Caddy takes 80/443 itself).
#   --harden             ALSO: ufw (SSH port, 80, 443 only) and SSH without passwords. Not on a shared
#                        server unless you know every port it needs.
#   --dir /opt/promapcargo
#
# Re-running is safe: an existing .env, clone, user or nginx site is left as it is.
set -euo pipefail

DOMAIN=""; EMAIL=""; REPO=""; SSH_KEY=""; PROXY=""; HARDEN=0
APP_DIR="/opt/promapcargo"; DEPLOY_USER="deploy"
while [[ $# -gt 0 ]]; do
  case "$1" in
    --domain) DOMAIN="$2"; shift 2 ;;
    --email) EMAIL="$2"; shift 2 ;;
    --repo) REPO="$2"; shift 2 ;;
    --ssh-key) SSH_KEY="$2"; shift 2 ;;
    --proxy) PROXY="$2"; shift 2 ;;
    --dir) APP_DIR="$2"; shift 2 ;;
    --harden) HARDEN=1; shift ;;
    *) echo "Unknown option $1" >&2; exit 2 ;;
  esac
done
[[ $EUID -eq 0 ]] || { echo "Run as root (sudo bash vps-setup.sh ...)." >&2; exit 2; }
[[ -n "$DOMAIN" && -n "$EMAIL" && -n "$REPO" && -n "$SSH_KEY" ]] || {
  echo "Needed: --domain, --email, --repo, --ssh-key" >&2; exit 2; }
if [[ -z "$PROXY" ]]; then
  if systemctl is-active --quiet nginx 2>/dev/null; then PROXY=nginx
  elif ss -ltn '( sport = :80 or sport = :443 )' | grep -q LISTEN; then
    echo "Ports 80/443 are taken by something other than nginx: choose --proxy explicitly." >&2; exit 2
  else PROXY=caddy; fi
fi
echo "== Proxy: $PROXY"

echo "== Resources"
mem_gb=$(awk '/MemTotal/ {printf "%d", $2/1024/1024}' /proc/meminfo)
free_gb=$(df -BG --output=avail / | tail -1 | tr -dc '0-9')
cpus=$(nproc)
echo "   CPU $cpus, RAM ${mem_gb} GB, free disk ${free_gb} GB"
(( mem_gb >= 15 )) || echo "   WARNING: ProMap needs ~14 GB RAM (Postgres 6, API 4, OSRM 4); lower mem_limit or add RAM."
(( free_gb >= 120 )) || echo "   WARNING: ~90 GB of data (maps 34, graph 33, packages 6, OSRM 3) + backups and images: disk is short."

echo "== Packages"
export DEBIAN_FRONTEND=noninteractive
apt-get update -q
apt-get install -y -q ca-certificates curl git openssl
if ! command -v docker >/dev/null; then
  curl -fsSL https://get.docker.com | sh
fi
systemctl enable --now docker

echo "== Swap"
if ! swapon --show | grep -q .; then
  fallocate -l 4G /swapfile && chmod 600 /swapfile && mkswap /swapfile && swapon /swapfile
  grep -q '^/swapfile' /etc/fstab || echo '/swapfile none swap sw 0 0' >> /etc/fstab
else
  echo "   swap exists, left as it is"
fi

echo "== User $DEPLOY_USER"
id "$DEPLOY_USER" >/dev/null 2>&1 || adduser --disabled-password --gecos "" "$DEPLOY_USER"
usermod -aG docker "$DEPLOY_USER"
install -d -m 700 -o "$DEPLOY_USER" -g "$DEPLOY_USER" "/home/$DEPLOY_USER/.ssh"
touch "/home/$DEPLOY_USER/.ssh/authorized_keys"
grep -qxF "$SSH_KEY" "/home/$DEPLOY_USER/.ssh/authorized_keys" || echo "$SSH_KEY" >> "/home/$DEPLOY_USER/.ssh/authorized_keys"
chown "$DEPLOY_USER:$DEPLOY_USER" "/home/$DEPLOY_USER/.ssh/authorized_keys"; chmod 600 "/home/$DEPLOY_USER/.ssh/authorized_keys"

echo "== GitHub deploy key"
KEY="/home/$DEPLOY_USER/.ssh/github_deploy"
if [[ ! -f "$KEY" ]]; then
  sudo -u "$DEPLOY_USER" ssh-keygen -q -t ed25519 -N "" -C "promap-vps-deploy" -f "$KEY"
  sudo -u "$DEPLOY_USER" tee -a "/home/$DEPLOY_USER/.ssh/config" >/dev/null <<EOF
Host github.com
  IdentityFile $KEY
  IdentitiesOnly yes
EOF
fi
sudo -u "$DEPLOY_USER" sh -c "ssh-keyscan -q github.com >> /home/$DEPLOY_USER/.ssh/known_hosts" 2>/dev/null || true

install -d -o "$DEPLOY_USER" -g "$DEPLOY_USER" "$APP_DIR"
if [[ ! -d "$APP_DIR/.git" ]]; then
  if ! sudo -u "$DEPLOY_USER" git clone -q "$REPO" "$APP_DIR"; then
    echo
    echo "Clone failed: add this key on GitHub (repository -> Settings -> Deploy keys, read-only), then run the script again:"
    cat "$KEY.pub"
    exit 3
  fi
fi

echo "== .env"
ENV_FILE="$APP_DIR/.env"
if [[ ! -f "$ENV_FILE" ]]; then
  ADMIN_PASSWORD="$(openssl rand -base64 18 | tr -d '/+=')Aa1!"
  umask 077
  cat > "$ENV_FILE" <<EOF
# ProMap Cargo production secrets (never in git). deploy/compose.sh and docker-compose.prod.yml read them.
COMPOSE_PROJECT_NAME=promapcargo
PROXY=$PROXY
API_BIND=127.0.0.1
PUBLIC_DOMAIN=$DOMAIN
PUBLIC_ORIGIN=https://$DOMAIN
POSTGRES_PASSWORD=$(openssl rand -hex 24)
MOBILE_AUTH_SIGNING_KEY=$(openssl rand -hex 32)
# First start on an empty database only; remove both lines after signing in.
Bootstrap__AdminEmail=$EMAIL
Bootstrap__AdminPassword=$ADMIN_PASSWORD
EOF
  chown "$DEPLOY_USER:$DEPLOY_USER" "$ENV_FILE"
  echo "   First administrator: $EMAIL / $ADMIN_PASSWORD  (shown once; change it after signing in)"
else
  echo "   $ENV_FILE exists, left as it is."
fi

echo "== Folders for the data from the PC"
for d in osm wwwroot/maps wwwroot/offline-bundles app-releases backups; do
  install -d -o "$DEPLOY_USER" -g "$DEPLOY_USER" "$APP_DIR/$d"
done

if [[ "$PROXY" == nginx ]]; then
  echo "== nginx site $DOMAIN"
  SITE="/etc/nginx/sites-available/promapcargo.conf"
  if [[ ! -f "$SITE" ]]; then
    sed "s/promapcargo\.rajcicrados\.rs/$DOMAIN/g; s/promapcargo@rajcicrados\.rs/$EMAIL/g" \
      "$APP_DIR/deploy/nginx/promapcargo.conf" > "$SITE"
    ln -sf "$SITE" /etc/nginx/sites-enabled/promapcargo.conf
    if ! nginx -t; then
      rm -f /etc/nginx/sites-enabled/promapcargo.conf
      echo "nginx -t failed: the ProMap site was NOT enabled; the other sites are unchanged." >&2
      exit 4
    fi
    systemctl reload nginx
  else
    echo "   $SITE exists, left as it is."
  fi
  command -v certbot >/dev/null || apt-get install -y -q certbot python3-certbot-nginx
  if [[ ! -d "/etc/letsencrypt/live/$DOMAIN" ]]; then
    certbot --nginx -d "$DOMAIN" -m "$EMAIL" --agree-tos --no-eff-email --redirect --non-interactive \
      || echo "   certbot failed (DNS of $DOMAIN must point here); run it again later: certbot --nginx -d $DOMAIN"
  fi
fi

echo "== Daily backup"
cat > /etc/cron.d/promap-backup <<EOF
30 2 * * * $DEPLOY_USER cd $APP_DIR && bash deploy/vps-backup.sh >> $APP_DIR/backups/backup.log 2>&1
EOF
chmod 644 /etc/cron.d/promap-backup

if (( HARDEN )); then
  echo "== Hardening (firewall, SSH keys only)"
  apt-get install -y -q ufw
  for port in $(ss -ltnp | awk '/sshd/ {n=split($4,a,":"); print a[n]}' | sort -u); do ufw allow "$port/tcp" >/dev/null; done
  ufw allow 80/tcp >/dev/null; ufw allow 443/tcp >/dev/null; ufw allow 443/udp >/dev/null
  ufw --force enable >/dev/null
  ufw status | sed 's/^/   /'
  cat > /etc/ssh/sshd_config.d/90-promap.conf <<'EOF'
PasswordAuthentication no
KbdInteractiveAuthentication no
PermitRootLogin prohibit-password
EOF
  sshd -t && (systemctl reload ssh 2>/dev/null || systemctl reload sshd)
fi

ssh_port=$(ss -ltnp | awk '/sshd/ {n=split($4,a,":"); print a[n]; exit}')
echo
echo "VPS ready (proxy: $PROXY, SSH port: ${ssh_port:-?}). Next (docs/vps.md):"
echo "  1. On the PC, %USERPROFILE%\\.promap\\vps.json: host, user $DEPLOY_USER, port ${ssh_port:-22}, key, path $APP_DIR, publicUrl https://$DOMAIN"
echo "  2. On the PC: pwsh scripts/vps-sync-data.ps1   (maps, offline packages, OSRM, database)"
echo "  3. On the PC: pwsh Tools/release/deploy-vps.ps1 (first start + every release)"
