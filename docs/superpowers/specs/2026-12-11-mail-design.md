# ProMap Mail: design

Date: 2026-12-11. Status: draft for the developer's approval.

## Intent

Mail inside ProMap Cargo "for everything": every user reads and writes their mail in ProMap,
next to orders, trips and Poruke, instead of a separate mail program. ProMap also sends its own
mail (account confirmations, password reset, notices) from the company address, in the
project's look. The server already runs mailcow for `rajcicrados.rs` (MX, SPF, DKIM set), so
mail is delivered and received there.

## Decided by the developer

- Approach A: mail built into ProMap (not the mailcow webmail).
- mailcow on the VPS is the mail server.
- `promapcargo@rajcicrados.rs`: the application's main address (system mail is sent from it).
- User addresses: `ime.prezime.promapcargo@rajcicrados.rs`.
- Mail accounts are managed in **Moj nalog**; other providers can be connected, with
  automatic sign-in and refresh.
- Sidebar: **Mail** item with the number of unread mails.
- Signature and mail template in the project's theme.
- When an administrator creates a user with an existing e-mail address, the confirmation goes
  to that address; a new ProMap address can also be created for the user.

## Goals

1. Read, search, write, reply, forward, delete mail; list of all mails per folder.
2. Several accounts per user: ProMap (mailcow) and outside providers (IMAP/SMTP).
3. ProMap signs in and refreshes by itself (stored, encrypted credentials; background refresh).
4. Unread count live in the sidebar.
5. Branded HTML template for system mail; per-account signature for user mail.
6. New users: mailbox created on mailcow; confirmation / first sign-in mail to their own address.
7. Password reset by e-mail starts to work (today nothing is sent).

## Non-goals (phase 1)

- Google / Microsoft OAuth sign-in. Gmail works with an app password (IMAP); Microsoft 365
  blocks password IMAP for most tenants, so Outlook accounts wait for phase 2 (needs an app
  registration at Microsoft and their review).
- Mail in the phone app (drivers can add the ProMap address to the phone's own mail app: it is
  normal IMAP/SMTP; phase 2 can add it to ProMap mobile).
- SMS. Push (FCM) stays a separate open item.
- Calendar, contacts sync, spam training, rules/filters, shared mailboxes.

## Anti-goals

- One user reading another user's mail (administrators included).
- Mail passwords in plain text anywhere (database, logs, pages).
- Remote content in a mail running scripts or tracking the reader by default.
- The server running out of memory because of mail (it already holds ~4.4 GB for the API).

## Constraints

- .NET 10 ASP.NET Core API + Razor Pages, PostgreSQL (EF Core migrations), SignalR, existing
  `IIdentityEmailSender`, Data Protection already used for iTrack tokens (same pattern).
- VPS: 11.7 GB RAM shared with mailcow and other sites; mail sync must be light.
- New DB tables = schema change: announced here, migration added with the feature.
- New dependency: MailKit (IMAP/SMTP, MIT licence) and an HTML sanitizer for incoming mail.
- UI in Serbian, dark ProMap theme, lucide icons, sidebar/badge pattern of Poruke.

## Approaches considered

- **A. Built into ProMap (chosen).** IMAP/SMTP from the server, mail cached in the database,
  own pages. Integrated look, template, signature, live badge, later links to orders/clients.
  Larger work.
- **B. mailcow webmail (SOGo) opened from ProMap.** Fast, but a separate program with its own
  look; no ProMap templates/signatures, list and badge only partly. Rejected by the developer.

## Design

### 1. Mail server side (mailcow)

- `promapcargo@rajcicrados.rs` is created on mailcow (system sender, also readable in ProMap
  by administrators who connect it).
- ProMap talks to the mailcow API (`https://mail.rajcicrados.rs/api/v1`, read-write key,
  allowed only from the server itself) to create, enable/disable mailboxes and set passwords.
  The key lives in `api.env` (`Mail__Mailcow__ApiKey`), never in git.
- New mailbox: `ime.prezime.promapcargo@rajcicrados.rs` (Serbian letters to ASCII via the
  existing `TextNormalizer`, collisions get `2`, `3`...), random 24-character password, quota
  1 GB, active.

### 2. System mail (from `promapcargo@rajcicrados.rs`)

- A real `IIdentityEmailSender` over SMTP (mailcow, port 587, STARTTLS), replacing the
  logging one when `Mail:System` is configured. Password reset by e-mail starts working;
  `ForgotPassword` stops telling users to ask the administrator.
- One HTML template (Razor view rendered to string): ProMap header with logo, dark-teal
  colours, white content card, footer with company data from Podešavanja · Podaci firme;
  plain-text alternative always included. Templates: account created / confirm address,
  password reset, mailbox created (sign-in data), generic notice.

### 3. New user flow (Korisnici i pristup)

- The create-user dialog gets: "Napravi ProMap mail (ime.prezime.promapcargo@rajcicrados.rs)"
  (on by default) and the existing e-mail field (the person's own address, optional).
- On create: mailbox on mailcow, connected to the user's ProMap mail automatically (they never
  type its password); if an own address was given, a "Dobrodošli" mail goes there with a
  confirmation link and the first sign-in link (set own ProMap password, no password in mail).
- No own address: the administrator sees, once, the sign-in data and a QR code for the phone
  app; if the user already has the ProMap app, a Poruke message can carry the link.
- Sign-in name: the address the administrator types stays the ProMap login; when no own
  address is given, the new ProMap address becomes the login (builder's call, kept simple).
- Existing users: "Napravi ProMap mail" action per user on the Admin page.
- Removing a mail account in Moj nalog deletes only ProMap's cached copy, never mail on the server.
- Deactivating a user deactivates the mailbox (not deleted; mail kept).

### 4. Mail accounts (Moj nalog · Mail)

- Table `mail_accounts` (user, display name, address, provider preset, IMAP host/port/TLS,
  SMTP host/port/TLS, user name, password encrypted with Data Protection purpose
  `ProMapCargo.Mail.Password.v1`, signature HTML, use template yes/no, is default, active,
  last sync, last error, unread count).
- Presets: ProMap (mailcow), Gmail (app password, with a short how-to), Yahoo, Outlook.com
  (IMAP where allowed), Other (manual IMAP/SMTP). "Proveri vezu" tests IMAP and SMTP before save.
- Signature editor per account (simple formatting, logo/phone from the user and company);
  default ProMap signature filled in.

### 5. Sync (background)

- `MailSyncService` (hosted service): every 2 minutes, at most 2 accounts at a time, per active
  account: folder list, then new/changed messages of Inbox, Sent, Drafts, Trash, Archive by
  IMAP UID (UIDVALIDITY checked; a change re-reads that folder).
- Cached in `mail_folders` and `mail_messages` (account, folder, uid, message-id, from, to, cc,
  subject, date, flags, snippet, size, has attachments). Bodies are fetched when a mail is
  opened and kept (sanitized HTML + text); attachments are streamed from IMAP on download,
  not stored.
- Opening the Mail page or pressing "Osveži" syncs that account at once.
- After a sync the user's unread total goes out over SignalR (`mail-unread`), so the sidebar
  badge updates live; a new mail can also show a toast.
- Errors (wrong password, server down) are stored on the account and shown in Moj nalog and on
  the Mail page; after 5 failures in a row the account pauses until it is edited/tested.

### 6. Mail page (/mail)

- Three columns (wide screens), like Poruke: accounts and folders | list (search, unread
  filter, newest first, paging) | reading pane. Phone width: one column at a time.
- Reading: sanitized HTML shown in a sandboxed frame; remote images blocked until "Prikaži
  slike"; attachments listed with download.
- Actions: odgovori, odgovori svima, prosledi, obriši (to Trash), označi pročitano/nepročitano,
  premesti u arhivu.
- Compose: from (account), to/cc/bcc with suggestions from ProMap users, clients and earlier
  addresses, subject, formatted text, attachments (limit 25 MB total), signature inserted,
  "ProMap šablon" switch; sent through the account's SMTP and saved to its Sent folder.

### 7. Sidebar

- "Mail" under KONTROLA next to Poruke, envelope icon, count badge of unread Inbox mails over
  all the user's accounts (same badge style as Poruke), hidden at 0.

### 8. Permissions and safety

- Every user: own accounts only. A new permission `Mail` (on for all roles by default) lets
  an administrator turn mail off for a role (e.g. drivers).
- Creating mailboxes: Administrator / Master only; audit log entries for account
  add/change/remove and mailbox creation (never the password).
- Sending: rate limit per user (e.g. 60 mails/hour) against abuse of the company domain.

## Left to the builder

Table/column details, exact SignalR wiring, paging size, sanitizer choice, editor component
(must not need a CDN), Razor template structure, presets' host names, retry timings within
the limits above.

## Open for the developer

1. mailcow API: ProMap needs a read-write API key on mailcow, allowed only from the server.
   Setting it means adding it in mailcow's settings and restarting mailcow's web container
   (a few seconds; mail delivery is not interrupted).
