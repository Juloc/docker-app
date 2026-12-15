# Changelog

Versions follow SemVer. The version stands in `Directory.Build.props`.

## Unreleased

- No more question pages for what can be undone or deletes nothing for good (decision 165, the owner: "I don't need a confirm button everywhere"): stop, restart, pause, pull, update, take down, forget, run or delete a schedule, remove an image or a network, copy a volume, put a version or a copy back, update now, uninstall and reinstall an app, and the same for the core stacks and for a selection of rows now run at once on the click and leave the person on the page they clicked on (with the result, or the job's page where a job has steps). Only deleting data asks, once, in a short dialog on the same page: deleting a volume and removing a container (and the question of removing a database, a variable and a granted exception stay as they were). The guard (`confirm_core`, `confirm_down`, `confirm_forget`, `confirm_take_over`) asks nothing any more; what is not a question stays: tools never touch the core or the app itself, no tool takes a stack down, forgets it or takes it over, the docker app cannot stop or replace itself.
- Docker is no longer blocked by one deploy at a time (decision 164): a deploy locks its own stack only (the same stack twice is `deploy_busy`), different stacks run together, at most three deploys at once; no wait after a good guarded update, 10 minutes (was 60) after an automatic way back, for that stack only; tools may deploy 30 times an hour (was 10).
- `update_stack` takes the guard by itself when the stack has a health check, and `update_stack_guarded` is the same thing; `use_guarded` is gone. A tool may now update a stack that is not healthy (the guard stays on) and a core stack (always under the guard; down, forget, uninstall and terminal of a core stack stay a person's). The `dump_taken` input and the `needs_dump` refusal are gone (an old caller that still sends `dump_taken` is not refused).
- A kept stack row without any container on the machine (a leftover, for example an adopted stack whose containers and files are gone) no longer counts as installed: the store's door lists it with `installed: false` and `leftover: true`, and a person's install (the store, or the install page, which says so) replaces the old row and goes on; before, the app stayed "installed" and an install was refused as `exists` until someone pressed Forget. Volumes and databases are never touched (decision 162).
- The install block of an app may carry `hub_scopes` (0 to 8 words, `^[a-z]{2,20}$`, no duplicate; an empty list counts as absent): the JulOS hub rights the app declares, which JulOS's store shows and grants (JulOS decides and caps them); the store's door lists them as `hubScopes` in `GET /api/install/v1/apps` (left out when the app has none) and `catalog-build` checks them like the store (decision 161).
- The install block of an app may carry `summary` (one sentence in `de` and/or `en`, up to 120 characters) and `symbol` (the name of a kit icon) for JulOS's tile store; the store's door lists them as `summary` and `symbol` in `GET /api/install/v1/apps` (left out when the app has none), and `catalog-build` checks both like the store.
- A deploy answers as soon as it is accepted: `update_stack`, `update_stack_guarded`, `rollback_stack`, `save_stack_version`, `restore_stack_version` and a person's update or save return a job id at once, and the pull, `up` and the wait run as a job of the app that a caller going away no longer cancels (before, a 640 MB image over a slow registry outlasted the tool client's minute, the pull was cancelled with the request and each retry saved a version that never ran). `deploy_status` shows the steps pull, up and wait (a running pull is `running`) and, when it fails, the code. A save whose text and settings equal the newest version saves nothing: it rolls that version out when it has not run, and answers `nothing_changed` when it runs (decision 159).
- A person can change an app's database connection limit on the databases page ("Change the limit" in the row menu and the panel): the role's limit is set on the shared server, and when the app is a store app with a shared database its `DB_CONNECTION` gets the pool size of the new limit in a new version that is rolled out (the button says the app restarts); a refused roll-out leaves the limit changed and says the app keeps its old pool size until its next update. A reinstall adds a missing pool size from the role's real limit, not always the default's (decision 158).
- Base 2.0.1-dev.13: no more "A new version is ready" note; a new version arrives at the next page load.
- A container's buttons follow one rule everywhere (the stacks list's): on its own page, in the fixed places of the containers list and for the terminal link of the logs page, a core container (and the family's loose ones) now shows Restart, Pause, Stop (a core container's Stop asks first) and Terminal; what is not possible shows greyed with its reason. A second container of the app's own project is shown as the app itself: Stop and Pause greyed, Restart stays. The guard is unchanged (decision 157).
- A kept stack of which no container is left (and no folder or volume) can be forgotten by a person again: its question page opens instead of answering 404, its page shows a "Forget" link when nothing of it runs, and the stacks list shows it as a stopped row with Forget in its menu. The service's guards are unchanged (decision 156).
- An app with a shared database gets `;Maximum Pool Size=<n>` at the end of `DB_CONNECTION` (2 for the default limit of 6 connections), so its two pools stay inside the role's limit; before, Npgsql's default of 100 per pool ended in "too many connections for role" under load. A reinstall adds it to the settings of an app installed before, and leaves a pool size that is there as it is (decision 155).
- A failed install whose app was never started (for example a refused check) now takes back the database it made without counting its tables, which logs in as the app's role and cannot reach the database server from the docker app's network; before, the empty database stayed and the next install failed with `db_exists`. After a start the count is still needed and an unsure count keeps the database (decision 154).
- A store app that has a shared database may join the external network on which apps reach the shared database server (`DOCKER_DB_NETWORK`, default `db-apps`, empty turns it off) in its install, reinstall and later updates; before, such an install was refused with `external_not_allowed`. No other stack may (decision 153; an app installed before needs one reinstall to get the allowance).
- A reinstall of an app that has no address asks for one like the first install (with Caddy's suggestion; "no" keeps it without), and ends without an address instead of failing with "Caddy does not answer" when there is nothing to ask (decision 151).
- The link to the hub is written where the app's base reads it: `install.json` goes into the folder of the data volume that the app's `BASE_DATA` lies in (the mount's folder, `BASE_DATA` from the compose text or the image, which is pulled first when it is not here), not always into the root of the volume. Folders that are missing are made for the app's user (mode 0700); an install whose data folder is not in the data volume stops as `link_no_place` before anything is written (decision 152).
- A batch (the multi-select window) asks the guard as a tool, not as a person's click: a core stack in it is answered `protected` by its job instead of a question that the batch could not answer (decision 100).
- Granting a bind mount of `/`, `/var`, `/run` or `/var/run` (which hold the Docker socket) is refused.
- Internal: a found file is read only after the open file itself is checked to lie under its import folder, so a link swapped in at that moment cannot lead out.
- The merged log of a stack no longer drops a container whose log could not be read because Docker was busy; the page says busy instead of showing a log with a part missing.
- Internal: the catalog file's name and version patterns no longer accept a trailing newline.
- A restored volume gets back its Compose labels (project and volume), so its stack and the stack's protection apply to it again and Compose does not warn that it was not created by Compose. Copies made before this have no labels to give back.
- A restore of a volume copy checks the fingerprint kept in the database, not only the side file next to the archive; a copy without one is refused.
- Copies of volumes are written readable by their owner only (mode 0600), not by everyone on the machine.
- Opening the update question without naming a stack leads back to the updates list instead of an error page.
- Internal: the row menu of the stacks and containers lists is the base's row menu (top layer, phone sheet), and the question dialogs take the base's `ConfirmDialog` with the thing named in the title; the app's own sheet CSS and `NamedConfirm` are gone. Same entries, guards and order.
- Internal: the dense parts of the list and detail pages now come from base (ListRow, ValuesBox, ResultBox, HeroCard, Bars, FilterChips); the filter chips gain base's swipe hint. Three unused dense parts (status strip, load panel, look list) removed; the settings pages use base's `SettingsGroup { Save = false }`.
- Pausing or updating a core stack (Caddy, JulOS, arr) no longer opens a question page: the button is the yes, as for any other stack (decision 149). Stopping, shutting down and removing a core stack still ask.
- History: the "errors" filter now lists deploy failures (`failed:...`) and lines that stayed "running" for over two hours, and a refused network action (`predefined`, `name_taken`, `bad_value`) shows as failed, not ok.
- The question before a bulk stop, restart or start leaves out core stacks (Caddy, JulOS, the app, arr) as "protected", as the batch itself does (decision 100).
- Taking an exception back checks that it belongs to the stack in the address.
- The terminal watcher no longer stops for good after one database error: idle and longest-life limits keep being kept.
- "Needs a look" no longer hides a held-back failed update behind many newer events.
- Updates: the window no longer starts a core update for a major version; a core update the core program put back, refused or left to a person is not asked again for three days; a schedule that updates a stack leaves a target alone that failed lately (as the window does); a database stack that was stopped for its copy is started again whatever breaks the copy; a failed mark is kept for each new image, so a long list is never cut.
- Schedules: a run the clock queued is not made a second time after a hand run (or after a pause); the gap of the spring clock change ends exactly at its end; the window's "next start" on the Updates page is written in the person's language.
- Taking over: the first edit of a stack the app does not keep yet no longer takes it over by itself when its settings are unknown (it says so and nothing is written); "Take over all" leaves out rebuilt stacks and ones with settings that have no value; a file with a relative path (`./data`) is named as the reason it cannot be taken over; a grant that was revoked meanwhile is never granted again unseen; a rebuilt file keeps an own and an external volume or network of the same short name apart (decision 148).
- A long log that is over the read cap now shows its newest lines (the engine sends the oldest first, so the newest were lost) and says it is shortened.
- A container that shares another container's network (`container:`) keeps that mode when it is taken over, so the check refuses it instead of moving it to the default network.
- The check through the proxy ends at its time limit even when the proxy takes the connection and never answers the TLS handshake.
- Removing an image with several tags takes off only the tags the image carries now, not tags a pull has moved to another image.
- An edit, a change of the settings or a put-back by a person now rolls out even when the stack is not healthy (it runs without the guard then: there is no good old state to go back to); a tool still gets `not_healthy`.
- While a guard watches a stack, it cannot be taken down or pulled, and an edit is refused (`deploy_busy`) instead of saving a version that could never run. A guarded update whose `up` fails puts the old version back.
- The way back goes to the newest earlier version that really ran, not to one that was only saved (decision 146, migration 013).
- A refused deploy no longer uses up the hour's ten deploys.
- The file of a version (its page and the services behind it) is for those who may write: a viewer no longer sees secrets written into a file, and the versions list shows them no link to it.
- The first edit of a stack that is not kept is refused before the take-over when the save would be refused. A note may not start with `rollback:` or `env:`. A new service on the review shows its image.
- The app runs as root inside its container, with one right only (reading and writing any file) and no-new-privileges, so it can take over stacks whose files only root may read. Going back to an older version needs `chown -R 10020` of the data volume first. The stack file needs no group number any more (decision 140).
- An action or an install shows "done" or its failure only after its history lines are written and the machine is looked at again, so whoever sees the outcome sees the new state; a new action cannot start before then (decision 141). A successful install is written to the history as "ok" (it was written as "failed"). A reader of a terminal is told that a session has ended only when its exit code is known and its recording is written.
- The store takes system apps such as Caddy: an install block may name further images (`{{image:name}}`, run by fingerprint), take addresses from the server (`{{net:<network>:subnet|ip_range|address:<service>}}`, refused with `net_unknown` when the network or the running service is missing) and own named networks (`owns_networks`, kept on the stack by the store's own jobs, never for a hand-made stack). `scripts/catalog-build` checks each app's block and skips a bad app instead of refusing the whole catalog (decision 139).
- A copy of a volume whose keeping time is over can no longer be put back, even in the hours before the worker removes its file. The clean-up shows how many containers it really removed, not always all of them.
- The Compose check is stricter (decision 142): a `$` variable left in a folder, device, user, container, network or volume value is refused (it was filled in from `.env` only after the check); a folder that holds the Docker socket (`/run`, `/var/run`, `/var`, `/`) is refused like the socket; the docker app's own stack may mount only the exact socket path; a user written `00` or `+0` is root; a service on a shared network may not be named like a container of another app (`<app>-<service>-1`) or a protected stack; a network named like a shared one (for example `proxy`) without being it is refused.

## 0.2.0 (2026-12-13)

- Switched to base 2.0.0-dev.71's parts (decisions 134 to 138): a question before a step (shut down, stop a core stack, forget, remove, delete, run a schedule) opens as a dialog over the page and names the thing; the "..." of a stack and a container is the base's row menu (no more own sheet; old `?sheet=` addresses lead to the page); the settings are one page in the app's menu with the app's areas listed under it; page actions stand in the head on a computer; a version's row opens its own page.
- User test, the "confusing" items C1, C3, C4, C5, C7, C11 (decisions 125 to 130): a stack's page opens on an overview of what runs (Compose is its own tab); the sheet and the stack page show the same actions in the same order; a container's "..." opens the stack's sheet and its page is Settings with Logs and Terminal as links; every Logs button leads to the one logs view; the update window is edited on the Updates page; the lists lose "Check for updates" and have an Updates chip.
- Built on base 2.0.1-dev.7 (before: 2.0.0): a form inside a dialog posts to its own address; the calm phone bar with one title and ⋮ (Notifications, Settings, Account, Sign out), the pill with four places and "More" as a small menu, menus that stay on screen.

- A hand-installed stack that runs can be taken into the store with its volumes: "Take into the store" in the stack's sheet and page head leads to a question page (volumes kept, containers replaced, downtime, exceptions to allow, optional address). One confirmed job keeps the running file as version 1, stops it, copies every volume, starts the store's version and, if anything fails after the stop, starts version 1 again by itself (decision 117).
- New exception kind `network`: a person can allow a stack to join one named existing network (decision 118).

- New Stacks page: one dense table on a wide screen (a row opens its containers), cards with an action sheet on a phone, filters by state and by tag (Core, App, Foreign, Update), optional grouping by tag. One page per stack with Compose, Env, Versions and History. The menu follows Docker: Stacks, Containers, Images, Volumes, Networks; on a phone a bar with four places and More.
- The store list shows a System chip for system apps.

- Every Compose stack of the machine can be started, stopped, restarted, pulled, updated and taken down without taking it over first; core stacks too, behind a guard (the app only restarts itself; stopping a core stack and any Down ask once). A kept stack without containers can be forgotten.
- The store never installs over a stack of the same name that runs here, and lists such an app as installed.

- System apps: the catalog can mark an app `system` (`catalog/sources.json`, carried by `scripts/catalog-build`; docs/CATALOG.md), and the app refuses to uninstall or reinstall one (`system_app`); an update stays allowed.

- `scripts/catalog-build` takes only versions whose tag has `store/install.json` and skips the others with a note.

- Catalog versions may be dev versions (`X.Y.Z-dev.N`, marked pre-release in the store; a release is preferred for installs). `scripts/catalog-build` makes the catalog from the public images (docs/CATALOG.md).
- The proxy is told the container (`<app>-<service>-1`), not the bare service name, so it cannot reach another stack's service of the same name.
- An uninstall no longer reports a failed address when Caddy answers 202 to the route delete.

- Installs from the catalog no longer pull an image that is already on the machine (`pull_policy: missing`), and the data volume made for `install.json` belongs to the app's user, so a private image installs and the app can write its data.

## 0.2.0-dev.9

- The way back of a stack (the previous version, and the guard's own) makes again only the services that differ between the two versions; a service that did not change, like a shared database, keeps running.

## 0.2.0-dev.8

- The interface the owner chose on 9 and 10 December, after Dockhand (base 2.0.0-dev.59): stacks fold open to their containers; the containers list has all of Dockhand's columns (sideways scroll, hide a column by a right click on its head) and nine row icons; lists are live by values; an overview of what runs, what runs badly and what to do; live logs with pause, search, times and download, and a Logs place for several containers; networks, environment variables of a stack, pause and resume, and schedules (decisions 85 to 91). A row click opens the whole page.

## 0.2.0-dev.7

- The new interface by the UI rules A to D (base 2.0.0-dev.35): the app's settings are areas of the settings menu, every list is the base's explorer table with a row menu and a side panel, stack and container pages have one facts card and their actions in the pill.

## 0.2.0-dev.6

- Base 2.0.0-dev.34 synced: the new look of the base, the sign-in in two steps (name and password, then the code), a confirmation by a button. The app's colour is graphite (dark grey on light, near white on dark).

- Base 2.0.0-dev.26 synced (from dev.20; brings the base's NetVips packages for thumbnails, unused here). The answer "a check is already running" on /updates has its text in German and English (`err.check_busy`, I18N-02).

## 0.2.0-dev.5

- 0.2.0-dev.5: "Alle übernehmen" on /adopt (decision 81): a confirm page lists every stack that would be taken over with its exceptions and, apart, the ones left out with the reason (core and protected stacks, rules no exception can allow, unreadable files or settings); one button takes them over one by one and shows a result list. The phone's marked "More" in the bottom bar is readable in dark mode (the filled pill like any current place)

## 0.2.0-dev.4

- 0.2.0-dev.4: taking over a running stack in one click (decision 80). The shared network `proxy` is no longer refused when a stack joins it; a fixed `container_name` can be allowed as an exception (new kind `container_name`, migration 009); when every refusal of a stack can be allowed, the page offers "Mit diesen Ausnahmen übernehmen": it lists what it allows and grants and takes over in one step (a person in the browser only). The phone's bar marks "More" on History, Settings and every other page whose own place it hides

## 0.2.0-dev.3

- 0.2.0-dev.3: phone leftovers. The bottom bar marks "More" on the pages reached through it (adopt and the settings pages of the app) and shows short labels under its icons; More says "Further places" (Weitere Bereiche) on every screen; "Remove the app" stands in the row of the stack's other buttons.

## 0.2.0-dev.2

- 0.2.0-dev.2: phone fixes. Both lines of a list row show whole; a row opens as a whole with a chevron; the versions list no longer doubles its number; the bottom bar is a fixed set of five (Overview, Stacks, Containers, Updates, More) on every page and the rest is on the new page More; the take-over detail shows its button first on a phone; filter chips wrap; the search fills the width; the load panels of the overview say "no history yet"; Cancel has its cross; plural-free wording for counts; the volumes list is cut into pages of 80 and rows are lighter.

## 0.2.0-dev.1

- 0.2.0-dev.1: V1 slices 0-9 (one container).

- Messages about Docker events and about an AI's terminal now go to the administrators through the hub (the base's outbox, base 2.0.0-dev.20). `/settings/events` shows whether the app is connected for messages, how many wait and the last problem (`docs/DECISIONS.md` 78).

- Terminal in a container (slice 9 of V1). A running container that is not protected has a tab "Terminal": a live shell (bash, else sh) in the browser, resized with the window; it needs script. Every session is recorded for 7 days (a read-only page, linked from the history; what you type is kept only as its size) and has limits you set in `/settings/terminal`: sessions at once, idle time, longest life. An AI may open one itself with the tools `open_terminal`, `terminal_send`, `terminal_read` and `close_terminal`; you get a message and a history line, and a protected container is never reachable.

- Exceptions per stack (slice 3c of V1). When the check of a Compose file refuses something a stack really needs (a folder of the machine, a capability, a device, a security option, a published port, the host's network, the Docker socket), you can now allow exactly that for that one stack: the button **Allow as an exception** on the take-over page leads to a question that says in one sentence what the stack may then do. The tab **Exceptions** of a stack lists them and takes each back. Only you in the browser can allow or take back one, never an AI; each is a line of the History. What an exception names is matched exactly (no prefix, `..` and links made plain, read only is not read write). The base is now 2.0.0-dev.14, and the Docker group of the app follows the base's rule for the Docker socket (`docs/DECISIONS.md` 71).

- Images, clean-up and choosing several (slice 3b of V1). **Images**: pull an image by name, remove one that no container uses (with a question first). **Clean-up** (`/cleanup`): shows what could go (unused images, stopped containers, unused build cache), with the size it frees, and does it as one job; a volume is never touched. **Choosing several**: tick rows on Stacks, Containers, Images, Volumes and the copies, and start, stop, restart or remove them one after the other; what cannot go on is named and left out. **Volumes**: copy a volume without deleting it.

- Copies, removal and History (slice 3a of V1). **Volumes**: delete a volume after a copy of it was made; the question shows the size and the room left, and the box "Make a copy first" is ticked (only a person can untick it; an AI always copies). The copy is a `tar.gz` with a checksum in the machine's backup folder and is kept 7 days (a setting, 1 to 90); one that does not fit is refused, and the page warns at 80 % full. **Put back**: a deleted volume is restored from its copy with one click. **Containers**: a stopped container can be removed (a running one is refused; one of a stack is made again from its file, a loose one is lost). **History** (menu and a tab on every stack): every action with time, who, what, stack, result and, where a copy exists, "Undo"; the chips All, Actions and Errors (`docs/DECISIONS.md` 69).

- Take over running stacks (slice 2 of V1). The app finds Compose projects that run but are not kept by it, reads each file (read only, from the folders the stack file mounts), or rebuilds one from what Docker says when it cannot (values of the environment are never read), checks it, and takes it over with one click after you have looked at it. Nothing is restarted. A banner on the overview, a chip on Stacks and the page **Take over** show what is left (`docs/DECISIONS.md` 68).

- Containers, a container, Images and Volumes (slice 1b of V1). **Containers**: every container of this machine in a dense table (stack, image with the start of its fingerprint, state, health, CPU, RAM, ports, running since), with the chips All, Running, Stopped and Needs a look and a search in the address. **A container**: the tabs Overview (ports, networks, mounts, Compose labels), Logs (the last 200 lines, newest on top, followed live, a word to look for), Settings (what it was started with; every value of the environment is dots, the app never reads one) and Load. **Images** and **Volumes**: size, who uses each, which stack; read only. An action is one click: start at once, stop and restart ask once on a page of their own; no passkey any more (`docs/DECISIONS.md` 67). The menu is now Overview, Stacks, Containers, Images, Volumes, Updates & Backups.

- The new look (slice 1a of V1): the menu is now by things (Overview, Stacks, Updates; Containers, Images, Volumes and History follow), the colour is black. **Overview**: a strip of the machine's numbers, the stacks as a dense table with their state as a tag with its icon, what needs a look, and the last 24 hours of CPU, memory, disk and network (kept in memory: a restart of the app starts the day again). **Stacks**: a search and the kinds Family, Foreign and Core, in the address, so it works without script. **A stack**: its containers with load and buttons, its volumes, its address, database and version, and the last lines of a log. Restart, start and stop are buttons in every row. A phone keeps the kit's two-line rows.

- Deploy tools (services only, no page yet): ten tools for the chief: list, plan, update, guarded update with its own guard, roll back, status, start, stop, restart, logs. The app runs `docker compose` itself (the image carries the Docker CLI and Compose), checks every Compose file against the rules of what a stack may do, keeps stacks and their versions in its own tables (`stacks`, `stack_versions`, `history`, `copies`) and watches a guarded update itself; there is no deployer container any more (`docs/DECISIONS.md` 66).

## 0.1.1 (2026-12-03)

- Base 1.3.1, with the password eye, Copy and Download of the recovery codes, and the big code field back.

## 0.1.0 (2026-12-03)

- V1 of the app, the pages of the UI Designer's design: **What runs** (the number of containers, filter chips, every stack with its state and load, the load of the machine, what needs a look), **a stack** (its containers, what it takes, its images, and restart, start and stop for the whole stack), **a container** (live load with the last ten minutes of its processor, details, its log followed live, and its own actions), **the two sheets of an action** (steps with their state, a bar, the result, who confirmed it) and **Updates & Backups** (the newer images of the catalog; backups come in version 2). The numbers, the stacks and the log follow the machine live. Every action asks for a fresh proof, writes a line to the security history when it starts and one when it ends, and refuses the core of the machine and this app itself (`FILTER_PROTECTED`).
- Review fixes: a restart always starts what it stopped; the filter refuses to write when it cannot find its own container; the logs of the core are for people who may write; logs are cached and rate limited and writes keep a slot.
- The filter (0.2.0) reads the load of the running containers (`stats`), the last lines of a log (`logs`) and its live follow (`logs.follow`), and starts, stops and restarts one container or one Compose project (`container.*`, `project.*`). Writing is narrow: the only POSTs are start and stop by full id, only for what the filter may show, never for the names and projects of `FILTER_PROTECTED` or the filter's own project, one command at a time, with progress lines and a log line with the checked name. See `docs/DESIGN.md` 4.10.

- Version 0.1.0-dev.1 (first dev pre-release). A workflow builds the app image and the filter image (amd64 and arm64) on a tag; a pre-release tag gets no `latest`. `deploy/server-compose.example.yml` is the shape of a server stack that pulls them.
- The page "What runs on this machine": each stack and container with its state, health and image fingerprint, and (when the machine has a catalog file) what the catalog knows that is newer.
- The filter in front of the Docker socket, in its own small container: reads only, its own fixed commands, its own label filter, the caller named by the kernel.
- The page "Databases": the apps' databases on the shared PostgreSQL server with size, connections and limits; make a database and its user (the password is shown once) and remove one (typed confirmation, refused while the app runs), both with a fresh proof. Needs the installer's connection string in `shared-db.conf` in the data folder (or `DOCKER_SHARED_DB`); see `docs/SHARED-DATABASE.md`. A removal clears what another app could do against it or refuses before dropping anything; the installer has no statistics right; `bootstrap.sql` asks for passwords with `\password`.
- Roles owner and admin; sign-in through the centre as in every app of the family.
- Base 1.3.0 (the airy look and the Kit, the tool door): the pages keep their layout and take the new look from the base; `Texts/tools.en.txt` describes the two read tools.

- Made from base 1.2.0 with `new-app.sh`.
