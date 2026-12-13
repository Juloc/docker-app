# V1: how it is built (plan of the chief, 2026-12-07)

The owner's decisions are DECISIONS 49 to 64 and [CONCEPT-FULL-CONTROL.md](CONCEPT-FULL-CONTROL.md). The agreed look is the third round of the mockups in the
ui-designer repository (`designer/src/live/docker-v1/`, branch `claude/project-thread-gqkph5`): dense on a computer, no dividing lines (every second row tinted),
the state as a soft tag with its icon, buttons in every row and a tick box for several rows. The phone keeps the kit's look. The menu (owner, card of 2026-12-07,
"Menü nach Dingen"): Overview, Stacks, Containers, Images, Volumes, Updates, History; at the foot Databases and Settings.

Each slice is one branch off `dev`, built by a Sonnet build chat, reviewed by the chief (Opus), merged into `dev` when the build and the tests are green
(owner, card of 2026-12-07). Nothing is released or deployed.

## The shape after slice 0

```
app container (root with DAC_OVERRIDE only, decision 140; before: user 10020 in the docker group)
 ├─ Integrations/Docker/DockerEngine   Engine API over /var/run/docker.sock (HttpClient with a unix-socket ConnectCallback; API version pinned, checked at start)
 ├─ Integrations/Docker/ComposeCli     `docker compose` as a child process: an argument list, never a shell line; time limits; output into the job
 ├─ Logic/Stacks/ComposeCheck          pure: what a Compose file may do (the deployer's lint and the filter's refusals, moved to C#)
 ├─ Logic/Stacks/StackFiles            a version -> /data/stacks/<name>/compose.yml + .env (0600), written before every compose call
 ├─ Workers/                           MachineWatcher, LoadWatcher (unchanged roles), later EventWatcher (slice 7), UpdateWindow (slice 6)
 └─ Migrations/ (set "app")            stacks, stack_versions, history, copies (shared PostgreSQL, the app's own database)
```

- **The image** gets the Docker CLI and the Compose plugin from the official images, exactly as `deployer/Dockerfile` does today (versions looked up live
  when the slice is built, C-17); the build stops if `docker compose config --no-env-resolution` is missing.
- **The socket** is mounted read-write into the app; the app reaches it as root (decision 140; before: the stack file added the machine's docker group). `DOCKER_HOST` may point elsewhere for tests.
- **Names** that reach Docker match `^[A-Za-z0-9][A-Za-z0-9_.-]{0,127}\z` (the filter's pattern, kept); no text of a person becomes a command or a URL part unescaped.
- **What goes:** `filter/`, `deployer/`, `FilterClient`, `DeployClient`, the sidecars in `docker-compose.yml` and `deploy/stack/`, their CI steps and images.
  What of their logic is worth keeping moves to C# with its tests: the compose lint (deployer), the protected list (core stacks), the log cap and rate limit
  (filter), the guard mode of an update (deployer: health check, way back).
- **Tests** run against `FakeEngine` (tests/): a small HTTP server on a unix socket that answers the Engine API calls the app makes, from fixtures; and a
  `FakeCompose` script put on `PATH` that records its arguments. No real Docker in CI.

## Tables (slice 0 makes them, later slices fill them)

| Table | Holds |
|---|---|
| `stacks` | id, name (unique), kind (`family`, `foreign`, `core`), adopted_at, current_version, auto_update (default true, decision 60), address, database |
| `stack_versions` | stack_id, version (1, 2, ...), compose text, env sealed with the base's `SecretBox`, note, author kind (`person`, `ai`, `window`, `adopt`) and id, chat, image digests, created_at |
| `history` | every action and Docker event: at, who (person, AI with chat, update window, Docker), action, stack, target, result, copy id, undo state |
| `copies` | kind (`volume`, `stack`, `database`), target, path in the backup folder, size, created_at, expires_at (7 days, decision 62), removed_at |

Every statement names the stack or the person as DATA-03 asks; the app is a single-owner tool, so rows belong to the machine and the permission
(`docker.read`, `docker.write`) is the owner check. Secrets of a stack never leave the server unmasked (shown as dots, changed by a new value).

## Slices

| # | Slice | Done when |
|---|---|---|
| 0 | One container: DockerEngine + ComposeCli + ComposeCheck in C#, filter and deployer gone, tables, today's pages and actions work on the new client. **0a done (2026-12-07):** DockerEngine and the protection rules in C#, `filter/` gone ([DECISIONS 65](DECISIONS.md)); **0b done (2026-12-07):** `ComposeCli`, `ComposeCheck`, the tables `stacks`, `stack_versions`, `history`, `copies`, and the deploy tools and their guard in C#, `deployer/` gone ([DECISIONS 66](DECISIONS.md)); the image builds were not tried (no Docker daemon) | build and tests green, `filter/` and `deployer/` removed, the image builds with the CLI |
| 1 | **1a done (2026-12-07):** the overview, the stacks and a stack in the agreed look (below); **1b done (2026-12-07):** containers, container, images, volumes (history waits for slice 3, which writes it), the step-up gone from the actions ([DECISIONS 67](DECISIONS.md)). See: overview dashboard, stacks, stack, containers, container (settings masked, logs live, load with 24 h history), images, volumes (read only) in the agreed look | every page of the mockup's read side, page budgets green |
| 2 | Adopt: find running Compose projects, show the file, take one over with a click (version 1 of the stack) | the list and the take-over with a test per refusal |
| 3 | **3a done (2026-12-07, [DECISIONS](DECISIONS.md) 69):** copy, delete volume, restore, remove container, history; 3b left. Act with a copy: restart, stop, start, remove container; pull and remove image; delete volume with its copy; clean-up with preview; history with undo | each action writes history and, where something is lost, a copy first |
| 3c | **3c done (2026-12-07, [DECISIONS 71](DECISIONS.md)):** exceptions per stack, so caddy, julos and the docker app's own stack pass the check | a take-over of a caddy-like stack works after the grants and refuses again after a removal |
| 4 | **4 done (2026-12-07, [DECISIONS 72](DECISIONS.md)):** edit and versions: form plus text, check, difference, save as a new version and roll out, put back any version as a new one | round trip form -> text -> form loses nothing |
| 5 | **5 done (2026-12-07, [DECISIONS 73](DECISIONS.md), [INSTALL-CONTRACT](INSTALL-CONTRACT.md)):** Install: the call from the JulOS store, database on the shared server, progress, address proposal to Caddy; add a foreign program with check and AI review | a family app and a foreign program installed against the fakes |
| 6 | **6 done (2026-12-07, [DECISIONS 74](DECISIONS.md), [UPDATES-CONTRACT](UPDATES-CONTRACT.md)):** Updates: registry check with notes, "fetch newest", the update window for everything with copy, health check and way back; the core through the machine's core program; waits a night while JulOS is in use (decision 63) | an update and a failed update taken back, against the fakes |
| 7 | **7 done (2026-12-07, [DECISIONS 75](DECISIONS.md)):** Events and messages: Docker events (crash, out of memory, unhealthy, restart loop) into history and "needs a look"; the messages go through the base's `HubMessages` (outbox in the same transaction, [DECISIONS 78](DECISIONS.md)) | a crash, an out-of-memory kill, an own stop that is no alarm, a restart loop, a lost stream, against the fakes |
| 8 | **8 done (2026-12-07, [DECISIONS 76](DECISIONS.md)):** AI access: every tool through the base's tool door with the three levels ("only this time" = the hub's approved statement, "for this chat" = mode `chat`, "auto" = the person's freed tool); two tools are dangerous; the table of every tool and every `[NoTool]` is in the "Slice 8" section | the tool door answers, refusals tested (`ToolDoorTests`) |
| 9 | **9 done (2026-12-07, [DECISIONS 77](DECISIONS.md)):** Terminal: a live exec session in a container's tab "Terminal" (a base Workspace page; output by the live stream, input by POST), recorded for 7 days with a read-only page; an AI may open one itself (routine, recorded, the owner told) | `TerminalTests` against the fake engine's echo shell |
| 10 | The move: every running stack adopted, five real deploys, Dockhand stopped 14 days, then removed with the owner's yes | on the machine, with the owner |

Parts the base lacks (dense table mode, code editor, difference view, log view, sparkline, state tag): built in `Components/` as stopgaps marked for the base
(CODE-07) and told to the base chief chat.


## Slice 1a: what was built, and what is left

Built: the places `/` (Overview), `/stacks` and `/updates`, the overview as the mockup's dashboard, the list of the stacks with a search and the kinds Family, Foreign and Core in the address (no script needed), and the page of a stack (the containers with their buttons, its volumes, its address, database and version, the last lines of a log as a `Deferred` of 320 px). One service reads each page (`ReadOverview`, `ReadStackDetail`: the last look at the machine and at the load from memory, one read of the table of stacks), so a page makes one service call and two trips (budget 3 and 3).

- **The day of the load** is a ring in memory (`LoadHistory`: 1440 points, one per minute and series: CPU, memory, disk, network). A restart of the app empties it; the panels say so while the day is not full. Nothing is written to the database (a table can come with the history of slice 3 if it is wanted).
- **The status strip** leaves out what is not known: uptime, last copy and update window (no data yet), the disk when the data folder is not the Docker disk (`DOCKER_DISK_PATH`). The images and the volumes are counted every five minutes (Docker's disk count is slow).
- **A stack's kind** is the table's (`family`, `foreign`, `core`) once it is taken over; before that "family" for what the family made itself, "core" for `DOCKER_PROTECTED` and the app's own project, "foreign" for the rest. The buttons of a row stay out for the core, the app's own project and the family's loose containers.
- **Stopgaps for the base** (`Components/DenseParts.cs`, each marked CODE-07): `DenseTable`, `StateTag`, `UpdateHint`, `RowActions`, `StatusStrip`, `LoadPanel`, `LookList`; styles in `Assets/app.css` (the desktop block from 1024 px, the two-line row under 600 px, no dividing lines).
- **Left for later slices:** the tick boxes and the bar of chosen rows (slice 3: no service acts on several stacks yet); the ports of a container (the engine records do not carry them yet); the tabs Edit, Versions and History of a stack (slices 3 and 4: only the tab that exists is shown); the "not yet taken over" banner (slice 2); the menu places Containers, Images, Volumes and History (slice 1b and later: no empty pages).

## Slice 1b: what was built, and what is left

Built: `/containers` (all shown containers; chips All, Running, Stopped, Needs a look and a search in the address; the table is a live region), `/containers/<name>` with the tabs Overview, Logs, Settings and Load as real links (`?tab=`), `/images` and `/volumes` (read only, with a search), the question pages `/stacks/<name>/confirm/<verb>` and `/containers/<name>/confirm/<verb>`, and the old address `/container/<name>`, which leads on. The menu is Overview, Stacks, Containers, Images, Volumes, Updates & Backups, and at the foot Databases and Settings. One service reads each page (`ReadContainers`, `ReadContainer`, `ReadImages`, `ReadVolumes`): a page makes one service call and no trip to the database (budget 3 and 3).

- **Settings never carry a value.** `EngineParse.Details` keeps the NAMES of the environment only (the part before the first `=`), so no value is in memory or on the wire to the browser; the tab shows every name with dots. The health check's command is shown (it is the container's own, a secret in it is the program's choice); a command line and the labels other than Compose's are not read.
- **The log** is the existing `LogFeed` (two followers at most, DECISIONS 36) as a live region with the lines at load, so without script the page is the last 200 lines in a box of a fixed height and with script it follows; the newest line is on top, so nothing needs scrolling. A word in the address (`?tab=logs&q=`) keeps the lines that hold it. The level column is guessed from the line (upper-case ERROR, WARN, `level=error`, the error stream); a program that writes no level shows none. "Pause", "Download" and the level chips of the mockup are left out (script only).
- **Load of one container:** the numbers of the moment and the ten minutes of CPU that slice 1a keeps in memory (`LoadView`), not a 24 hour history per container: the history of the machine is the overview's; a per container ring would be 1440 points per container and series, which costs memory for little. The tab says so.
- **Images and volumes** come from the five-minute count of the status strip (Docker's disk count is slow); the page says when it was counted. Used by: the containers whose image id or mounted volume matches. A volume's stack is what Compose recorded on it, else the stack of a container that mounts it.
- **Visible containers** are still those with a family label or a Compose project (decision 39); a container with neither is not shown, here too.
- **Left for later:** the terminal button (slice 9), remove container, pull and remove image, delete volume (slice 3), History (slice 3 writes it).


## Slice 2: what was built, and what is left

- **Done (2026-12-07):** `/adopt` (the list) and `/adopt/<project>` (file with line numbers, the check, kind with a proposal, a note, "Take over"), the banner on the overview, the chip "Not taken over" on Stacks and the link on a stack page; the services `ListAdoptable` (tool), `ReadAdoptable`, `AdoptStack` (decision 68).
- **Left:** a core stack passes the check only with the exceptions of slice 3c (decision 71); the YAML of a rebuilt file was not run against a real Compose; the import mount was not tried on a real host.


## Slice 3a: what was built, and what is left

- **Done (2026-12-07):** copies of volumes by a helper container (decision 69), delete volume with its copy, restore (the undo), remove a stopped container, the history `/history` (chips All, Actions, Errors, cursor paging, the undo link while it can be done) and a Verlauf tab on a stack, the setting `copies.keepDays` at `/settings/copies`, the expiry worker, the 80 % warning, the questions `/volumes/<name>/confirm/delete`, `/containers/<name>/confirm/remove` and `/copies/<id>/restore` (no script needed), tools `remove_container`, `delete_volume`, `restore_volume_copy`. Start, stop and restart now write history lines too. The stack file mounts the backup folder at `/backup` (placeholder host path).
- **Left for slice 3b:** pull and remove an image, the clean-up with its preview, a copy of a database stack (`copies.kind` allows `stack` and `database`; only `volume` is written), the "only this time" and "auto" modes of the tools (slice 8).
- **Not tried:** the helper against a real Docker (the tests run a stand-in engine; the busybox image was never pulled by this code on a machine), the write rights of the app's user on the host's backup folder (the helper writes as root; the app deletes the files after the days are over), the disk numbers on a real host.


## Slice 3b: what was built, and what is left

- **Done (2026-12-07):** pull an image and remove an unused one (page, question, tools `PullImage`, `RemoveImage`), the clean-up page `/cleanup` with its preview and one job (decision 70), choosing several on five lists with a bar and a question that works without script (`Ticks.js` keeps ticks through live redraws), the copy of a volume without deleting it (`CopyVolume`), the texts, the tool texts and the tests (`ImageCleanupTests`).
- **Left:** a copy of a database stack, the "only this time" and "auto" modes of the tools (slice 8), "select all" without script (the header box shows only with script).
- **Not tried:** a real Docker (a real pull, a real prune, a real copy; the tests run a stand-in engine), the ticks script in a real browser, the pictures at 375 px and wide (no Docker here for the walkthrough); a GET form with 50 names is about 7 KB of address.


## Slice 3c: what was built, and what is left

- **Done (2026-12-07):** the table `stack_exceptions` (`003_stack_exceptions.sql`), `StackException` and `NewException` (the checks of a grant), `HostPath` (plain paths, links), `ComposeCheck` with the grants as input and `CheckResult.Allowed`, `ExceptionStore`, the services `ReadExceptions`, `GrantException`, `RemoveException` (owner in the browser only, `[NoTool]`, a history line each), the tab "Exceptions" of a stack, the question pages `/stacks/<name>/exceptions/new` and `/stacks/<name>/exceptions/<id>/remove`, the button "Allow as an exception" on every grantable refusal of `/adopt/<project>`, the grants read by the take-over and by every deploy check, the texts, `ExceptionTests` and the walkthrough pages and rows.
- **Left:** (the button on the edit page came with slice 4); the dev container's `socket` exception is used when it is installed (slice 5); an exception cannot yet be edited, only taken back and allowed again.
- **Not tried:** a real take-over of caddy, julos or the docker app's stack on the machine; the pages in a browser at 375 px and wide (no Docker here for the walkthrough); a symbolic link of the HOST is not followed (the container cannot see it), which decision 71 says.


## Slice 4: what was built, and what is left

- **Done (2026-12-07):** `ComposeModel` (pure: the form of a Compose file, edits as line patches, `text_only` with a reason) and `LineDiff` (pure: lines, hunks with three lines around, a cheap fallback over four million cells); `DeployDesk.PreviewAsync`, `SaveAsync`, `RestoreAsync`, `FormToTextAsync` (`DeployDesk.Edit.cs`, the one `CheckFileAsync` now behind `RenderAsync` too) and `RollOutAsync` (guarded for a stack with a health row, else plain); the services `ReadStackVersions`, `ReadStackVersion`, `ReadStackFile`, `PreviewStackText`, `PreviewStackForm`, `SaveStackVersion`, `RestoreStackVersion` (`Service/Versions/`); the pages `/stacks/<name>/edit` (Form and Text), the tab `?tab=versions`, `/stacks/<name>/versions/<n>` and `/stacks/<name>/versions/<n>/restore`; the stopgap `DiffBox` (marked for the base); the button "Allow as an exception" on the review leads back with `from=edit`; the texts in German and English, four tool texts, `ComposeModelTests` (round trip, edits, refusals), `VersionTests` (preview, save, refusal, stale base, guard, put back, tools, pages and budgets), the walkthrough rows and pages. Base 2.0.0-dev.15 was synced first and the app's stopgap state tag is the base's `StateTag` (KIT-05; a tag with a count still writes its own badge, `StackTags`).
- **Left:** the health check of a service in the form (it stays in the text; decision 58 names it); the `.env` settings are not edited here (a page of their own: names listed, values only by new value); rows that grow without script (the form has one box per list, a line each); the draft is lost when "Allow as an exception" leads away and back (a file does not fit an address); a core stack can be edited only with a health row (guard first); no "edit" of a single container (priority 3).
- **Not tried:** a real Compose (the tests answer `config` from a stand-in, so the parser is checked against hand-written files, not against what a real editor produced); the pages in a browser at 375 px and wide, light and dark (no Docker here for the walkthrough, which also did not run); the long text box with a very large file; the difference of a file near the limit (262144 characters).

## Slice 5: what was built, and what is left

- **Done (2026-12-07):** the install door `/api/install/v1` (connect scope `install`), `InstallDesk` (the job, rollback, uninstall, questions), `CaddyClient` and the sealed Caddy key (`/settings/caddy`, migration 004), the catalog's `install` block, the pages `/install`, `/install/<app>` (confirm: name, home or internet, Caddy sign-in only for internet), `/installs/<id>` (progress, live) and `/answer`, `/foreign/add` (check, AI review through `HubAi` without values, save and roll out), `/stacks/<name>/uninstall`; ten tests against the stand-ins (a family app with database and address, no Caddy, a failure that is taken back, a database with a table that is kept, the exception question, a foreign program, the AI step without AI, uninstall, refusals, the catalog reader); contract in `docs/INSTALL-CONTRACT.md`.
- **Left:** the door over HTTP with a real connect key is not tested end to end (the services and the job are); a retry after a kept database (the name is taken: `db_exists`) is a manual clean-up; the guard checkbox of the confirm page is always shown without script; a foreign program has no address and no exception grant on its page (grant it on the stack's exceptions tab afterwards); the job lives in memory, so a restart of the docker app during an install leaves the history line "interrupted" and whatever was made (look at `/stacks` and `/databases`); the Caddy side (`/api/apps/v1`) is the other app's to build to this contract.
- **Not tried:** a real Docker, a real Caddy, a real hub AI; the pages in a browser at 375 px and wide, light and dark (the walkthrough did not run: no Docker here); a certificate that takes minutes.

- **Added (2026-12-07, decision 79):** the four wishes of JulOS's move: the proposal door `GET /proposal/{app}`, `hubLink` on `POST /installs` (`install.json` through the helper container, step `link`), `answerHref` in the job view, and `replace` (the steps `catalog`, `stack`, `start`, `address`; `/install/<app>/replace` on the page). Tested with the stand-ins (`InstallTests`). **Not tried:** the file's reading by a real app of the base (the format is the base's `InstallRules.Read`; checked by eye, not run), a real volume's ownership for the user 10020, Compose taking the volume made ahead of its first `up` as its own (the labels are the ones Compose sets), a Compose file that names its volume with an explicit `name:` (then `data_volume` is wrong), the door over HTTP with a connect key.

## Slice 6: what was built, and what is left

- **Done (2026-12-07):** the check (`UpdateScanner`: family apps against the catalog by the running fingerprint, with the catalog's optional `notes` per version; foreign programs through `RegistryClient`, the v2 API with an anonymous token, bounded, no redirects, cached, at most 200 calls a check; the newest tag of the same shape, another major version marked and left to a person, a moved tag by its fingerprint); `/updates` (dense list, one row per image, current -> new, notes or the release page of a `ghcr.io` image, the state tag, "Jetzt aktualisieren", choosing several through the batch bar, "Neueste holen", the lately done list, the window's next start); `UpdateDesk` (a copy of every volume first, a stack with a database stopped for it, the guarded update of `DeployDesk` or the plain one, the way back, one history line `update.run` for the whole); `UpdateRunner` and the worker `UpdateWindow` (the window's look every minute: the days, start and length in the installation's time zone, once for each stack, a failed target held three days, transient codes again after ten minutes); `/settings/updates`; the core by a request file (`CoreRequests`, `docs/UPDATES-CONTRACT.md`); migration 005 (`update_failures`).
- **Left:** the other side of the core contract (the machine's core program reading `update-<stack>.request.json`, and JulOS writing `julos-activity.json`) is not built here and is the work of those programs; until JulOS writes its word a core update is never asked (unknown counts as in use). A core stack has no "update now" button (decision 74: only the window asks). The failures show on the Updates page; the overview's "needs a look" does not list them yet. A plain update whose containers do not come up is put back as a new version; a failure of the way back is said, not repaired.
- **Not tried:** a real registry (Docker Hub, GHCR), a real Docker and Compose, the pages in a browser at 375 px and wide, light and dark (the walkthrough did not run: no Docker here); the window over a real night.

## Slice 7: what was built, and what is left

- **Done (2026-12-07):** the worker `EventWatcher` follows the engine's `/events` stream (`EventFollower`: starts at the app's start, starts again where it stopped with a wait of 1 s doubling to 60 s, the events of the one second that were already handled are not counted twice, a queue of 1000 between the socket and the database; the engine client's pinned API, a line reader bounded at 64 KiB: `BoundedLines`); `EventClassifier` (pure but for the little it remembers per container) says what an event means; `EventProcessor` writes it; `EventStore` writes the lines; `EventMessages` makes the message and `EventProcessor` queues it with the base's `HubMessages` in the line's transaction (decision 78; the app's own outbox of this slice is gone); `OwnWork` (fed by `JobHistory`, the one place every job writes its line) is how the app's own work is no alarm; migration 006 (`history.times`, `seen_at`, `seen_by`; its table `outbox` is dropped again by 008); `/settings/events` (which kinds send a message, the repeat window, what a restart loop is, and how many messages wait in the base's outbox, from `ReadHubMessages`); the list "needs a look" of the first page and of a stack's overview tab shows the open events (with a count and a button "Seen") and the failed updates the window holds back (slice 6's left-out); `/events/<id>/seen` (a form post, no script); the events are lines of `/history` (who "Docker", result "Crashed", "Out of memory", "Not healthy", "Restart loop", with ×N). Texts, seven settings rules, `EventTests`, `FakeEngine` event scripts, walkthrough rows and pages.
- **What is an event:** a `die` with an exit code other than 0 is a *crash* unless a `kill` event came for that container in the 30 seconds before (the engine says `kill` before the `die` of every stop, restart and kill, whoever asks: a person, Compose, this app) or the memory ran out in the 10 seconds before (that is the *out of memory* line) or one of this app's jobs works on the container's stack (or names the container) or ended less than 45 seconds ago; an `oom` is always an event; `health_status: unhealthy` is one unless an own job works on the stack; a *restart loop* is 3 (setting) endings nobody asked for within 10 minutes (setting), a loop of clean endings too. Only containers the app shows count (a Compose project or the family label): a helper container of a copy never does.
- **Lines and repeats:** the same container and kind inside the repeat window (10 minutes, setting) is ONE line that counts and moves to the newest moment; a repeat opens a line again that was marked as seen; only a new line sends a message ("quiet repeats"). An event is open until a person marks it as seen (the button, a person in the browser only) or a week has passed. An event of a container that the live look already shows is not listed twice; it stays open and comes back when the container is in order.
- **The push to JulOS (decision 78, replaces the seam of decision 75):** base 2.0.0-dev.20 has the client (CONTRACT-04: `HubMessages.QueueAsync(tx, message)`, the table `hub_messages`, `HubMessageFlusher`), so `BaseAppOptions.SendsHubMessages = true` and the app's own `outbox`, `OutboxFlusher`, `IMessageSender` and `NoSender` are gone. The message of a NEW history line is queued inside that line's transaction: kind `event.<kind>`, title and body from the texts `msg.*` in the default language (one text for everybody) with the container name, `href` = `/containers/<name>`, dedupe `event.<kind>:<container>`, audience the role `admin` (no person is clearly the owner and the app holds no hub sub of an AI's caller). Everything is cut to the hub's limits (kind 40, title 60, body 200, href 200, dedupe 100, one line) before the call, so queueing never throws inside the write.
- **Left:** no message when an event is resolved ("back to normal"); an event has no detail (exit code, the last log lines): the container's page has them; the settings are one set for all containers (no per-stack mute); events are not kept apart from the history (their lines stay as long as the history does).
- **Not tried:** a real Docker (the stream, the order of `kill`, `die` and `stop` that the classifier relies on, and `health_status: unhealthy` are as Docker documents them and as the stand-in sends them, never seen from a real engine), a real JulOS (the base's sender against a hub is the base's test), the pages in a browser at 375 px and wide, light and dark (no Docker here for the walkthrough, which did not run); a reconnect after a real engine restart.

## Slice 8: what was built, and what is left

**The three levels are the base's, nothing of the app's own** (RULES TOOL-03, decision 76). A tool call comes in one of four ways and the base's `ToolGate` decides before the service runs:

| The owner's word (decision 52) | The base's mode | Who says it | Runs |
|---|---|---|---|
| "Nur diesmal" (this call, these values) | `approved` | the hub's signed statement, with a fingerprint of the arguments | a routine tool; a DANGEROUS tool only with `stp: true` (a fresh second factor of the person) |
| "Für diesen Chat" | `chat` (decision 394, dev.12 on; the app is on dev.15) | the hub's statement with the chat, this app's id and the end of the yes (24 hours at most) | every ROUTINE write; never a dangerous one |
| "Auto" | `freed` | the app's own list `freed_tools` (page `/settings/ai-tools`); a token with no statement is always this mode | a routine tool the person freed (`free`), or `do_and_tell` for a tool that names its undo; never a dangerous one |

Everything else asks (`approval_needed`, with the preview of the tool where it names one: the three update tools show `plan_stack_update`). The app has no list of its own, no default of freed tools (the person frees them, with a fresh confirmation, AUTH-15) and no switch per AI client (that is JulOS's: its trust switch, TOOL-STATEMENTS.md).

**Every service of the app, by mark** (the audit; `Main` marks the tools listed without asking for all of them):

| Tool | Op, permission | Danger | Main | Why |
|---|---|---|---|---|
| `read_machine`, `read_databases`, `list_stacks`, `plan_stack_update`, `deploy_status`, `container_logs`, `read_stack_versions`, `list_adoptable`, `read_catalog_apps`, `read_install` | Read, `docker.read` | none | `read_machine`, `read_databases`, `list_stacks`, `plan_stack_update`, `deploy_status` (nine Main tools in all with the four marked below) | reads: no approval; no environment value, no `.env`, no file of a version; the logs of a protected container are closed; `ToolAnswer` takes anything shaped like a secret out |
| `start_container`, `stop_container`, `restart_container` | Execute, `docker.write` | routine | no | nothing is lost; a protected container or one of a protected project is refused at once (`protected`, new in slice 8: before it was a job that refused) |
| `pull_image`, `copy_volume` | Execute, `docker.write` | routine | no | they only add |
| `delete_volume` | Execute, `docker.write` | routine, `Undo = restore_volume_copy` | no | the copy is made first and cannot be skipped (no field for it; an unknown field is `invalid_arguments`); the person's own `do_and_tell` entry works, the undo is the copy's restore (decision 52 says: copy first, so routine) |
| `restore_volume_copy` | Execute, `docker.write` | routine | no | the undo of `delete_volume` (the base needs it to be a tool) |
| `update_stack`, `update_stack_guarded`, `rollback_stack` | Execute, `docker.write` | routine | the first two | the old version stays in the history; a protected or core stack is refused (`protected`); a stack with a health check takes only the guarded one |
| `save_stack_version`, `restore_stack_version` | Execute, `docker.write` | routine | the first | a new version, rolled out like an update; the check refuses what a model may not do; a core stack is refused |
| `preview_stack_text` | Execute, `docker.write` | routine | yes | it runs Compose on text a model wrote, so it is not a plain read; it changes nothing |
| `open_terminal`, `terminal_send`, `close_terminal` | Execute, `docker.write` | routine | no | decision 64: an AI may work in a container on its own; every session is recorded, the owner gets a message and a history line, a protected container is never reachable, the number of sessions and their time are limited |
| `terminal_read` | Read, `docker.write` | none | no | it only reads the output of the AI's own session (reading is a sign of life for the idle time) |
| **`remove_container`** | Execute, `docker.write` | **dangerous** | no | a loose container is lost, there is no copy and no undo |
| **`remove_image`** | Execute, `docker.write` | **dangerous** | no | comes back only while the registry still has the tag; nothing to copy |

**Not tools** (`[NoTool]`, with its reason in the code): `DeleteVolumeByPerson` (only a person may skip the copy), `ReadExceptions`, `GrantException`, `RemoveException` (only a person widens a stack), `AdoptStack`, `ReadAdoptable` (the person's look first), `ReadStackFile`, `ReadStackVersion`, `PreviewStackForm` (a file can hold a secret; the form is the page's), the install and uninstall services, the foreign program and the answer of a question (the person's or the store's act), `StartAction`, `StartBatch` and the clean-up (page forms; a model has the single tools), the database services that hand out or drop (secret, step-up), `ReadLogs` of the page, `ReadHistory`, the events and the settings and every `Read*` that only feeds a page. A core stack is never changed by a tool, whatever the mode: the deploy rules refuse it (`DeployDesk.Refuse`), and `ToolDoorTests` proves it with every write tool freed.

**Every write is seen.** The history line of a tool's action has `who_kind = ai` (`Actor.Of`: anything but the browser), the client of the token or the hub as the chat column, and the line of the door (`tool.call`, with `mode=` and the id, never a value) is on the base's `/settings/ai-activity` ("Was meine KI getan hat"), where a `do_and_tell` call has its Undo.

**Left / open points for the base** (told to the base chief, nothing built around them):
- **The hub's signer is not in the app's tests.** `ToolStatementTests` and `TestHub` live in the base's repository, not in the `base/` copy, so `approved` and `chat` are tested here only by the danger each tool declares and by the gate's table in the base; a template for the app tests (`TestHub` with a `Statement(sub, tool, args, mode)` helper) would let every app test a chat statement against a dangerous tool.
- **A delete of something that is not a row.** TOOL-06's archive and restore (`c.Archive`, `ServiceInfo.Restore`) are for rows of the app's database; a volume's copy is a file, so `delete_volume` uses the copy (a table of this app, 7 days) and `Undo`, and the change is recorded by the base as a plain row. A hook for "the archive is outside the database" would let the page `/settings/ai-activity` show the copy as the archived thing.
- **`do_and_tell` and the undo's input.** The undo takes the copy's id, which `delete_volume` answers as `Id`; this works, and is the one use of the contract here.
- **`remove_container` of a protected container** is refused by the job, not at once (the tools of start, stop and restart refuse at once; `remove_container` has only the runner): a small follow-up.
- **Not tried:** a real hub statement (`approved`, `chat`) against these tools; a real JulOS with its trust switch; the pages `/settings/ai-tools` and `/settings/ai-activity` in a browser at 375 px and wide (the base's own pages, no change here); a real Docker.

## Slice 9: what was built, and what is left

**Transport (DECISIONS 77):** the base has no WebSocket; output is the live stream `LiveNames.StreamTerminal` (SSE, `out` as `offset:base64`, `end` with the reason) with a GET to catch up, input and size are `[ServiceEndpoint]` POSTs. **Engine:** `DockerEngine.Exec.cs` (create with Tty, hand-written hijacked start, resize, inspect), `DockerAccess.Terminal.cs` (checks in this order: plain name, shown, own id known, protected, running). **One hub:** `Integrations/Terminal/TerminalHub` with `TerminalSession`; `Workers/TerminalWatcher` sweeps every 5 s (idle, longest life, expiry of recordings), marks sessions left open by a crash as lost at start and ends all on shutdown. **Store:** migration 007 (`terminal_sessions`, `terminal_frames`, `history.terminal_id`). **Browser:** `Pages/Terminal/TerminalPage` (`/containers/{name}/terminal`, `Workspace.Terminal`) with the element `dk-terminal` (`TerminalPage.js`: a small VT screen, scrollback 2000, alternate screen, keyboard, paste, resize; text only through `textContent`; no package, no build); without script the page says the terminal needs script. `RecordingPage` (`/terminals/{id}`), `TerminalSettingsPage` (`/settings/terminal`: `terminal.maxSessions` 4, `idleMinutes` 15, `maxMinutes` 120, `keepDays` 7). **Tools:** the table of slice 8 has the four rows.

**Left / open points for the base:**
- **No WebSocket in the base.** The SSE plus POST pair works but adds a round trip per key batch; a duplex door would be better for a terminal.
- **`Components/TerminalScreen` and the CodeBox of the recording are stopgaps** for the base (CODE-07).
- **The AI's message** (a terminal opened by an AI) is queued with `HubMessages` in the session's transaction: kind `terminal.ai_open`, href `/terminals/<id>`, dedupe with the session id, audience role `admin` (decision 78). If it cannot be queued the session is not opened, as before.
- **Not tried:** a real Docker (the hijack was run only against the fake's connection-level start, because Kestrel refuses an upgrade that has a body); the script in a browser; the pictures at 375 px and wide, light and dark; the walkthrough; `vim`/`top` against the screen emulator.
