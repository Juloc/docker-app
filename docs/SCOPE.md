# The docker app: scope and plan

Status: **reviewed with the design (`DESIGN.md`); step D1 is built, and so is V1 (the pages of the UI Designer, `DESIGN.md` 4.10 and 4.11); later steps are not.** Written on 2026-12-01 by the Jularr coordinator chat at the JulOS chief's request.

It stands on: JulOS `docs/SYSTEM-PLAN.md` (branch `dev`, commit `5274249b`), sections 5.14 to 5.17, 7.2 to 7.4, 7.8, 12 and appendices B and C; the base's `docs/PROPOSAL-SYSTEM-RULES.md` part A (base decision 330); JulOS `docs/HOST-AGENT.md`, `tools/julos-agent-helper.py`, `docs/SELF-UPDATE.md` and `docs/BACKUP.md`. A section number without a file means the system plan. The design points 7.8.1 and 7.8.2 are worked out in sections 6 and 7.

Words as in the system plan: *fingerprint* is the exact digest of an image, *bundle* is one app's backup, *helper* is the small root program of the host agent, *catalog* is the owner's list of apps that can be installed.

## 1. The owner's decisions (2026-12-01, JulOS chief chat; the numbers are those of section 12)

- **1.** The docker app installs and updates everything, and the separate container manager goes. The Docker socket sits behind a filter proxy, and only this app reaches it.
- **2.** One PostgreSQL server per machine. Shared or own is chosen per app at install: small apps share by default, large ones (Jularr) keep their own.
- **3.** Everything updates by itself, the core included, with a backup before each update and an automatic way back.
- **4.** A serious break-in sign pauses the installer, together with JulOS's AI clients and rules.
- **7.** The images become public, each with his yes at that time, after a privacy check.
- **16.** The name `docker` is free when the old stack repository retires. Until then the app works under a temporary name.
- The new parts are apps on the base beside JulOS's core (7.1). The JulOS chief leads `docker` until its first release. At most three builders at a time in the family.
- **Base decision 330, part A** (the agreed wording): the installer touches only apps it installed itself, and only to a version of the owner's catalog, by exact fingerprint. A backup before every update, a check after it. The way back runs on the machine itself, for the core too. A restore is made beside the live data and only then swapped in. Container control lives only in this app, through the filter proxy. An app the owner installed alone is never touched.

## 2. Goal, and done when

**Goal.** JulOS installs, updates, backs up and restores every app of the owner's catalog on a machine, with no terminal after the first line. Every update can go back by itself, and a restore never touches live data. The separate container manager and the stack repository then lose their job, stack by stack.

**Done when** (the whole app; each step has its own line in section 8):

1. On a fresh test machine: one line, the first-start assistant, then "todo, Install" gives a signed-in tile with an address and a backup (5.14).
2. Two apps run on the shared server. A test shows that one app's user cannot open the other database, that the connection limit holds, and that a statement that runs too long is stopped (5.15).
3. A task is deleted, yesterday's bundle is restored as a copy and swapped in, and the task is back. The weekly restore test is green (5.16).
4. A test version of an app that breaks the health check is taken back by itself, and the morning report says so (5.17).
5. A test version of a core part that never becomes healthy is taken back while JulOS and the docker app are stopped (7.8, point 2).
6. A test lists every call of the Docker API, and each one that is not on the filter's list is refused. `exec`, a folder of the machine, a privileged container and the host network are among them (12, point 1).

## 3. Out of scope for the first release

- **A second machine.** One docker app looks after the machine it runs on. The shared server is per machine anyway (5.15).
- **A folder of the machine for an app** (the "advanced" entry of 5.14 and 8.15). Apps that need one stay hand-made stacks for now: media, photos, drive. Jularr is one of them for two reasons: it keeps its own database server, and it needs the media folders.
- **Ports on the machine, devices, the host network.** An app that needs one cannot be installed this way.
- **Guest programs** come after the family's apps (step D8). **Apps made here** (5.20) and **the update advisor** (5.19) belong to the `ai` app.
- **A new main version of the database server** (5.15: a plan of its own).
- **Looking at a restored copy before the swap** (5.16: it needs a temporary sign-in).
- **Machine packages, the kernel, Docker's own update and the agent's own update** (step 2.1): never here. The owner's choice of 2026-12-10: the machine app (Rechner) does them, and the JulOS agent becomes the machine app's agent. This app does Docker's containers, stacks and apps only.
- **The proxy's work.** The docker app asks the proxy app for an address and builds nothing of it. **The store pages in JulOS's "Apps" app** stay JulOS's and link to this app.
- **Anything but Linux with systemd and Docker.**

## 4. The shape

- **Name.** Repository `docker-app` (a proposal, question 1). Inside, the app's id is `docker` from the first day: in the catalog, in labels, in the names of volumes and databases. So the later rename touches only the repository.
- **Repository.** Private at first, made with the base's `scripts/new-app.sh` on the newest base 1.x (looked up live at that time; today `v1.0.3`). The base's layout: `Data/`, `Logic/`, `Service/`, `Pages/` with topics inside, `Integrations/` and `Workers/`.
- **Topics:** `Catalog` (what can be installed), `Installs` (what runs here, at which fingerprint), `Databases`, `Bundles` (backups and restores), `Updates`, `Core` (it only reads what the machine did), `Settings`.
- **`Integrations/`:** `Docker` (the client of the filter proxy), `Postgres` (the installer's own connection), `Hub` (JulOS: sign-in, linking, the pause, asking for a core update, messages), `Proxy` (asking for an address), `CatalogSource` (reading the catalog).
- **`Workers/`:** the nightly bundles, the update window, the weekly restore test, tidying up. Each waits for its next time. None polls (R-04).
- **Sign-in:** through JulOS's sign-in centre; the app's own form stays for the day JulOS is away. Only administrators get in.
- **Every service that changes something** is in the area Admin, names its danger (SVC-02) and asks for a fresh proof (a step-up): install, update, restore, remove, every setting. So none of them can ever be a tool (TOOL-03, TOOL-04). The AI may read: what is installed, the last backup, what waits.
- **Linking to JulOS:** the same way as `ai` (AI-APP-PLAN.md, A4). JulOS's store opens this app's install page as a plain link, and the person confirms here with their own session. That needs no new trust between the two.
- **The pause** (decision 4): JulOS tells this app to pause over a system door. While paused, nothing is installed, updated, restored or removed. Bundles go on, and an update that is already being watched is finished or taken back. Only the owner lifts the pause, with a fresh proof.

**What runs on a machine**

| Part | What it is | Started by | What it may reach |
|---|---|---|---|
| The docker app | an app on the base, one container | the machine's core files (section 7) | its database, the filter proxy, JulOS, the proxy app. No socket, no folder of the machine |
| The filter proxy | an own small program, one container, the second image of this repository | the same | the Docker socket and nothing else. Only the docker app reaches it |
| The shared PostgreSQL | the server JulOS's stack already has (5.15) | the same | its volume |
| An app's container | from a catalog entry, by fingerprint | the docker app, through the filter | its volume `data`, its database, the networks it was given |
| A task container | lives for one job, then is removed (section 6) | the docker app, through the filter | the volumes of that one job; the database network or none |
| The core program | a root-owned program beside the helper (section 7) | the helper, a watch unit, or the owner by hand | the core's stack files and the Docker command line |

**Generations.** An app's database, its `data` volume and its container carry a running number (`todo_g3`, `todo-data-g3`). A restore fills generation 4 beside the live one. The swap is: stop the container of 3, start one on 4. The way back is: start 3 again. Nothing is ever renamed or overwritten, and a failed generation stays for a rescue by hand (5.16, 5.17).

**What a hole in the docker app would give, and what not.**

- It gives: the calls the filter allows (start and stop the family's containers from the catalog's images), every installed app's data and database, and the bundles.
- It does not give: the machine (no folder of it, no privileged container, no `exec`), the Docker socket, an image outside the catalog, the core's containers and volumes (JulOS's key folder among them), or JulOS's own database (6.1).

## 5. The filter proxy

**Why it is our own program.** The proxies one can download filter by the section of the API and by the method. They do not read the body of a call. But "no folder of the machine, not privileged, not on the host network" stands in the body of "create container". A filter that keeps the owner's decision must read bodies, so it is a small program of the family. It gets its own tests and a security review before its first writing call.

**The rules**

1. **An allow-list, never a deny-list.** A call passes only when its path, its query and every field of its body are on the list with an allowed value. A field the filter does not know is refused. So a new Docker version can break an install, but it cannot open a hole.
2. **One version of the Docker API,** named in the path. Other versions are refused.
3. **Ownership is a label.** The filter sets the family's label on every container, volume and network it creates, and Docker cannot change a label afterwards. A call that names an existing thing passes only when that thing carries the label. So the core's containers, and everything the owner started by hand, are out of reach.
4. **Images only by fingerprint,** and only those the catalog names. No tag, no other source. With the owner's signature (question 2) the filter checks the catalog entry itself. Without one it can check only the source, against a root-owned list of image names, and that a fingerprint is given.
5. **Volumes by name only,** with no driver options, and a volume must exist with the label before a container may use it. (A volume with driver options can be a folder of the machine in disguise.)
6. **Networks:** the few the first line laid down (`web`, `db`, `out`) and the labelled inner network of a single app. The filter's own network is never among them, so nothing the installer starts can reach the filter.
7. **Every container gets a memory limit and a limit of processes;** one without is refused. All capabilities are dropped and new privileges are off.
8. **The filter's own container** is the only one that mounts the socket. It sits on an inner network with the docker app alone, has a read-only file system, no capabilities and no port.

**Allowed**

| Group | Calls |
|---|---|
| Read | ping and version; the list of containers, cut down to name, image, state and health; details, logs (bounded), "wait" and events only for labelled things, because details show a container's environment |
| Images | fetch by fingerprint, look at, remove one it fetched |
| Containers | create (one of the two profiles below), start, stop, remove |
| Volumes | create, look at, remove |
| Networks | create an inner network for an app with its own database server, look at, remove |

**Always refused:** `exec`, attach, copying files into or out of a container, build, commit, load, push, tag, plugins, swarm, secrets and configs, prune, changing a running container's settings, rename. In "create container": a folder of the machine, any mount that is not a labelled volume, volume driver options, privileged, added capabilities, devices, the host's network or its process, IPC, user and UTS spaces, another container's spaces, volumes from another container, loosened security options, sysctls, published ports, another runtime.

**Two profiles**

| | An app's container | A task container |
|---|---|---|
| Image | the catalog entry's, by fingerprint | the database server's own image, or the backup tool's, by fingerprint |
| Mounts | its own `data` generation; its password volume, read-only | only the volumes of that job |
| Networks | `web`; `db` when it shares the server; its own inner network when it has its own server | `db` for a dump or a restore; none for folder work; `out` only for the copy to the second place |
| Restart | yes | never; it is removed when it ends |
| Runs as | the user its image names | the user of the app whose folder it handles |

**Open in the filter, for step D0**

- **Is a task's command free, or one of a fixed list?** Proposal: free in the first version. Inside this cage every command can do the same: read and write that job's volumes, and talk to the database with the password it was given. A fixed list is a later tightening if the review asks for it.
- **The language.** .NET with the framework only (no base, no package): one tool chain and one test style in the repository. Or Python with the standard library, like the helper. The filter needs streamed answers (the progress of a fetch, logs, "wait") and no taken-over connections, since `exec` and attach are refused.

## 6. Databases and bundles without `exec` (7.8, point 1)

### 6.1 Three kinds of database user

| User | May | Who holds its password |
|---|---|---|
| The server's first user | everything | a root-owned file on the machine. No program uses it in normal running. It is for a rescue and for the move to a new main version |
| The installer | make users and databases, nothing else | only the docker app, as a file in its `data` |
| An app's user | open its own database and no other, not even the server's default ones; make no database | the app (a file in its own small volume) and the docker app (a sealed copy, for dumps and checks) |

- **JulOS's database stays out of the installer's reach.** Today JulOS's user is the first user of its server (`POSTGRES_USER`). On the shared server it becomes an ordinary user (5.15), and the installer did not make it. JulOS goes on backing itself up (JulOS's BACKUP.md).
- **To prove by a test in D2:** the rights of a user that may make users changed in PostgreSQL 16, and the family runs 18.

### 6.2 Making a database needs no container

The docker app speaks to the server itself, over the database network, as the installer:

1. make the user, with its password and its connection limit;
2. make the database, owned by that user;
3. take "connect" away from everybody else;
4. set the time limits (one statement, an idle transaction) as defaults of that user.

The base's pools must be set below the connection limit (section 9, point 1).

**Honest limits.** The connection limit is hard. The time limit of a statement is a default that the app's user could lift for itself: it protects against mistakes, not against a hostile app. PostgreSQL has no hard limit for the size of a database; the database page shows the sizes.

### 6.3 Tasks: the tools of the server's own image

A dump, a restore and folder work need programs of the server's image (`pg_dump`, `pg_restore`, `tar`). The filter refuses `exec`, so they run in a task container: created, started, waited for, removed. JulOS's own stack already starts the Postgres image once only for its tools, so the pattern is not new.

| Task | Image | Mounts | Network | What it runs |
|---|---|---|---|---|
| Dump | the server's own image, same fingerprint | `staging`, to write | `db` | `pg_dump` as the app's own user, so the tool always matches the server (5.16) |
| Restore | the same | `staging`, to read | `db` | `pg_restore` into the new, empty database of the next generation, as the app's own user |
| Pack or unpack a folder | the same (it has `tar`) | the `data` volume and `staging` | none | `tar`; needed only if the backup tool does not read and write the folder itself |
| Write one file | the same | one fresh volume | none | writes a small value from its environment into one file |
| Save, fetch, check, copy | the backup tool's image | `staging`, the app's `data` read-only, the bundle store | none; `out` only for the copy to the second place | the backup tool (question 3) |

- **The dump runs as the app's own user.** No task ever holds the installer's or the first user's password.
- **A password reaches a task through its environment.** The task lives for seconds, and only root and the filter's one client can read it there (risk 8).
- **An app with its own server** (the first shape of OPS-01): the same tasks, with that server's image and that app's inner network.
- **"Write one file" closes two open points of appendix C:** the one-time link file of step 5 (OPS-03) and the password file of step 4. The password file lives in its own small volume, not in `data`, so a bundle never carries a database password.

### 6.4 The bundle

**The order for one app:** (1) "prepare for a backup", if the app offers it (F9); (2) the dump; (3) the backup tool saves the dump and the `data` volume as one snapshot, labelled with the app's id, version, image fingerprint and highest migration; (4) `staging` is emptied; (5) the copy to the second place. The docker app steers this and never holds the bytes itself.

- **Encrypted** by the backup tool, with one key per machine. No own cryptography (C-13). The key is shown to the owner once, as the recovery key, like JulOS's (BACKUP.md), and it belongs on the printed family page (decision 15). A sealed copy stays in the docker app's `data`, so the nightly run needs nobody.
- **When:** every night, before every update, on demand. Kept: seven days, four weeks, six months (5.16).
- **The timer** is a worker of the docker app. It runs on the machine and needs no JulOS, which is what 7.4 (point 2) asks. A night without a bundle is a finding for JulOS's guard (section 10).
- **The second place** is reached by the backup tool itself over the network, never as a folder of the machine. That also settles "a network folder that is not mounted looks like an empty one" (5.16): a place without the store is an error, not an empty folder (question 4).
- **The aim for a dead disk** (8.10): the first line, the address of the second place and the recovery key bring every app back. The docker app's own list is rebuilt from the labels of the snapshots.

### 6.5 Restore: always beside

1. A new generation: an empty database and an empty volume.
2. Fetch the snapshot, unpack the folder, restore the dump.
3. Check: the restore ended clean; the copy's migration list is what the snapshot's labels say; the snapshot's app version is not newer than the image that will run it.
4. Swap: stop the live container, start a container on the new generation, wait for healthy. If it does not come up, the old generation is started again by itself.
5. The old generation is kept a week.

**Never:** dropping a live database, two restores at once, a restore with too little free disk, a newer bundle into an older app (5.16).

**Every week,** steps 1 to 3 run for every app into a throw-away generation, which is then removed. JulOS shows "last backup 03:10, last proven restore Sunday".

## 7. The way back when the core updates itself (7.8, point 2)

### 7.1 Two doers, never the same container

| | Apps | The core |
|---|---|---|
| What | everything installed from the catalog | the shared PostgreSQL, JulOS, the docker app with its filter, the proxy |
| Who does the update and the way back | the docker app, through the filter | a root-owned program on the machine, started by the helper |

Each core part is something the docker app needs in order to work or to be reached, so the docker app can never be what brings it back. It also cannot replace its own container in the middle of its own call. So the machine does the whole core update, forward and back. The filter refuses every call on a core container (section 5, rule 3), and the core program touches nothing but the stacks on its own list.

`ai` is a system app but not core: no update needs it. It is installed and updated like an app, only it cannot be removed.

**This reads two lines of decision 330 together:** "container control lives only in the docker app" and "the way back runs on the machine itself, for the core too". The reading here: apps through the docker app, the core on the machine. Whether the rule text needs a line for that is in section 13, point 1.

### 7.2 What the first line lays down

- **A root-owned folder with one stack file per core stack.** Every image in it is pinned by its fingerprint.
- **A root-owned folder for the state:** per stack the running fingerprint, the previous one, the ones that failed, and the note of an update that is being watched.
- **The core program** (working name `julos-core`) and its watch unit. Like the helper: the standard library only, fixed argument lists, no shell, no text from the caller. The helper stays as small as it is and only starts it.
- **The word `core`** in `/etc/julos-agent/permissions`. Never a default; the first line asks for it.
- **Both folders join the helper's protected paths,** so the word `files-root` can never change them.

### 7.3 The commands

| Command | Word | What it does |
|---|---|---|
| `core.status` | `core` | reads, per stack: the running fingerprint, the state (good, being watched, put back, needs a person), the last change |
| `core.update {stack}` | `core` | checks, fetches, starts, and hands over to the watch |
| `core.hold {on}` | `core` | the pause on the machine: while it is on, no update starts |

**The caller names the stack and the moment. It never names what to run.**

### 7.4 What `core.update` checks before it changes anything

1. The word `core`. The stack is on the list. No hold.
2. No other core update is being watched, and none ended in the last 20 hours (appendix B: never two in the same night).
3. The new fingerprint comes from the owner's catalog. The program reads the catalog itself, from the one fixed address (and checks the owner's signature, if he decides for one: question 2). The fingerprint is for the same image name, it is newer than the running one, and it did not fail here before.
4. The entry is not marked "cannot go back". For the database server it is the same main version.
5. The other core stacks are healthy, and the disk has room for the new image beside the old one.

### 7.5 The update and the watch

1. Fetch the new image by its fingerprint.
2. Write the note: the stack, the old fingerprint, the new one, the deadline. This happens before anything is touched.
3. Change one thing in the stack file: the fingerprint of that one service. Start it with Compose. Answer "started".
4. The watch unit starts because the note exists. It also starts after a restart of the machine, so an update that was cut in half is still finished or taken back.
5. **Good:** the container runs the new image, becomes healthy within five minutes and stays healthy for ten more, and every other core container stays healthy too. Then the new one is marked good, the old one becomes "previous", and the image before that is removed.
6. **Not good:** the old fingerprint goes back into the file and the old one is started. The new one is marked failed and is never tried again by itself.
7. **The old one does not become healthy either:** nothing more is tried. The state says "needs a person". That is a case for the owner and the first line.

Steps 4 to 7 need no JulOS, no docker app, no proxy, no database and no agent. The numbers are first proposals.

### 7.6 What makes going back possible at all

- **The previous image stays on the machine** until the new one is marked good.
- **A core release keeps the previous version working** on the changed database: it adds, and it never drops or renames in the same release. SELF-UPDATE.md already asks this of JulOS. A release that cannot keep it is marked "cannot go back" in the catalog and waits for the owner (question 5).
- **The way back for the core never restores a backup by itself.** It is the old image on the data as it is. A restore stays a step a person starts (SELF-UPDATE.md).
- **The database server:** small versions only; the old and the new one work on the same data.
- **A backup first** is the asker's duty: JulOS makes its own backup before its own update, and before the database server's update every app's bundle must be younger than a day. The core program cannot check this.

### 7.7 Who asks

- **First (step K1): a person,** in JulOS, with the two-step confirmation at the level "very dangerous". This alone gives JulOS's own update a button and a way back, which SELF-UPDATE.md could not offer without a socket.
- **Then (step K2): the docker app's update worker,** inside the window, by the table of appendix B: after the waiting days, one core stack a night, never in a night in which the machine's packages are updated. It asks JulOS over a system door; JulOS passes it to the agent, and the agent to the helper. This is the change of the rule "never by a schedule" that 5.19 names and decision 3 made.
- **When JulOS itself is down:** the owner runs the same command on the machine. Nothing else is needed.

### 7.8 What this does not solve

- **The helper and the core program themselves.** The first line installs and updates them (question 6).
- **The agent's own update and Docker's own update** (step 2.1).
- **A release that changes a core stack's file** (a new volume, a new container). In the first version such a release waits for the first line. Later the file can come from the signed catalog.
- **A new version that says it is healthy and is still wrong.** No health check sees that. The waiting days and the owner's eyes do.

## 8. Steps

Sizes as in section 11 of the system plan: S a session or two, M some days, L a week or more. They are guesses. Track D is the new repository; track K is JulOS's repository (the helper, the agent, the first line).

| Step | What | Size | Useful alone because | Done when |
|---|---|---|---|---|
| D0 | **Stock-taking and design.** What exists today (the store in JulOS's "Apps" app, the agent's container actions, the stacks that run). The filter's list, call by call. The catalog's place and form. A security review of sections 5 and 7 on paper | S | it settles the two risky designs before any code touches the socket or root | the design page is reviewed by the chief and a second reviewer; the owner's questions are answered |
| D1 | **Skeleton and the look.** The repository, sign-in through JulOS, the filter with reads only, one page "what runs on this machine" with fingerprint and health, and what the catalog has newer | M | one honest page of what runs and what is behind; mostly groundwork | `check-app.sh` green; the page looked at, 375 px and wide, light and dark; the filter's test refuses every call that is not a read |
| D2 | **The shared database.** The three kinds of user, a database with limits per app, the database page | M | two apps can share one server from this day, which saves memory | done-when 2 of section 2 |
| D3 | **Install and remove.** The catalog, the filter's writing calls with the two profiles, appendix C steps 1 to 7 and 12; linking (8) and the address (9) as JulOS and the proxy app are ready | L | "Install" works on a test machine | `todo` is installed and removed with no terminal; done-when 6 of section 2. Until D4 is done, only on test machines: an app without a backup is not for real data |
| D4 | **Bundles and restore.** Tasks, the backup tool, the nightly run, keeping by plan, the second place, restore beside with the swap, the weekly test | L | every installed app has a proven backup | done-when 3 |
| D5 | **Updates of apps with the way back.** Find, decide by appendix B, do, go back; the pause; the morning report | M | apps keep themselves up to date | done-when 4 |
| K1 | **The core's way back, asked by a person.** The core program, its watch, the helper's three commands, the first line lays down the stack files, "Update JulOS" as a confirmed action | L | JulOS's own update gets a button and a way back, long before the docker app is finished | done-when 5, for JulOS and for the database server |
| K2 | **The core updates by itself.** The docker app's worker asks inside the window; JulOS's system door; the report covers the core | M | decision 3 is then true for everything | a core test version is updated at night and reported; a bad one is put back and reported |
| D6 | **Taking over what runs today,** stack by stack; the stacks with folders of the machine last (5.14). The separate container manager goes with the last one. Design open: existing containers and volumes carry no label, so taking one over is a move with a short stop, from a root-owned list of what may be read | M per wave | each stack taken over is one less to look after by hand | one real stack runs from the catalog with its old data |
| D7 | **The one line** on the public website, and the first-start assistant | M | a fresh machine needs no hand work | done-when 1. Needs public images and the owner's yes for the script (12, points 7 and 12) |
| D8 | **Guest programs:** their own file in the catalog entry, their secrets, small versions by themselves (8.14) | L | finished programs of others get a tile, an address and a backup | one guest is installed, backed up and updated |

- **Builders.** One builder for track D, in this order. K1 by one JulOS builder; it needs only D0 and can run beside D1 to D5. Never more than these two for this app, so that the family stays at three.
- **Two gates.** A security review before D3's first writing call through the filter, and before K1 is merged, because it is root code.
- **Each step** ends with the chief's review and a merge into `dev`, as in the `ai` app.

## 9. What the base must give

Looked up on the base's `dev` (commit `9e0bb25`, newest tag `v1.0.3`).

| # | What | Why | For | Today |
|---|---|---|---|---|
| 1 | A pool size from outside (F8), and a clear error for "limit reached" and "statement stopped" | an app must stay below the connection limit its user gets | D2 | none: the driver's default applies; only the tests set a size |
| 2 | OPS-01's second shape and OPS-03's one-time link file, built and tested | the installer's template stands on them | D3 | agreed wording (decision 330), not built |
| 3 | A second container of an app in the rules: the filter | OPS-01 knows one container, and `check-app.sh` must accept a second project | D1 | not in the rules; `ai` has one already (its decision 16) |
| 4 | A timed worker (F6): at a time of day, once, a missed run caught up, one at a time, no polling | bundles, the update window, the weekly test | D4 | only `BackgroundService` with a fixed timer |
| 5 | A mark "cannot go back" on a migration, and the rule that a migration keeps the previous version working | the way back needs it, and the page warns before an update (5.17) | D5, K2 | DATA-02 says neither |
| 6 | The release writes the catalog entry: id, version, image fingerprint, the description, the mark of point 5, and what the app needs (memory, a shared or an own database) | 5.14: "each app's release writes its entry" | D3 | nothing |
| 7 | "Prepare for a backup" as a System service, and which folders are worth keeping (F9) | a clean bundle | D4 | nothing; today only `data` |
| 8 | The granting half of the connect protocol | linking this app with JulOS as `ai` does (A4) | D1 | planned for base 1.1 |

**Nothing to ask for health.** OPS-04 already names the id, the version and a status, answers 503 when the database is away, and the image carries the health check. So "healthy and names the new version" (5.17) is there.

By C-14: where the base lacks a part when a step needs it, this app builds it as a marked stopgap, tells the base chief chat, and removes it when the base has it.

## 10. What the host agent and JulOS must give

**The host agent (JulOS's repository)**

1. The word `core` and the three commands of 7.3. Never a default.
2. The core program, its watch unit and its two folders; both folders in the helper's protected paths.
3. The first line lays down the core stack files with fingerprints, the first user's password file and the networks.
4. The agent passes `core.*` on, names the ability in its hello, and reports `core.status` with its other reads.
5. HOST-AGENT.md: "never by a schedule" changes for `core.update` inside the window, and "recreating containers is left out on purpose" changes for the core stacks only.

**JulOS (the server)**

6. A system door for this app: ask for a core update (no person, inside the window, with the pause switch and a line in the history) and read `core.status`.
7. "Make your own backup now", callable before JulOS's own update.
8. The pause reaches this app and the machine (decision 4; 5.18 says "how is still to settle"). Proposal: one call to this app, and `core.hold` on the machine.
9. The store in the "Apps" app links to this app's install page and reads "installed" and "available" from it.
10. Messages from apps (part d of SCOPE-HUB.md), for the morning report.
11. A finding of the guard when an app's newest bundle is older than a day and a half, and when `core.status` says "needs a person".
12. JulOS's database user becomes an ordinary user on the shared server (6.1).
13. No core update in a night in which the machine's packages are updated; that window is JulOS's (step 2.1).

**The proxy app:** a door "give this app an address" (appendix C, step 9). Until it exists, the owner adds the address by hand.

## 11. Risks, most serious first

1. **The filter is new security code in front of the Docker socket.** One wrong line is root on the machine. Answers: an allow-list that refuses what it does not know; a test that lists every call of the pinned API version; a security review before the first writing call; the smallest program that does the job.
2. **The core program is root code that fetches and starts programs from the network.** Answers: the caller never names what to run; the same image name only; fixed argument lists; a review before it is merged.
3. **The catalog decides what every machine runs at night.** Whoever can write it, and push an image, owns the machines. Answers: exact fingerprints, the waiting days, and the owner's signature (question 2).
4. **The docker app holds everything of value:** every installed app's data, the installer's password, the key of the bundles. Answers: it is small; no writing tool for the AI; a fresh proof for every change; the pause; it cannot reach the machine or JulOS's keys.
5. **A way back that fails when it is needed:** the old image is gone, the disk is full, or the database has moved on. Answers: the previous image is kept; free disk is checked first; the release rule and the mark "cannot go back"; done-when 4 and 5 are tests, not hopes.
6. **One database server for many apps.** Its small update restarts every sharing app's database at once. The time limit is not hard against a hostile app, and one database can fill the disk for all. Answers: the window; apps must reconnect (a test); per-app backups with proven restores; a large app keeps its own server.
7. **The key of the bundles.** Lost, there is no backup; kept beside the bundles, there is no protection. Answer: the recovery key, shown once, in the owner's password manager and on the printed family page.
8. **Secrets pass through a task's environment** for some seconds. Only root and the filter's one client can read them there. A file handed over in a volume is the tighter way, if the review asks for it.
9. **Docker's own update restarts every container.** It belongs to the machine's packages (step 2.1) and must never fall into the night of a core update.
10. **The Docker API changes.** The filter pins one version and refuses unknown fields, so an engine update can stop installs until the filter follows. It fails closed.
11. **The label is the mark of ownership.** What was started by hand without it is never touched. A hand-made container that carries it by mistake could be.
12. **The size.** The system plan calls this step XL, on a small machine with at most three builders. The steps are cut so that the work can stop after each one and still be worth having.
13. **Public images and a public catalog.** Every release needs its privacy check, and nothing private may stand in the catalog (C-06).

## 12. The owner's questions

A ready form. Each question stands alone; the first option is the recommendation.

### Question 1 (header: Name)

**The new docker app needs a repository name until the old stack repository gives up the name `docker`. Which name should it have until then?**

- **`docker-app` (recommended).** It says plainly what the app is and that the name is not final. Inside, the app is called `docker` from the first day, so only the repository is renamed later.
- **`installer`.** It names the main job, but the app also does the backups and the database page.
- **`containers`.** It names what the app shows, but backups and guest programs are more than containers.

### Question 2 (header: Signature)

**Everything will update by itself at night, the core included. Today only the address proves that a new version really comes from you. Should every release carry your signature, which each machine checks before it installs anything?**

- **Yes, from the first release (recommended).** The release step signs the catalog entry with a key that lives only on your development machine, after your yes to the release. A stolen GitHub login alone can then install nothing on your machines. It costs about two sessions of work, and a lost key means one line by hand on every machine.
- **Later, before the one line is published.** Start with the fixed address and exact fingerprints. Add the signature before the script goes onto the public website.
- **No signature.** The fixed address, the exact fingerprint and the waiting days are the only guard.

### Question 3 (header: Backup tool)

**The backups of all apps must be encrypted, kept by a plan (seven days, four weeks, six months) and copied off the machine. Writing encryption ourselves is forbidden (C-13). May the docker app use the open-source backup program restic for this? It is a new tool, so it needs your yes.**

- **Yes, restic (recommended).** It encrypts everything, stores only what changed, and copies to a second place. It runs as a short-lived container from its official image, pinned by fingerprint.
- **No, only `age` for the encryption.** A much smaller tool. Keeping by plan, the copy and the checks are then our own code.
- **Decide later.** Until then the bundles stay unencrypted on the machine, and nothing is copied off it.

### Question 4 (header: Second place)

**Where should the second copy of the backups go, off the machine? You type the address and the key yourself.**

- **A storage in the house first, one outside later (recommended).** Nothing leaves the home at first. A fire or a theft would take both copies, so a place outside follows.
- **A storage service outside, at once.** It survives a fire. The data leaves the home, encrypted before it goes, and it costs a little every month.
- **In the house only.** The simplest, with no cover against fire or theft.

### Question 5 (header: Never alone)

**You decided that everything updates by itself. Three kinds of update cannot be taken back automatically: a new main version of the database server, a large version jump of a program of others, and a release that says its database change cannot go back. What should happen with these?**

- **They wait for your yes (recommended),** with a short reading of what changes.
- **They also run by themselves, after a backup.** Going back then means restoring that backup and losing what was written since.

### Question 6 (header: Helper)

**The small root program on each machine carries out the core updates and is the last guard. Should it update itself too?**

- **No, only when you run the one line again (recommended).** It changes rarely, and each change gets a security review. JulOS shows when a machine's helper is older than a release expects.
- **Yes, like the core.** No hand work, but nothing is left to stop a bad or forged update of this one program.

## 13. For the JulOS chief to settle

1. **The reading of decision 330** in 7.1: the machine's root program controls the core's containers, forward and back. If that needs a changed line in the rule text, it is the owner's yes (C-16).
2. **The container buttons of a machine's page** (start, stop, restart, fetch). Today the agent presses them through its own access to the socket (7.3). Proposal: on a machine with the docker app, the agent leaves the `docker` group, the buttons move into this app, and the hosts page reads its container list from this app. It changes what the owner sees, so it may be his question.
3. **Where the filter lives:** in this repository (the proposal), or beside the helper in JulOS's.
4. **The catalog's place, and who writes an entry.** Proposal: a small public repository of its own; each app's release writes its entry (5.14), and the release step signs it (question 2).
5. **The core program beside the helper** (the proposal), or the commands inside the helper's file.
6. **JulOS's system door for a core update:** one more scope on this app's one key, or a door of its own.
7. **Which of this app's reads become tools** for the AI.

## 14. Not checked

- Nothing was built or run. No line of this was tried against a real Docker or a real PostgreSQL.
- **Docker, from knowledge and not looked up now:** the fields in the body of "create container"; that a volume with driver options can be a folder of the machine; that labels cannot be changed after creation; that a container's details show its environment; that files can be copied into a container. D0 proves each with a test.
- **PostgreSQL:** the rights of a user that may make users (changed in 16; the family runs 18), and that a user can lift its own time limit.
- **restic.** Looked up today in its documentation: the official images (`restic/restic`, `ghcr.io/restic/restic`), the places it can write to (a local folder, SFTP, its own REST server, S3 and others, rclone), and that a lost password loses the data. Not looked up: its licence, its current version, the options for keeping by plan, and whether its image holds an SSH client.
- Whether the machine's Docker has Compose as the command the core program needs, and how the fingerprint of an image for several platforms compares with what a running container shows.
- JulOS's code beyond the helper; SCOPE-HUB.md; the proxy app's state, and whether it can give an address on request.
- The catalog's place, form and signature are a proposal, not a design.
- The sizes are guesses.
- No other chat has seen this page.
