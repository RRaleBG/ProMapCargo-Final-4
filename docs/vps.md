# ProMap Cargo na VPS-u

Live: **https://promapcargo.rajcicrados.rs** (VPS 45.159.230.132, Ubuntu, deljen sa mailcow i autooglasi:
njihove servise, portove i bazu ne dirati). Postavljeno 2026-12-11.

## Release (svaki put)

Kod mora biti commit-ovan (skripta odbija necommit-ovane izmene). Push na GitHub je evidencija, server ga ne čita.

```powershell
pwsh Tools/release/deploy-vps.ps1                                           # samo web/API
pwsh Tools/release/build-release.ps1 -Build 35 -Notes "Šta je novo"         # APK + web/API (svako izdanje ide na VPS; -NoDeploy = samo ovaj računar)
pwsh Tools/release/deploy-vps.ps1 -Apk <apk> -VersionJson <json> -ApkOnly   # samo aplikacija
pwsh Tools/release/deploy-vps.ps1 -Check                                    # stanje servera
pwsh Tools/release/deploy-vps.ps1 -Rollback                                 # prethodna verzija web/API-ja
```

Šta se dešava:
1. Na PC-ju: smanjeni JS/CSS, `dotnet publish -r linux-x64` (server ima .NET 11 runtime), paket ~70 MB.
2. Jedno slanje (server blokira IP posle mnogo brzih SSH konekcija: nikad jedna konekcija po fajlu).
3. Na serveru: backup podataka firme (`backups/predeploy-*.dump`, 10 poslednjih), nova verzija pored stare,
   zamena, restart `promapcargo.service` (~10-20 s prekida), `/health` do 4 min; ako ne prođe, sama vraća prethodnu.
4. APK pa `version.json` u `data/app-releases`: telefoni nude ažuriranje pri sledećoj proveri (otvaranje aplikacije
   ili pozadinska provera), vozač potvrđuje instalaciju. APK koji ide na VPS ima javnu HTTPS adresu kao podrazumevani server.

Pristup (nikad u git): `%USERPROFILE%\.promap\vps.json`
```json
{ "host": "45.159.230.132", "user": "vpsadmin", "port": 2222,
  "key": "C:\\Users\\<vi>\\.ssh\\id_ed25519", "path": "/var/www/promapcargo",
  "publicUrl": "https://promapcargo.rajcicrados.rs" }
```
Isto što i `ssh moj-vps` (`~/.ssh/config`); korisnik ima sudo bez lozinke.

Posle uspešnog release-a skripta uradi `git push origin HEAD` (evidencija šta je live; `-NoPush` preskače).

## Automatski, bez ručnog rada

| Kada | Gde | Šta |
| --- | --- | --- |
| Svaki dan 02:30 | VPS (`promapcargo-backup.timer`) | backup podataka firme + poslatih fajlova u `backups/`, 14 dana (`deploy/vps-backup.sh`) |
| Svaki dan 04:00 | PC ("ProMap Cargo backup sa servera") | najnoviji backup sa servera u `%USERPROFILE%\promap-backups\vps`, 30 dana (`scripts/vps-pull-backup.ps1`) |
| Svaki dan 02:30 | PC ("ProMap Cargo backup baze") | lokalna baza (`scripts/backup-db.ps1`) |
| Prva nedelja u mesecu 01:00 | PC ("ProMap Cargo update mapa i ruta") | `scripts/update-all.ps1`: svež OSM, paketi, mape, graf servera, provere, objava lokalno, pa **isti podaci na VPS** (`scripts/vps-sync-data.ps1`); telefoni zatim nude „Ažuriraj“. Log: `logs/update-all-*.log` |
| Svaki dan | VPS | Ubuntu bezbednosne zakrpe (unattended-upgrades, bez automatskog restarta servera); posle zakrpe .NET runtime-a API se sam restartuje (apt hook) |
| ~60 dana | VPS | certbot obnavlja HTTPS sertifikat |

- PC zadaci rade dok je korisnik prijavljen; računar se budi za njih, a propušten zadatak se pokreće čim je moguće.
  Za `update-all` mora da radi Docker Desktop. Postavka: `pwsh scripts/install-automation.ps1` (`-Remove` briše zadatke).
- Server automatizacija: `deploy/vps-automation.sh` (jednom kao root; ponovno pokretanje je bezbedno).
- Docker slike su fiksirane (PostGIS 16-3.4, OSRM v5.26.0 po digest-u, isti na PC-ju i serveru): menjaju se samo namerno.

### Podaci ručno (van rasporeda)

```powershell
pwsh scripts/update-all.ps1                 # sve, pa sam šalje na VPS (-NoVps: samo lokalno)
pwsh scripts/vps-sync-data.ps1 -WhatIf      # šta bi se slalo na VPS
pwsh scripts/vps-sync-data.ps1              # mape, paketi, OSRM (samo promenjeni) + graf ruta (nova verzija)
pwsh scripts/vps-sync-data.ps1 -ForceGraph  # ponovo pošalji isti graf (popravka)
```
Graf: izvozi se samo aktivna verzija (~450 MB), uvozi u jednoj transakciji sa proverom broja redova i tek tada
aktivira; stare verzije se brišu, API se restartuje. Lokalna baza se samo čita.

## Raspored na serveru

| Šta | Gde |
| --- | --- |
| API (systemd `promapcargo.service`, korisnik `promapcargo`, 127.0.0.1:5090) | `/var/www/promapcargo/publish` (+ `publish.prev` za vraćanje) |
| Podešavanja i tajne API-ja | `/var/www/promapcargo/api.env` (root:promapcargo 640) |
| PostgreSQL/PostGIS (127.0.0.1:5433) i OSRM (127.0.0.1:5001) | `/var/www/promapcargo/docker-compose.yml`, tajne u `compose.env` |
| Mape, offline paketi, APK, poslati fajlovi, ključevi, OSRM | `/var/www/promapcargo/data/{maps,offline-bundles,app-releases,uploads,dp-keys,osrm}` |
| HTTPS | nginx sajt `/etc/nginx/sites-available/promapcargo.conf` + certbot (obnavlja sam) |
| Backup pred svaki release | `/var/www/promapcargo/backups` |

- Tajne za docker su u `compose.env`, **ne** `.env`: API traži `.env` u nadređenim folderima i pada na fajl koji ne sme da čita.
  Docker komande: `cd /var/www/promapcargo && sudo docker compose --env-file compose.env --profile osrm ps`.
- `publish/wwwroot/maps`, `publish/wwwroot/offline-bundles` i `publish/app-releases` su linkovi ka `data/`; release ih postavlja sam.
- Swap 4 GB (`/swapfile-promap`): server ima 11 GB RAM-a i deli ga sa mailcow-om.

## Mail (mailcow, od 2026-12-12)

- Sistemski mail (reset lozinke, dobrodošlica) ide sa `promapcargo@rajcicrados.rs` preko `mail.rajcicrados.rs:587`.
  Sanduče je napravljeno preko mailcow API-ja; lozinka postoji samo u `api.env`.
- mailcow API ključ: `API_KEY` i `API_ALLOW_FROM=127.0.0.1,::1,45.159.230.132,2a02:c202:2233:2959::1,172.22.1.1,109.93.177.171` u
  `/opt/mailcow-dockerized/mailcow.conf` (backup `mailcow.conf.bak-*`), pa `sudo docker compose up -d` u tom folderu.
  API stiže na `https://mail.rajcicrados.rs` preko nginx-a servera, pa mailcow vidi javnu IPv4 ili IPv6 adresu servera (API koristi IPv6), pa obe moraju biti na listi.
  `109.93.177.171` je javna adresa razvojnog računara (dev API zove mailcow kao i live). Ako se ta adresa promeni, dev javlja
  „ProMap mail server trenutno nije dostupan“: dodati novu adresu u listu. Telefoni i objavljena aplikacija nikad ne zovu
  mailcow direktno (samo naš API), pa za njih lista ne treba.
- `Mail__BoxSecret` u api.env = `MAIL_BOX_SECRET` u lokalnom `.env` (ista vrednost): lozinka ProMap sanduča se izvodi iz nje,
  pa dev i live koriste isto sanduče. „Napravi ProMap mail“ poveže sanduče koje već postoji (ista adresa i ime) umesto da
  pravi drugo. Promena tajne = sva ProMap sanduča treba ponovo povezati.
- U `api.env` (blok `# Mail`): `Mail__System__Host`, `Mail__System__UserName`, `Mail__System__Password`,
  `Mail__Mailcow__BaseUrl`, `Mail__Mailcow__ApiKey`. Bez `Mail__Mailcow__ApiKey` admin ne pravi sandučiće;
  bez `Mail__System__Host` reset lozinke upućuje na administratora.
- Korisnička sandučad: `ime.prezime.promapcargo@rajcicrados.rs`, 1 GB, prave se iz Administracije; deaktivacija
  korisnika isključuje sanduče. Sinhronizacija na 2 min (`Mail__Sync__Enabled=false` je gasi).
- Provera sa servera: `curl -s -H "X-API-Key: <ključ>" https://mail.rajcicrados.rs/api/v1/get/domain/all`.

## Korisne komande na serveru

```bash
sudo systemctl status promapcargo
sudo journalctl -u promapcargo -f
curl -s http://127.0.0.1:5090/health
cat /var/www/promapcargo/publish/release.txt     # koji commit je live
```

## Podaci (jednom, već urađeno 2026-12-11)

- Baza: `pg_dump` lokalne baze bez podataka `osm_nodes`/`osm_way_nodes` (međufaza importa, aplikacija ih ne čita),
  vraćena u praznu bazu na VPS-u. Ključevi (Data Protection) i poslati fajlovi iz lokalnih docker volume-a.
- Mape, offline paketi, OSRM: kopirani u `data/` (jedan `scp` za više fajlova); dalje ih šalje `scripts/vps-sync-data.ps1`.
- Razvojni nalozi su preneti sa poznatim lozinkama: promeniti ih ili deaktivirati.

## Posle objave

- Backup van servera i jedan probni restore.
- Push obaveštenja (Firebase): kada budu potrebna. E-mail radi od 2026-12-12 (vidi Mail).
- `/privatnost`: popuniti `PrivacyPolicy` (izdavač, adresa, e-mail, datum).
- iTrack link ističe 31.12.2026: novi link na /vehicles/itrack.
