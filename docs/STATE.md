# State: hand-over

Version **0.2.0-dev.6** on `dev` (base 2.0.0-dev.35, graphite accent). Work notes and decisions live in `docs/`; this page is the start of the next session.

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

## Real update test (2026-12-08, stack ui-designer, through the MCP tools)

- A health row in `health.json` and `DOCKER_HEALTH_CONNECT` on the server (the probe goes through the proxy); old image, back to the newest, both guarded and healthy.
- A failing health check: the guard put the old version back by itself (`bad_update`, `way_back`, `rolled_back`) after about 7 minutes. End state as before.
- Learned: 20 minutes between two guarded updates of one stack; `save_stack_version` needs the RUNNING version as its base (`stale_base`); no tool for the update check (catalog off) or for history lines.
- 0.2.0-dev.6 runs on the server. One log line about a missing Kerberos library of Npgsql (harmless, not checked whether older).

## Next: the new interface (owner, 2026-12-08: "Umbau alles go")

- The rules are `docs/UI-RULES.md` in the UI Designer repository (dev); read them first. The owner: the interface is still worse than the old manager; the old manager goes off only when it is not.
- Shell parts are the base's (B1 menu, B3 to B5 settings swap the menu and back at one place, C1 Explorer table, C6 side panel, D2 sticky pill): ask the base thread what it builds and when; do not build them here as stopgaps.
- Order: mockups computer 1440 light and phone 375 dark of every page by A to D (UI Designer, `designer/src/live/`), shown to the owner without waiting, then build page by page on the base's parts. Pictures: 2 per page.

## Open

- The owner adopts the stacks (one by one, or with "Alle übernehmen").
- Two stacks are left out because their `.env` is readable by root only (paperless, another stack). The owner's choice is pending.
- Access tokens stay read only by default until the AI levels in JulOS replace the tool freeing (owner, 2026-12-08).
- Then stop the old manager. It is kept for 14 days; removing it needs the owner's yes.
- Base gaps: a phone-only flag for `Place` (the bottom bar needs it), and `Chips` with counts.

## Tests and known failures

- `DatabaseTests.An_app_gets_its_user_and_its_database_with_the_limits_as_defaults` fails only in an environment without PostgreSQL 18 (environment, not code).
- `EventTests` restart-loop test failed once. Watch it; if it fails again, look for the cause before anything else.

## How to start

- Build and test: see `docs/DEVELOPMENT.md`. Filter the tests to the change.
- Pictures and the walkthrough: `scripts/walkthrough-seed.sql` and `scripts/walkthrough-pages.txt` keep the made-up data in step with the app.
