# State: hand-over

Version **0.2.0-dev.5** on `dev` (merge 8baf22b). Work notes and decisions live in `docs/`; this page is the start of the next session.

## Done

- V1 slices 0 to 9 are built (plan and slices: `docs/V1-BUILD.md`; decisions 57 to 81 in `docs/DECISIONS.md`).
- Messages go through the base's `HubMessages` (decision 78).
- Install door for JulOS (decisions 73, 79; `docs/INSTALL-CONTRACT.md`).
- Updates: the window, the core request file (decision 74; `docs/UPDATES-CONTRACT.md`).
- Phone fixes in 0.2.0-dev.2 and dev.3: stable bottom bar with a `/more` page.
- One-click adopt with exceptions (decision 80) and "Alle übernehmen" (decision 81).

## Running

- On the home server since 2026-12-07, beside the old manager (Dockhand), under the owner's standing yes for docker-app deploys.
- The image was built on the dev machine and loaded over ssh, because GitHub Actions did not start runs. Check this again later.
- The stack file lives in the old manager's stack folder. Backups beside it are kept as `.bak` per version.
- Before anyone syncs that stack in the old manager, the stack repository PR `Juloc/docker#434` must be merged.

## Open

- The owner adopts the stacks (one by one, or with "Alle übernehmen").
- Two stacks are left out because their `.env` is readable by root only (paperless, another stack). The owner's choice is pending.
- MCP access for the dev machine: the token comes from `/settings/access-tokens`, and the owner places it.
- Five real deploys through the app.
- Then stop the old manager. It is kept for 14 days; removing it needs the owner's yes.
- Base gaps: a phone-only flag for `Place` (the bottom bar needs it), and `Chips` with counts.

## Tests and known failures

- `DatabaseTests.An_app_gets_its_user_and_its_database_with_the_limits_as_defaults` fails only in an environment without PostgreSQL 18 (environment, not code).
- `EventTests` restart-loop test failed once. Watch it; if it fails again, look for the cause before anything else.

## How to start

- Build and test: see `docs/DEVELOPMENT.md`. Filter the tests to the change.
- Pictures and the walkthrough: `scripts/walkthrough-seed.sql` and `scripts/walkthrough-pages.txt` keep the made-up data in step with the app.
