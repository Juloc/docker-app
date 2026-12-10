# State: hand-over

Version **0.2.0-dev.7** on `dev` (base 2.0.0-dev.35; the test branch `claude/project-thread-gqkph5` is on base 2.0.0-dev.47, graphite accent). Work notes and decisions live in `docs/`; this page is the start of the next session.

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
- 0.2.0-dev.6 ran on the server (0.2.0-dev.7 since 2026-12-09). One log line about a missing Kerberos library of Npgsql (harmless, not checked whether older).

## The new interface (2026-12-09, by the UI rules A to D)

- Built on base 2.0.0-dev.35 (decisions 82 to 84): the app's settings are areas of the settings menu (group "Docker"); one column and one save in the pill; the More page has the base's list rows; every list is the base's explorer table ("⋯" row menu, side panel on a row click, selection and main action in the pill, all columns in words); stack and container pages have one facts card and the actions in the pill.
- The lists are no longer live (a redraw would lose ticks and search; decision 83). The overview stays live.
- Pictures without Docker: `SHOTS_WAIT=25 dev/cloud-shots.sh <folder> <paths>` (fake engine, local PostgreSQL on 5433, Playwright).
- Base gaps (worked around in `Components/ExplorerParts.cs` and `app.css`, to hand to base): `Column` has no width; `TableMenu`/`TablePanel` take only Guid ids and one menu for all rows; the selection form posts; no live explorer table; `SettingsGroup` cannot leave out its own save; the foot place cannot be an area; `b-dropdown` is inline; chips row and tab bar trip the overhang check at 375; `.page-back` beside the title on wide (B4).
- Not checked: the walkthrough (no Docker in the cloud), the "⋯" menu and the pill in selection mode with script, Enter in forms with the pill button.

## Test branch: the new stacks list (a living mockup, not for dev)

- `/stacks` is one explorer table (`Pages/Machine/StacksTable.cs`): a row per stack and, folded open by `?open=a,b`, a row per container in the same columns; seven fixed action places (Logs, Terminal, Edit, Restart, Update, Stop or Start, Delete) with `RowAction.Gap`; the right-click menu has the same actions; chips All, Running, Stopped, Notes; the note is the pure `StackHints` (tested).
- Dropped on purpose: the tick boxes and the selection pill of this list (the row actions replace them; `/bulk/stacks` stays), the kind chips (the Kind column says it).
- Stopgaps to hand to the base (CODE-07): the fold (the base's `TableGroup` head has no values under the columns and `Children` are always shown, so the fold is a link and the page gives only open stacks children); seven action places (the base's table knows three to five: `c-act` width in `app.css`); a one-menu-for-all-rows limit (the "⋯" menu of a container row also offers Edit and Update, which lead to its page); the pill of the page is hidden on a wide screen where the same buttons stand in the bar; nine pixel widths in `app.css` because `Column.Width` knows only 128 and 192 px.
- Not checked: the walkthrough, the right-click menu with script, a person who may only read, widths between 640 and 1200 px.
- Owner's four faults of 2026-12-10 (stopgaps, to hand to base, CODE-07): the action pill sits nearer to the bottom edge (`app.css`, last block; the base's 24 px gap on a wide screen is 12 px here); on a phone `/stacks` shows the row's "⋯" (`TableMenu.Button` is true and the seven places hide on a phone, the "⋯" hides from 640 px: base has no phone-only flag) and the fold chevron is 40 px; a container opened from a stack carries `?from=stack`, so its way back leads to the stack (the side menu still marks "Containers" there); `UpdatesPage.js` makes the "Fetch the newest" button busy and the page keeps the result as a notice (`?checked=1`) instead of a toast (base has no busy button).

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
