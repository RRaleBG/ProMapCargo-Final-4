# ProMap Cargo na VPS-u

Kako sistem prelazi sa razvojnog računara na javni server: jednom priprema servera i prenos podataka,
zatim svaki release jednom komandom (server + Android aplikacija).

## Šta je gde

| Šta | Gde |
| --- | --- |
| Priprema servera (jednom, kao root) | `deploy/vps-setup.sh` |
| HTTPS (Let's Encrypt) | postojeći nginx na serveru: `deploy/nginx/promapcargo.conf` + certbot (skripta ga sama postavlja); na praznom serveru Caddy (`docker-compose.caddy.yml`, `PROXY=caddy`) |
| Prenos podataka sa PC-ja (mape, paketi, OSRM, baza) | `scripts/vps-sync-data.ps1` |
| Svaki release: server + APK, backup, provera, vraćanje | `Tools/release/deploy-vps.ps1`, `build-release.ps1 -Deploy`, `/release` |
| Dnevni backup na serveru (02:30, 14 dana) | `deploy/vps-backup.sh` (cron) |
| Pristup serveru (nikad u git) | `%USERPROFILE%\.promap\vps.json`, SSH ključ |
| Tajne na serveru (nikad u git) | `/opt/promapcargo/.env` |

## 1. Server

- Ubuntu 24.04 LTS, najmanje **8 vCPU, 16 GB RAM, 200 GB NVMe**: graf puteva u bazi ~33 GB, PMTiles ~34 GB,
  offline paketi ~6 GB, OSRM ~2,5 GB, plus backup i Docker slike. Memorija: Postgres 6 GB, API 4 GB, OSRM 4 GB.
- Domen: `promapcargo.rajcicrados.rs` → `45.159.230.132` (A zapis postoji). Na serveru već radi nginx sa drugim sajtovima (npr. autooglasi): ProMap se dodaje kao još jedan nginx sajt, ostali se ne diraju.

## 2. Priprema servera (jednom)

Na PC-ju napravite SSH ključ za deploy:

```powershell
ssh-keygen -t ed25519 -f $env:USERPROFILE\.ssh\promap_vps_ed25519 -C promap-deploy
```

Pošaljite skriptu na server i pokrenite je kao root (u `--ssh-key` ide sadržaj `promap_vps_ed25519.pub`):

```powershell
scp deploy/vps-setup.sh root@<IP>:/root/
ssh -p <SSH port> root@45.159.230.132 "bash /root/vps-setup.sh --domain promapcargo.rajcicrados.rs --email promapcargo@rajcicrados.rs --repo git@github.com:RRaleBG/ProMapCargo-Final-4.git --ssh-key '<sadržaj promap_vps_ed25519.pub>'"
```

Prvi put skripta stane i ispiše **deploy ključ za GitHub**: GitHub → repozitorijum → Settings → Deploy keys →
Add (samo čitanje), pa pokrenite istu komandu ponovo. Na kraju ispiše lozinku prvog administratora (jednom).

Skripta samo dodaje: Docker (ako ga nema), korisnika `deploy` sa ključem, `/opt/promapcargo`, `.env` sa generisanim
tajnama, nginx sajt + Let's Encrypt sertifikat (certbot), dnevni backup. Firewall i SSH dira samo sa `--harden`
(ne na deljenom serveru). Na početku ispiše RAM/disk i upozori ako nema dovoljno.

`%USERPROFILE%\.promap\vps.json` i ključ `%USERPROFILE%\.ssh\promap_vps_ed25519` već postoje na razvojnom PC-ju (upisati pravi SSH port):

```json
{
  "host": "promapcargo.rajcicrados.rs",
  "user": "deploy",
  "port": <SSH port>,
  "key": "C:\\Users\\<vi>\\.ssh\\promap_vps_ed25519",
  "path": "/opt/promapcargo",
  "publicUrl": "https://promapcargo.rajcicrados.rs"
}
```

Provera: `pwsh Tools/release/deploy-vps.ps1 -Check`.

## 3. Podaci sa PC-ja (jednom, traje satima)

```powershell
pwsh scripts/vps-sync-data.ps1 -WhatIf            # šta bi se slalo
pwsh scripts/vps-sync-data.ps1                    # mape, offline paketi, OSRM, poslednji APK
pwsh scripts/vps-sync-data.ps1 -Database -Uploads # cela baza (sa grafom) i poslati fajlovi
```

- Prekinuto slanje se nastavlja ponovnim pokretanjem (šalje samo ono što nedostaje).
- Baza: lokalna se samo čita (`pg_dump`); na serveru se vraća samo u praznu bazu.
- Bez `-Database` server počinje sa praznom bazom; prvi administrator se pravi iz `.env`
  (`Bootstrap__AdminEmail`/`Bootstrap__AdminPassword`), a graf puteva se gradi na serveru
  (`scripts/build-server-graph.ps1 -Import`).

**Posle prenosa baze:** razvojni nalozi (`admin@admin.com`, `vozac@vozac.com`, `dispatch@dispatch.com`,
`master@master.com`) imaju poznate lozinke: odmah ih promenite ili deaktivirajte (Korisnici i pristup).

## 4. Prvo pokretanje i svaki sledeći release

Kod mora biti commit-ovan i push-ovan (server ga preuzima sa GitHub-a):

```powershell
pwsh Tools/release/deploy-vps.ps1                                     # samo server
pwsh Tools/release/build-release.ps1 -Build 35 -Deploy -Notes "Šta je novo"  # APK + server
```

Šta se dešava: backup podataka firme → checkout tog commita → `docker compose ... up -d --build` →
čeka `/health` do 4 min → ako ne prođe, automatski vraća prethodnu verziju → šalje APK pa `version.json`
→ proverava javnu adresu. APK sa `-Deploy` ima javnu HTTPS adresu kao podrazumevani server.

Posle prvog pokretanja:
1. Otvorite `https://<domen>`, prijavite se kao prvi administrator, uključite 2FA, promenite lozinku.
2. Iz `/opt/promapcargo/.env` obrišite `Bootstrap__AdminEmail` i `Bootstrap__AdminPassword`.
3. Telefoni koji već imaju aplikaciju: Podešavanja → adresa servera `https://<domen>/` (nova instalacija je ima sama).
   Na webu popup nudi preuzimanje aplikacije (Android) sa ovog servera.

## 5. Posle objave

- Backup van servera: u `.env` dodajte `BACKUP_REMOTE=korisnik@host:/putanja` (rsync preko SSH-a);
  jednom probajte vraćanje (uputstvo u `scripts/backup-db.ps1`).
- E-mail (reset lozinke) i push obaveštenja (Firebase): podesiti kada budu potrebni.
- `/privatnost`: popuniti `PrivacyPolicy` (izdavač, adresa, e-mail, datum) u `appsettings.json`.
- iTrack link ističe 31.12.2026: novi link na /vehicles/itrack.
- Logovi: `docker compose -f docker-compose.yml -f docker-compose.prod.yml logs -f api` na serveru.
