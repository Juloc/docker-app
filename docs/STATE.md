# State: hand-over

Version **0.2.1-dev.1** on `dev` (0.2.0 released 2026-12-13) (base 2.0.0, graphite accent). Work notes and decisions live in `docs/`; this page is the start of the next session.

## Stacks UI (branch `stacks-ui`, owner's mockup of 11 Dec 2026)

- Menu is Docker-native (Stacks, Containers, Images, Volumes, Networks, then Updates, Logs, Schedules, History, Databases); `/` leads to `/stacks`. Decisions 110 to 115.
- `/stacks` is one grid for desktop and phone: strip, chips (state and tags), group by tag, rows that fold open (`?open=a,b`), the base's row menu for the "..." (old `?sheet=` addresses lead to the page; decision 135). Code: `Pages/Machine/StacksList.cs`, `StacksList.js`, `Logic/Machine/StackRules.cs`.
- A stack's page opens on its overview (containers, facts); tabs Overview, Compose, Env (editor), Versions, History; its head and the row menu show the same actions (decisions 125, 126). The container's "..." is the same menu, its page is Settings (128), logs are one view (129), the update window is edited on /updates (127), the lists have an Updates chip and no check button (130). Open: C10 (the adopt page) is NOT moved, see docs/USER-TEST-2026-12-12.md.
- The button is the confirmation; only a core stop and any Down ask once. Waits for branch `all-stacks` (`Confirmed`, `OwnOf`, `ForgetStack`); stopgap `DockerAccess.SelfNames`.
- Gone with the old overview: the briefing lines ("needs a look") are on no page now; `BriefingBuild` stays as pure logic. Not done: stack Pull, Down verb, Vergessen, file path in the foot line.

## Done

- V1 slices 0 to 9 are built (plan and slices: `docs/V1-BUILD.md`; decisions 57 to 81 in `docs/DECISIONS.md`).
- Messages go through the base's `HubMessages` (decision 78).
- Install door for JulOS (decisions 73, 79; `docs/INSTALL-CONTRACT.md`).
- Updates: the window, the core request file (decision 74; `docs/UPDATES-CONTRACT.md`).
- Phone fixes in 0.2.0-dev.2 and dev.3: stable bottom bar with a `/more` page.
- One-click adopt with exceptions (decision 80) and "Alle übernehmen" (decision 81).

## Running

- Since 2026-12-13 **0.2.0** runs on the server (image only, no migration since dev.13; way back: the stack file's copy `.bak-0.2.0-dev.13`).
- Since 2026-12-12 0.2.0-dev.12 runs on the server (new Stacks pages; way back: the stack file's copy `.bak-0.2.0-dev.11`); the old manager's stack folder is mounted read only at its own path and named so in `DOCKER_IMPORT_ROOTS`, so the stacks in it are reached in place (decision 101; copy `.bak-import-root`). Live `list_stacks`: 22 stacks, 9 in place, the rest kept or engine only.
- On the home server since 2026-12-07, beside the old manager (Dockhand), under the owner's standing yes for docker-app deploys.
- The image was built on the dev machine and loaded over ssh, because GitHub Actions did not start runs. Check this again later.
- The stack file lives in the old manager's stack folder. Backups beside it are kept as `.bak` per version.
- Before anyone syncs that stack in the old manager, the stack repository PR `Juloc/docker#434` must be merged.

## Real update test (2026-12-08, stack ui-designer, through the MCP tools)

- A health row in `health.json` and `DOCKER_HEALTH_CONNECT` on the server (the probe goes through the proxy); old image, back to the newest, both guarded and healthy.
- A failing health check: the guard put the old version back by itself (`bad_update`, `way_back`, `rolled_back`) after about 7 minutes. End state as before.
- Learned: 20 minutes between two guarded updates of one stack; `save_stack_version` needs the RUNNING version as its base (`stale_base`); no tool for the update check (catalog off) or for history lines.
- 0.2.0-dev.6 ran on the server (0.2.0-dev.7 since 2026-12-09, 0.2.0-dev.8 since 2026-12-10; the way back is the stack file's copy docker-compose.yml.0.2.0-dev.7.bak). One log line about a missing Kerberos library of Npgsql (harmless, not checked whether older).

## The new interface (2026-12-09, by the UI rules A to D)

- Built on base 2.0.0-dev.35 (decisions 82 to 84): the app's settings are areas of the settings menu (group "Docker"); one column and one save in the pill; the More page has the base's list rows; every list is the base's explorer table ("⋯" row menu, side panel on a row click, selection and main action in the pill, all columns in words); stack and container pages have one facts card and the actions in the pill.
- The lists are live by VALUES only, with the base's `Table.Live` (decision 85): cells are set in place by the `CellWatcher`, rows are never redrawn; a changed number of containers shows "List changed - reload".
- Pictures without Docker: `SHOTS_WAIT=25 dev/cloud-shots.sh <folder> <paths>` (fake engine, local PostgreSQL on 5433, Playwright).
- Base gaps (worked around in `Components/ExplorerParts.cs` and `app.css`, to hand to base): `Column` has no width; `TableMenu`/`TablePanel` take only Guid ids and one menu for all rows; the selection form posts; `SettingsGroup` cannot leave out its own save; the foot place cannot be an area; `b-dropdown` is inline; chips row and tab bar trip the overhang check at 375; `.page-back` beside the title on wide (B4).
- Not checked: the walkthrough (no Docker in the cloud), the "⋯" menu and the pill in selection mode with script, Enter in forms with the pill button.

## Test branch: the new stacks list (a living mockup, not for dev)

- `/stacks` is one explorer table (`Pages/Machine/StacksTable.cs`): a row per stack and, folded open by `?open=a,b`, a row per container in the same columns; seven fixed action places (Logs, Terminal, Edit, Restart, Update, Stop or Start, Delete) with `RowAction.Gap`; the right-click menu has the same actions; chips All, Running, Stopped, Notes; the note is the pure `StackHints` (tested).
- Dropped on purpose: the tick boxes and the selection pill of this list (the row actions replace them; `/bulk/stacks` stays), the kind chips (the Kind column says it).
- Stopgaps to hand to the base (CODE-07): the fold (the base's `TableGroup` head has no values under the columns and `Children` are always shown, so the fold is a link and the page gives only open stacks children); seven action places (the base's table knows three to five: `c-act` width in `app.css`); a one-menu-for-all-rows limit (the "⋯" menu of a container row also offers Edit and Update, which lead to its page); the pill of the page is hidden on a wide screen where the same buttons stand in the bar; nine pixel widths in `app.css` because `Column.Width` knows only 128 and 192 px.
- Not checked: the walkthrough, the right-click menu with script, a person who may only read, widths between 640 and 1200 px.
- Owner's four faults of 2026-12-10 (stopgaps, to hand to base, CODE-07): the action pill sits nearer to the bottom edge (`app.css`, last block; the base's 24 px gap on a wide screen is 12 px here); on a phone `/stacks` shows the row's "⋯" (`TableMenu.Button` is true and the seven places hide on a phone, the "⋯" hides from 640 px: base has no phone-only flag) and the fold chevron is 40 px; a container opened from a stack carries `?from=stack`, so its way back leads to the stack (the side menu still marks "Containers" there); `UpdatesPage.js` makes the "Fetch the newest" button busy and the page keeps the result as a notice (`?checked=1`) instead of a toast (base has no busy button).

## Test branch: the containers list and the first page as a briefing (10 Dec, owner's decisions 1, 2, 5, 7, 8 of 9 Dec)

- `/containers` is one explorer table (`Pages/Machine/ContainersTable.cs`): name, image, state, health, uptime, restarts, CPU, RAM and limit, network, disk, address, ports (each a link, a new tab, the first one and "+n"), stack; nine fixed places (Logs, Terminal, Files, View, Edit, Restart, Pause, Stop or Start, Delete) with `RowAction.Gap`, the same in the right-click menu; the bar has search, the chips (with counts) and the buttons of the updates and the clean-up; a click on the name opens the whole page. Pure cells in `Logic/Machine/ContainerCells.cs` (tested). The snapshot now also reads the container's address and memory limit (the inspect it already did) and, from the same `/system/df`, the containers' layers and the build cache.
- Shows "–": network and disk rates and CPU/RAM until the load has been looked at twice (the load is read every minute until a page has asked for it, then every 5 seconds); the address of a stopped or host-network container; the limit of a container without one is "/–".
- Gaps on purpose (owner's decision 2: not built yet): **Files** (no file view of a container) and **Pause** (no engine call for pause and unpause; it needs the verb in `ActionPlan`, the guard and a question page). Their places are empty. **Column hiding by a right click on the head** (decision 1) is not there: the base's table has none (report to the base chief). The tick boxes and the selection pill of this list are gone like on the stacks list (`/bulk/containers` stays).
- `/` is a briefing (`BriefingBuild`, pure, tested): five counters (running, stopped, broken, restarts, updates open), "must be done" (broken now, unseen events with a "Seen" button, failed updates, a stopped container beside a running one, stacks that are not kept) and "risky" (no fixed version, no health check, no memory limit, disk from 80 %, unused images from half a gigabyte), each line with one reason and one button; then the load of the day, the disk by kind, the five biggest users of CPU and RAM and, as a deferred part (`/parts/recent`, to keep three trips), the last six history lines. The machine strip stays; the stacks table left the page.
- **Deviation:** the counter says "Restarts in all" (the engine's restart count since the containers were made), not "24 h": the app keeps no history of restarts. A count of the last 24 hours needs the restarts recorded as events.
- A reference pinned by `@sha256:` is a fixed version now (`StackHints.Floating`), so the family's own containers no longer carry "no fixed version".
- Stopgaps to hand to the base (CODE-07): five number boxes (the base's strip holds four, `.trio.n5`), a list line with one button (`BriefList`), the widths of thirteen columns and the nine places (`app.css`: a column has no width of its own, the state tag is narrower here, `--t-slot` 22 px), a foot line that wraps on a phone.
- `dev/cloud-shots.sh` takes `SHOTS_WARM=<seconds>` (visit every page once first, so the load has two looks; 50 is enough) and `SHOTS_LOCALE=de-DE`.
- Not checked: the walkthrough, the right-click menu with script, a person who may only read (tested by the markup only), widths between 640 and 1300 px (below 1200 px the table drops columns by the base's breakpoints), real Docker (a stopped container's address, a host-network container).
- Look fix of 2026-12-10 (owner: "komplett verbuggt"): all fourteen columns stay, each with a real width and 16 px between cells; when the card is narrower the TABLE scrolls inside the card, the name sticks left and the nine action places right (stopgap in `app.css`, last containers block; base gap: no sticky columns and `.t-explorer .table-wrap` clips; to hand to base, CODE-07). Values: "410 MB / 512 MB", "↓ 26 kB/s ↑ 11 kB/s" (disk with the same arrows), a single "–"; health is a tag in every state ("Keine Prüfung" neutral); the German tag text `state.tag.unhealthy` and `strip.unhealthy` are German now. The sort mark of a right-aligned head stands left of the word (stopgap, base gap). `dev/cloud-shots.sh` takes `SHOTS_WIDE=1` (1920 px) and `SHOTS_SCROLL=1` (a sideways-scrolling table also shown scrolled).

## Test branch: live logs and the place "Logs" (10 Dec, owner's decision 10 of 9 Dec, decision 86)

- `/logs` (menu place after Containers; on a phone under "More") is a container chooser and the live log of that container, with the terminal link beside it for a person who may write; the Logs tab of a container uses the same part. Lines come as the event `log` (`LiveHub.PublishLog`), follow only at the end, Pause counts the waiting lines, search filters in the page, the times switch is remembered, Download is a plain link to `/api/logs/{name}/download` (the last up to 10000 lines, `text/plain` attachment).
- The log is the base's `LiveLog` (base decision 447; the app's stopgap is gone). The raw door of the download (`LogDoors`) is the app's; the base may offer one for a text attachment. Gaps of the base's part: no marker of the last line, so a line published between the page's first paint and the stream's opening is missed (never doubled); the clock of a line is UTC because the stream knows the language, not the zone.
- Changed behaviour: the container's Logs tab no longer redraws a region and has no `?q=` in its address (the search is in the part, in the page); the part `/parts/containers/{name}/logs` is gone. A feed of a person who may write has its own stream `/api/live/logs-all/{name}`.
- `dev/fake_docker.py` writes a line every second per followed log when `FAKE_DOCKER_TICK=1` (a few warnings and errors), for the pictures and a look in the browser.
- Not checked: a real Docker (a container that writes much, a log of 10000 lines), the right-click menu, a person who may only read (the app has no such role: tested with a member who has no permission), widths between 640 and 1200 px.

- Live lists (base decision 446), gaps of the base's part: a cell is plain text (no markup: "used / limit" and "down / up" are one text, a tag has the state's own icon), `PublishCell` is per topic and the text is in the topic's language (so the app has a topic per list and language and a worker), a listener keeps 64 events (the worker sends in pieces of 40), no row that comes or goes (the app keeps a small notice). The note column of the stacks list stays static (it needs the database and the update scan).

## Test branch: networks, pause, the settings tab and logs of several containers (10 Dec, owner's decisions 2, 10, 11 of 9 Dec; decisions 87 to 90)

- **Networks (87):** `/networks` (place after Volumes, under "More" on a phone): explorer table with Name, Art, Adressbereich, Container, which ones ("+N" is the full list on the network's page), Zugang tag, a short explanation on top; `/networks/{name}` lists its containers as links; make (`/networks/new`: name, internal) and delete (question page) are jobs like the images' (history `network.create/remove`). Delete is refused for bridge/host/none, one with containers, a protected one. Tools: `list_networks` (read), `create_network`, `remove_network` (dangerous). A network is read live at each visit (not in the snapshot).
- **Pause (88):** "Pause" and "Weiter" for a container (engine verbs, guard, question page, history like stop); the state tag is "Pausiert" (was "Angehalten" in German: renamed). Tools `pause_container`/`unpause_container` have no Undo (the base contract needs a service of one id).
- **Settings tab (89):** tab "Umgebung" on `/stacks/{name}/edit` (`?tab=env`): Name / Wert / actions from the `.env` of the running version; a secret-looking name is dots, "zeigen" opens that one name (`&show=NAME`); add, change, remove and "make the file" are small pages; each is the next version, rolled out like a file edit. A value is in the sealed version only (note and history say `env:add NAME`). Not tools (`[NoTool]`). A file with a multi-line value is text only.
- **Logs of several containers (90):** `/logs?c=a&c=b` (check boxes, up to 8): last lines merged by time with "name | " in front; not followed live (one container is live as before).
- `dev/cloud-shots.sh`: `SHOTS_ADOPT=shop` takes that stack over first, `SHOTS_ENV=1` also makes its `.env` with two made-up variables (the roll-out makes it slow: about 4 minutes).
- Base gaps to hand over (CODE-07): `LogLine` has no source field (a coloured name prefix column is not possible, the name is plain text in the line); `LiveLog` follows one stream only (a merged live view needs it); `DenseTable` (stopgap) hides its action cell on a phone, so the env rows carry their actions in the phone line.
- Not checked: a real Docker (real networks with many containers, a real `.env` with comments and quotes in the wild, a pause of a container with a health check), the right-click menus, widths between 640 and 1200 px, the env pages without script in a browser (tested by posts only), a person who may only read, `base/tools/check.sh` (not run here: no browser for its walkthrough; `dotnet test` was: only the known PostgreSQL 18 test fails).

## Test branch: schedules "Zeitpläne" and the networks fix (10 Dec, owner's decision 11 of 9 Dec; decision 91)

- `/schedules` (menu place after Updates, under "More" on a phone): explorer table What / When (plain words) / Last run / Next run / State, a schedule's page with its last runs, a form (name, task, stack or container, how often, weekday or day, time), questions for run now and delete, pause and resume as one post. Kinds: clean up unused images (never volumes), look for updates, restart a stack, restart a container, install the updates of a stack (the update window's path: copy, guard, way back; no new major version, only auto-update stacks). Nothing is left out. Details and reasons: decision 91.
- The clock is `ScheduleWatcher` (every minute) and `ScheduleDesk`; runs are rows of `schedule_runs` (the last 50 of each); the history line says "Zeitplan: <name>" (`who_kind` `schedule`, also as author of a stack version). A run that is late by at most an hour is made up, a later one is skipped. A failed run is a message to the administrators. The time zone is the base's installation zone (`Zones.Default`, unset means UTC): the owner sets it in the settings; no zone is in the code.
- Tools: `list_schedules`, `run_schedule`, `set_schedule_paused`, `delete_schedule` (dangerous). A model cannot make or change a schedule.
- Fix: on `/networks` "New network" stood twice (bar and pill); only the pill now.
- Pictures: `SHOTS_LOCALE=de-DE SHOTS_WAIT=25 SHOTS_WARM=20 dev/cloud-shots.sh <folder> /schedules <schedule page> /networks`; the six schedules and their runs are in `scripts/walkthrough-seed.sql` (times computed from now), the pages in `scripts/walkthrough-pages.txt`.
- Not checked: a real Docker (a real restart or clean-up at night, a long update through the guard), a real change of the clocks on the server (only the pure rule is tested), the right-click and "⋯" menus with script, a person who may only read (the app has no such role; markup only), widths between 640 and 1200 px, `base/tools/check.sh` (no browser for its walkthrough here), the zone setting of the base (only UTC was run).

## All stacks without an adopt step (branch `all-stacks`, 11 Dec; decisions 100 to 104)

- Guard (`Logic/Machine/Guard.cs`): a person's click on the core asks once (`confirm_core`), on the app itself only restart; down and forget always ask; tools keep `protected`. A question comes back before a job is made.
- `list_stacks` lists every Compose project with kept, state, files and `reach` (`kept`, `in_place`, `engine_only`). In place needs an import root with equal paths, for example `DOCKER_IMPORT_ROOTS=/opt/stacks=/opt/stacks`.
- Services (no tool): `PullStack`, `DownStack`, `UpdateStackByPerson`, `ForgetStack`, input `StackCallInput(Stack, Confirmed)`; `StartAction` has `Confirmed`. `AdoptDesk.TakeOverForEditAsync` is for the edit path.
- Waiting for the UI (not built): the question page for `confirm_core`, `confirm_down` and `confirm_forget`; buttons for core stacks (the pages still hide them via `Shielded`); pull, update, down and forget buttons on a stack page; reach and kept in the stacks list; a message for `file_unreachable`; the first-edit call of `TakeOverForEditAsync`.
- Not changed: volumes, networks and clean-up still refuse the core.

## Open

- The owner adopts the stacks (one by one, or with "Alle übernehmen").
- Two stacks are left out because their `.env` is readable by root only (paperless, another stack). Owner (13 Dec, via the coordinator): the app should get root access; the chief asked him in his own chat to choose between a short read-only helper container (recommended) and the whole app as root. Waits for his own answer.
- Caddy's `store/install.json` is accepted since 0.2.1-dev.1 (decision 139; told to the caddy chief). Not deployed: the server runs 0.2.0; deploy 0.2.1-dev.x before the store takes Caddy over (migration 012 adds `stacks.own_networks`). A fresh install of Caddy refuses with `net_unknown` by design.
- `ImageCleanupTests.A_removal_is_refused_...` fails now and then in the full test run (twice on 13 Dec), never alone (6 of 6 green): a timing between tests; find the cause.
- The update page's state tag "A person decides" is cut off at 1440 px (look, small).
- Access tokens stay read only by default until the AI levels in JulOS replace the tool freeing (owner, 2026-12-08).
- The old manager (Dockhand) keeps running for now (owner, 13 Dec: "Vorerst weiterlaufen"); no stop date.
- A one-click install refuses an app whose project already runs here by hand (decision 105): the owner adopts it instead of installing it.
- Base gaps: a phone-only flag for `Place` (the bottom bar needs it), and `Chips` with counts.

## Tests and known failures

- `DatabaseTests.An_app_gets_its_user_and_its_database_with_the_limits_as_defaults` fails only in an environment without PostgreSQL 18 (environment, not code).
- `EventTests` restart-loop test failed once. Watch it; if it fails again, look for the cause before anything else.

## How to start

- Build and test: see `docs/DEVELOPMENT.md`. Filter the tests to the change.
- Pictures and the walkthrough: `scripts/walkthrough-seed.sql` and `scripts/walkthrough-pages.txt` keep the made-up data in step with the app.
