# ProMap Cargo na Google Play

Sve što Play Console traži, sa odgovorima koji odgovaraju tome šta aplikacija stvarno radi
(provereno u kodu, decembar 2026). Ako se aplikacija promeni (nove dozvole, novi podaci), ažuriraj ovaj fajl
i odgovore u Play Console.

## 0. Pre prvog slanja

| Šta | Kako |
|---|---|
| Javni server sa HTTPS | prod Docker (`docker-compose.prod.yml`), `PUBLIC_ORIGIN=https://...`; telefon i Google recenzenti moraju da ga dosegnu |
| Politika privatnosti | `https://<server>/privatnost`; pre toga podesi `PrivacyPolicy__Publisher`, `PrivacyPolicy__Address`, `PrivacyPolicy__Email`, `PrivacyPolicy__UpdatedOn` (env u prod compose ili `appsettings.json`) |
| Test nalog za recenzente | na produkcionom serveru: firma + vozač sa dodeljenom turom, e-mail i lozinka idu u Play Console → *App access* |
| Paket | `pwsh Tools/release/build-release.ps1 -Aab -Build <n> -ServerUrl https://<server>` (ili `/release aab ...`) |

Play verzija (`-PlayStore`, uključena automatski uz `-Aab`) se razlikuje od firmine:
- nema samoažuriranja sa servera ni dozvole `REQUEST_INSTALL_PACKAGES` (Play to zabranjuje); „Proveri ažuriranje“ otvara Play stranicu;
- podrazumevani server je `-ServerUrl` umesto LAN adrese (vozač ga i dalje može promeniti u Podešavanjima).

Potpis: uključi **Play App Signing**. Ključ iz `%USERPROFILE%\.promap\` je tada *upload key*. Telefoni koji imaju
aplikaciju instaliranu sa Play-a ne mogu da prime APK sa firminog servera (drugi potpis) i obrnuto: jedan telefon,
jedan kanal. Za prelazak deinstaliraj staru (briše preuzete mape).

## 1. Tekst za prodavnicu (sr)

**Naziv** (max 30): `ProMap Cargo`

**Kratak opis** (max 80):
`Navigacija za kamione, nalozi i ture za vozače prevozničkih firmi — i offline.`

**Pun opis** (max 4000):

```
ProMap Cargo je aplikacija za vozače kamiona u prevozničkim firmama koje koriste ProMap Cargo sistem.

NAVIGACIJA ZA KAMIONE
• Rute prilagođene kamionu: visina, širina, masa, osovinsko opterećenje i opasne materije
• Glasovno navođenje na srpskom, upozorenja o zabranama saobraćaja za kamione
• Potpuno offline: preuzmi mape i rutiranje za region i vozi bez signala

POSAO NA JEDNOM MESTU
• Nalozi i ture od dispečera, prihvatanje i odbijanje rute
• Automatsko beleženje dolaska na utovar i istovar, potvrda isporuke
• Troškovi i akontacije sa fotografijom računa, i kada nema interneta
• Pregled vozila, pauze i prijava incidenata
• Praćenje boravka u šengenskoj zoni (pravilo 90/180)

KOMUNIKACIJA
• Poruke sa dispečerom: tekst, slike, video i dokumenti
• Obaveštenja odmah, i kada je aplikacija u pozadini

Za prijavu je potreban nalog koji otvara tvoja firma. Aplikacija ne služi za privatnu upotrebu.
```

**Kategorija:** Maps & Navigation · **Tagovi:** navigation, trucking, logistics
**Kontakt:** e-mail iz `PrivacyPolicy:Email` · **Politika privatnosti:** `https://<server>/privatnost`

**Grafika:**
- ikona 512×512 PNG (izvor: `ProMapCargo.Mobile/Resources/AppIcon/appicon.svg`, pozadina `#031712`)
- naslovna grafika 1024×500
- najmanje 2, preporučeno 4–8 snimaka ekrana telefona (navigacija, nalozi/tura, troškovi, poruke, offline mape);
  snimi ih na telefonu bez ličnih podataka (test firma)

## 2. App content (Policy → App content)

**App access:** *All or some functionality is restricted* → upiši test nalog (e-mail, lozinka) i napomenu:
„Prijava je za vozače prevoznika; nalog ima dodeljenu turu za test navigacije.“

**Ads:** No.

**Content rating** (upitnik IARC): kategorija *Utility/Productivity*; nasilje, seks, droga, kockanje: ne;
korisnici razmenjuju poruke: **da** (poruke sa dispečerom); deli lokaciju sa drugim korisnicima: **da** (dispečer).

**Target audience:** 18+. Nije za decu.

**News app:** No. **Government app:** No. **Financial features:** none.

**Data safety** (odgovori odgovaraju kodu):

| Tip podatka | Prikuplja | Deli sa trećim licima | Svrha | Obavezno |
|---|---|---|---|---|
| Lokacija – precizna | da | ne* | App functionality | da (navigacija) |
| Lično – ime, e-mail | da | ne | Account management, App functionality | da |
| Poruke – druge poruke u aplikaciji | da | ne | App functionality | ne |
| Fotografije i video | da | ne | App functionality (računi, pregled vozila, poruke) | ne |
| Fajlovi i dokumenti | da | ne | App functionality (poruke) | ne |
| Informacije o aplikaciji – izveštaji o padu, dijagnostika | da | ne | Analytics (stabilnost) | da |

\* Link za praćenje pošiljke koji prevoznik šalje primaocu nije „deljenje“ u smislu Play-a: prevoznik je korisnik usluge.
Ako recenzija traži drugačije, označi „Shared – App functionality“.

- Podaci šifrovani u prenosu: **da** (samo ako server radi na HTTPS!)
- Korisnik može da zatraži brisanje: **da**, preko e-maila iz politike privatnosti
- Nalog se pravi u aplikaciji: **ne** (otvara ga firma na vebu) → link za brisanje naloga nije obavezan; ako ga Play ipak traži, daj `https://<server>/privatnost` (odeljak 6)

## 3. Dozvole koje Play posebno proverava

| Dozvola | Deklaracija u Play Console | Šta upisati |
|---|---|---|
| `FOREGROUND_SERVICE_LOCATION` | *Foreground service permissions* → **Navigation** | „Truck turn-by-turn navigation and trip tracking continue with the screen off; a persistent notification is shown.“ + video (vidi dole) |
| `FOREGROUND_SERVICE_SPECIAL_USE` | *Foreground service permissions* → **Special use** | „Keeps the dispatcher message connection open so drivers receive route changes and messages immediately while driving.“ ⚠ Google ovo često odbija; rezervni plan: push obaveštenja (Firebase Cloud Messaging) umesto servisa |
| `ACCESS_FINE_LOCATION` | ne traži posebnu deklaraciju | aplikacija **ne** traži `ACCESS_BACKGROUND_LOCATION`, pa formular za lokaciju u pozadini nije potreban |
| `CAMERA`, `POST_NOTIFICATIONS`, `VIBRATE` | ništa | — |

**Video za foreground servis** (YouTube, može *Unlisted*, 30–60 s): prijava test vozačem → otvori turu → pokreni navigaciju
(ili „Simuliraj vožnju“) → ugasi ekran / idi na početni ekran → pokaži obaveštenje „Lokacija se koristi za navigaciju i turu.“ →
vrati se, navođenje i dalje radi.

## 4. Testiranje i objava

1. **Internal testing** → *Create release* → otpremi `.aab` → do 100 testera (e-mail liste) → bez Google pregleda, odmah dostupno.
2. **Closed testing** → obavezno za **lični** nalog: najmanje 12 testera, 14 dana neprekidno uključeni. Nalog firme ovo preskače.
3. **Production** → *Create release* → postepeno (npr. 20 % → 100 %). Pregled traje od nekoliko sati do 7 dana.

Svako novo otpremanje: veći `-Build` od prethodnog (Play odbija isti ili manji broj).
