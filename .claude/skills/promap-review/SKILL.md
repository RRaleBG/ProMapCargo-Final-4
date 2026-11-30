---
name: promap-review
description: How to audit ProMap Cargo and report to the developer - what to check (server, web, MAUI, navigation, search, security, data), how to prove a finding, and how to write the Serbian report and update TODO.md. Use when asked to "proveri", "evaluiraj", "pregledaj", "nađi bagove" or for any review of this repository.
---

# Reviewing ProMap Cargo

## Before

1. Read `TODO.md` (repo root): known open items, decisions pending, what was verified. Do not report
   an item already there as new; say if its state changed.
2. `git status` and `git log --oneline -10`: uncommitted work belongs to the developer. Never revert,
   reformat or commit it.
3. Load the area skills you need: `promap-dotnet`, `promap-maui`, `promap-navigation`, `promap-search`,
   `promap-routing`, `promap-web-maps`.

## What to check

- Server: `dotnet build ProMapCargo.Api.csproj` (0 warnings), `dotnet test Tests/ProMapCargo.Tests`,
  authorization of new endpoints (role that must and must not pass), company scoping, CSRF, rate limits,
  `{ code, message }` errors, migrations only adding what is needed.
- Web: pages at 1500/390 px, console errors, money/time formatting, Serbian text (no English leftovers).
- App: threading (UI changes on the main thread), `SafeUi` around commands, GPS holders released,
  queues' drop rules, Serbian text, `dotnet build ProMapCargo.Mobile -f net10.0-android`.
- Navigation and search: reproduce on real packages with a throwaway console (outside the repo,
  read-only) - see `promap-navigation` and `promap-search` for the queries and routes to try.
- Security list S1-S16 in TODO; secrets never in git; `.env`, keys, `settings.local.json` not committed.

## Proving a finding

Each finding has: where (`file:line`), what happens (concrete input -> wrong result), how it was seen
(test output, probe output, log, screenshot) or "read from the code only", and the proposed fix with
its cost and whether it touches road data, the API contract or the DB schema.

## Reporting (in Serbian)

- Start with the answer: what is broken, ordered by impact for a driver on the road.
- Separate: fixed now (only if asked) / found, waiting for a go-ahead / needs a decision / verified OK.
- Say plainly what was only compiled or read and what was seen running.
- Ask before any change that was not requested (the developer is firm on this).

## After

Update `TODO.md`: change "Last review", add a dated section with `- [ ]` items (what, where, proposed fix)
and `- [x]` for what was done, in the file's existing style. Do not save review results to memory.
