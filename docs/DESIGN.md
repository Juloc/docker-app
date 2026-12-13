# The docker app: design

> **Replaced in part (slice 0a, 2026-12-07):** the app no longer talks to a filter in front of the Docker socket. By DECISIONS 51 and 65 it speaks the Engine API itself (`Integrations/Docker/`), and what the filter ruled (what is shown, what is protected, the log limits, the pinned API version) is C# with tests. Section 4 below describes the filter that was; where it says "the filter" for V1 (4.10), read `DockerAccess` and `DockerEngine`. Plan: [V1-BUILD.md](V1-BUILD.md).

Status: **the design of step D0, reviewed; the owner's answers of 2026-12-02 are in.** Step D1 is built (see `SCOPE.md`), and so is **V1** (section 4.10: the load, the logs, start and stop, and the pages of the UI Designer); the rest is not. Written on 2026-12-02 by the Jularr coordinator chat for the JulOS chief; the paper review it answers is `SECURITY-REVIEW-D0.md`, the scope beside it is `SCOPE.md`. Where a section says "the first draft" or "the JulOS chief settles", the chief's decisions of 2026-12-02 are in `DECISIONS.md`.

It answers three things:

- the owner's six answers of 2026-12-02 (JulOS `docs/DECISIONS.md`, commit `646c91d5`);
- the paper security review of 2026-12-02 (two reviewers, 16 findings): **section 9 answers every finding**, and **section 10 lists the risks that stay, each with its reason**;
- what was open in the first draft.

Looked up for this page: JulOS `dev` at `af477f4f`, the base's `dev` at `4c286d4` (newest tag `v1.0.3`), the Docker API description of version 1.57 (fetched from docs.docker.com on 2026-12-02), PostgreSQL 18's documentation, and probes on a real Docker 29.10.1 (section 8). Words as in the system plan: *fingerprint* is the exact digest of an image, *bundle* is one app's backup, *helper* is the root program of the host agent.

## 1. What changed since the draft

| The owner's answer (2026-12-02) | What it does to the design |
|---|---|
| 1. The repository is `docker-app` | the app's id inside stays `docker` |
| 2. **No release signature** | section 2: what stands in its place, and what it cannot do |
| 3. The backup tool is decided later; until then bundles stay unencrypted on the machine | section 6: plain bundle folders, no second copy yet, a gate before real data |
| 4. The second copy in the house first, outside later | the order is fixed; it starts when the tool is chosen |
| 5. Updates that cannot go back wait for his yes | sections 2 and 7: such an update never starts without a person |
| 6. The root helper updates only by the one line | section 7: the core program reports its own version; a release that needs a newer one waits |

**The six large changes that came from the review**

1. **The filter takes commands and builds every Docker request itself.** It never passes on a byte it was sent (section 4).
2. **The machine keeps its own copy of the catalog,** made by root, with its own clock. No guard takes a fingerprint from a caller (section 3).
3. **The first release installs only apps of one container on the shared database server.** So the filter never creates a network, and no database server is started through it.
4. **Ownership is a seal,** per app and per generation, checked on every use (4.4).
5. **Bundles are made by fixed tasks only,** with a deadline, and the app is stopped for the snapshot (section 6).
6. **The core update is queued and done by its own unit,** with the pin in a file of fixed grammar, a dump before the update, and a way back in two stages (section 7).

## 2. What replaces the signature

With a signature, a machine could tell the owner's release from a forged one. Without it, nothing on the machine can. So the design does three other things: it takes the choice away from every program that could be broken into, it makes a forged entry slow and loud, and it keeps the damage of one stolen login small.

**The rules**

- **T1. Two guards decide what may run:** the filter for apps, the core program for the core. Neither ever takes a fingerprint, an image name or a version text from a caller. A caller names an app and a version; the guard looks the rest up itself.
- **T2. The guards read the machine's own copy of the catalog** (section 3). Root makes it from the one fixed address. JulOS and the docker app can read it and cannot write it.
- **T3. The waiting days are counted by the machine's own clock,** from the moment the machine first saw a fingerprint. A date in the catalog counts for nothing. First proposals, as in appendix B of the system plan: 2 days for a family app, 5 days for a core part.
- **T4. Nothing in the catalog can shorten the wait.** A mark "security fix" on the owner's own images would be set by a forger first.
- **T5. The owner is told before anything runs:** "todo 1.4.2 was seen. It runs on Thursday." One tap is a veto. A veto only takes power away, so JulOS may set it. Lifting a veto needs root on the machine.
- **T6. The history only grows.** A version of an app keeps its fingerprint for ever, and a fingerprint keeps its version. A catalog that says otherwise is refused as a whole and reported. A guard never runs a version below the last good one.
- **T7. Where an image comes from is fixed on the machine,** in a root-owned file: one allowed place for the owner's images, where the name of an image is the app's id, and exact names for foreign images. The catalog cannot point an app at another place.
- **T8. "Now" needs a person and a second key.** Skipping the wait is possible only through JulOS's confirmed action (session, fresh second factor, two steps) together with the machine's word `core-now`, or as root on the machine. The answer-5 updates (cannot go back, a new main version of the database server) start only this way.

**Why "now" through JulOS is acceptable.** A thief with only the catalog has no session and no second factor, so he waits. A hole in JulOS alone can only hurry a genuine release. A thief with both has JulOS, which is the sign-in for everything, and can also hide the messages; the wait would not save that case either.

**For the catalog's own repository** (the JulOS chief settles it, section 11): no app's workflow may write it. Its own workflow reads each app's public release and asks the registry, and writes an entry only when both name the same fingerprint (the digest rule of JulOS's SELF-UPDATE.md). Then a hole in one app's repository can forge that app's entries and nobody else's.

**What this does not do.** Whoever controls the owner's GitHub account (the catalog's repository and the registry together) for longer than the waiting days, without being noticed, controls the machines. Nothing here prevents that. It is slower, louder and narrower than before. This is accepted risk A1.

**One question follows for the owner** (section 11, question A): four of his own images hold great power: JulOS (the sign-in for everything), the docker app and its filter (the Docker socket), and the proxy (it sees every connection). Decision 3 says they update by themselves. Without a signature the reviewers advise that these four wait for one tap. The design supports both: step K1 is "a person asks", step K2 is "by itself", and which images K2 covers is one line of a root-owned file. PostgreSQL is not in question: its image is not the owner's, so a stolen login of his cannot forge it.

## 3. The machine's copy of the catalog

**Why on the machine.** The filter has no network at all (4.1), and the core program must not trust what a caller hands it. So one place on the machine reads the catalog, and both guards read that place.

**How it is made**

1. **Fetch, without rights.** A unit with no rights (its own throw-away user, no access but the network and one spool folder) fetches the catalog from the one fixed address, over TLS with the system's certificates. At most 256 KiB. It runs twice a day and on request (`core.refresh`, at most once a minute).
2. **Check and merge, as root.** The core program reads the spool file strictly: valid UTF-8, no key twice, only known keys, every value by its pattern (4.3). It compares it with the history (T6). New fingerprints are appended to the history with the machine's time.
3. **Write the view.** One root-owned file, readable by all: per app the versions seen, each with fingerprint, first seen, "may run from", vetoed or not, allowed now or not.

**Who reads the view:** the filter and the docker app (a read-only mount in their root-owned stack file), and JulOS through `core.status`.

**A catalog that is refused** changes nothing: the last good view stays, and the status says "catalog refused" with a fixed reason code. JulOS's guard makes a finding of it.

**What a guard reads from an entry:** the app's id, the version, the fingerprint, the mark "cannot go back", the lowest version of the core program it needs, and for an app its memory and process numbers. Names, descriptions and notes are for pages only. They never reach a file name, a command line or a log line of a guard.

**A fresh machine.** What the catalog holds when the first line runs counts as seen long ago, because the first line itself comes from the same place at the same moment. After that, every new fingerprint waits.

**The files** (all root-owned; the first line lays them down)

| File | What | Grammar |
|---|---|---|
| sources | the one allowed place for the owner's images, and the exact names of foreign images | fixed lines, written by the first line only |
| history | every fingerprint ever seen: app, version, fingerprint, first seen | one line each; lines are only added |
| veto, allow-now | fingerprints the owner stopped, or let run at once | one fingerprint per line |
| view | what the guards read | written new after each merge: temp file, sync, rename |

## 4. The filter (replaced by DECISIONS 65: see the note at the top)

### 4.1 Where it sits

- **A unix socket, no network.** The filter's container has no network interface. It listens on a unix socket in a small volume that only the filter and the docker app mount. Both mounts stand in the root-owned stack file, and the filter never gives that volume to a container it creates.
- **The kernel says who calls.** On every connection the filter asks the kernel for the caller's user id (peer credentials) and takes only the docker app's. That is the belt the review asked for, with no secret to keep.
- **It runs as an ordinary user** with one extra group: the Docker socket's (the filter design; the app itself runs as root with one right since decision 140). Read-only file system, no capabilities, no new privileges, the default seccomp profile.
- **The standard library only, no shell, one file.** Proposal: Python, like the helper, whose shape it copies. The other way is .NET with the framework only. Section 11, point 2.

### 4.2 How it is spoken to

One connection is one request, like the helper: **one line of JSON in, lines of JSON out** (progress lines, then one result with a fixed code). There is no HTTP on this side, so the review's finding on request smuggling has nothing to attack.

- The line is at most 16 KiB. It must be valid UTF-8 and one JSON object, with no key twice, no unknown key, no `null`, no number with a fraction, and nothing after it.
- Keys are matched exactly. `"App"` is an unknown key and is refused.
- One writing command per app at a time (`busy` otherwise), and at most two tasks at once.

### 4.3 The commands

A caller can say only this. Everything else in a Docker request is made by the filter.

| Command | Fields | What the filter does |
|---|---|---|
| `ping` | none | its version, the pinned API version, whether Docker enforces limits, free disk |
| `list` | none | the sealed things only: per app its generations with state, health and version |
| `inspect` | app, gen | state, health, exit code, restarts, version: fixed fields, never the environment |
| `logs` | app, gen, lines | the last lines, at most 200 lines, 256 KiB and 10 seconds; never a live stream |
| `watch` | none | a thin stream of start, stop and health changes of sealed containers, one caller at a time. It replaces polling |
| `image.fetch` | app, version | fetches the image the machine's catalog names for that version, if it may run (section 2) |
| `image.remove` | app, version | never the running one and never the last good one |
| `volume.create` | app, gen, kind | kind is `data` or `secret`; the name is made by the filter |
| `volume.remove` | app, gen, kind | never one a container uses, never the live generation |
| `app.create` | app, gen, version, mode | mode `live` or `test`; builds the one container of that generation (4.5) |
| `app.start`, `app.stop`, `app.remove` | app, gen | stop waits at most 60 seconds; remove only when stopped |
| `task.prepare` | app, gen, kind | makes a fresh, empty volume belong to the app's user |
| `task.secret` | app, value | writes the database password files into the app's secret volume, once |
| `task.link` | app, gen, value | writes the one-time link file into that generation's `data` (OPS-03) |
| `task.dump`, `task.pack`, `task.finish` | app, gen, bundle | make one bundle (section 6) |
| `task.verify`, `task.restore`, `task.unpack` | app, gen, bundle | check a bundle and fill a new generation from it |
| `bundle.list`, `bundle.remove` | app (and bundle) | lists an app's bundles; removes one, within the floor of 6.4 |

**The patterns** (a value must match as a whole)

| Field | Pattern |
|---|---|
| app | `[a-z][a-z0-9-]{0,31}`, and not a reserved word (`postgres`, `julos`, `docker`, `proxy`, `filter`, `core`, `web`, `db`) |
| gen | a whole number from 1 to 9999 |
| version | three numbers with dots, each up to five digits, no leading zero |
| bundle | a time stamp `YYYYMMDDTHHMMSSZ` |
| value | 20 to 128 characters of `A-Z a-z 0-9 _ -` |

No command has a field for an image, a fingerprint, a name, a path, a network, a label, a user, an environment entry or a command line.

### 4.4 Names, labels and the seal

- **Names are made by the filter:** `app-<id>-g<n>` for a container, `app-<id>-data-g<n>` and `app-<id>-secret` for volumes, `task-<id>-<kind>-<random>` for a task. No name from a caller, ever. Every name starts with `app-` or `task-`, so none can be `postgres`, `julos` or `proxy`.
- **One alias, set by the filter:** a live app container is known on the network `web` as `app-<id>`. So the proxy finds the app under one name through every generation. A caller cannot ask for an alias. Tasks and test containers get none.
- **Networks are named by their full id,** which the filter looks up once at its start for `web` and `db`. The filter never creates a network.
- **Four labels:** the kind, the app's id, the generation, and the seal. A task carries a fifth: its deadline.
- **The seal** is a keyed checksum (HMAC-SHA-256 from the standard library) over kind, name, app and generation, with a key in a root-owned file that only the filter reads. A thing without a valid seal is not ours and is never touched. That also covers a hand-made container that carries the family's labels by mistake.
- **Every use goes: name, one look, full id, check, act.** The filter looks the generated name up once, checks the seal against the app and generation of the command, and acts on the full id.
- **Creating a volume:** the name must not exist before; after creating, the labels in the answer must be the ones sent. (Docker answers "created" for a volume that already exists and keeps the old labels: probe P7.)
- **No volume without a name.** Before creating a container the filter reads the image's own list of volume paths. Each must be covered by a mount the filter makes itself, or the create is refused. After creating, the container's mounts must be exactly the ones the filter sent, or the container is removed at once with its nameless volumes (probe P11).

### 4.5 The two kinds of container

| | An app's container | A task container |
|---|---|---|
| Image | `<fixed place>/<id>@sha256:…` from the machine's catalog, for the version asked | the shared database server's own pin, from the root-owned pin file (7.2) |
| Checked before | the image names a user that is not root, and has a health check | nothing; the pin is the machine's own |
| User | the image's own | fixed per kind (6.3) |
| Command | the image's own | a fixed argument list per kind (6.3) |
| Environment | three entries, made by the filter: the database of this generation, the password file, the data folder | fixed per kind; the one `value` only in `task.secret` and `task.link` |
| Mounts | `data` of this generation; `secret`, read-only | only what that kind needs, derived from app, generation and bundle |
| Networks | `web` and `db`; in mode `test` only `db` | `db` for a dump or a restore; none for everything else |
| Restart | `unless-stopped`; in mode `test` never | never |
| Limits | memory, CPU and processes from the catalog entry, never above the machine's caps; no swap | fixed per kind |
| Always | all capabilities dropped; no new privileges; logs in Docker's own file form, capped at 3 files of 10 MB | the same; a read-only file system; a memory file system over the image's volume path. **One exception:** `task.prepare` and `task.secret` run as the container's root with the single capability to change a file's owner (6.3) |
| End | stopped and removed by command | waited for until its deadline, then killed; always removed with its volumes |

Appendix A lists **every field** of "create container" in API 1.57 and says what the filter sends for it. 33 fields are sent; 135 are never sent.

### 4.6 Images

- `image.fetch` sends one thing: "fetch `<name>@sha256:<64 hex>`". No other parameter of that call, and no sign-in header (the images are public).
- A container is always created from the full reference, never from a local image id. Docker would accept an id (probe P12b), so the filter never sends one.
- An image may run when the view says: seen, waited or allowed now, not vetoed, and its version is the last good one or higher (T6).

### 4.7 Limits

The caps stand in a root-owned file, first proposals:

| Cap | Value |
|---|---|
| Memory of one app | what its entry asks, at most 2 GiB; swap off |
| Processes of one app | what its entry asks, at most 1024 |
| Apps | 40 |
| Generations of one app | 3: the live one, the previous one, one being made |
| Tasks at once | 2 |
| Free disk | below 10 % or 5 GiB, nothing is fetched or created |

At its start the filter asks Docker whether it enforces memory and process limits. If not, it refuses every writing command, unless the root-owned file says "limits not enforced" (a development machine).

### 4.8 What the filter says to Docker

- **It builds every request itself:** a fixed method, a path from constants and checked values, the version `/v1.57` always in front, one request per connection.
- **It writes every body itself,** as plain ASCII with the exact field names of the API description. So the way Docker reads JSON cannot be turned against it: Docker takes `hostconfig` for `HostConfig`, takes the last of two equal keys and ignores unknown fields (probes P1 to P4), but it never sees a caller's bytes.
- **20 of the API's 108 calls are ever made** (appendix B). `exec`, attach, copying files, build, commit, push, plugins and swarm are not among them.
- **Answers are read with limits:** a size cap, a time cap, and only named fields are taken. The progress of a fetch is turned into the filter's own short lines.

### 4.9 Tests, before the first writing command

1. **From the API description:** for each of the 168 fields of "create container", a test checks that the filter sends it only as appendix A says. The same for the parameters of every call it makes. A new API version makes this test fail until a person has looked.
2. **Fuzzing the front door** with broken lines: keys twice, wrong case, escapes, `null`, long input, bytes that are not UTF-8.
3. **Against a real Docker:** every command, and every refusal of 4.4 to 4.7.
4. **A security review** of the file, as for the helper.

### 4.10 V1: the load, the logs, start and stop of what runs

V1 of the docker app is the "what runs" part (no installs, no updates, no backups: those are V2). It needs the filter to read the load and the logs and to start and stop. These commands exist in the filter today; the table of 4.3 stays the design of the later steps.

| Command | Fields | What the filter does |
|---|---|---|
| `stats` | none | the load of every running container it may show, from `GET /containers/{id}/stats` (a look of about a second each, eight at once): CPU in tenths of a per cent of one core, memory without the cache, and the counters of network and disk, which only grow (the app makes rates from two looks); and the machine's cores, memory and the disk Docker lives on |
| `logs` | name, lines (1 to 200) | the last lines of one container it may show: at most 256 KiB read and 10 seconds. Each line is cut to 500 characters and loses colour codes and control characters |
| `logs.follow` | name, lines (0 to 200) | the same lines, then the new ones as they come, one JSON line each, for at most two minutes; two at once; the caller asks again. It ends at once when the caller has gone |
| `container.start`, `container.stop`, `container.restart` | name | one container it may show; progress lines (`begin`, `done`, `unchanged`, `failed` for the phase `stop` or `start`), then one result |
| `project.start`, `project.stop`, `project.restart` | project | every container of one Compose project, in the order of the Compose label `depends_on` (a container after what it depends on; a stop in the reverse order) |

- **Writing is narrow.** The only POSTs the filter ever sends are `start` and `stop (t=10)` of one container by its full id (`ALLOWED_POST`); a restart is a stop of what runs, then a start of all, in the order above, so the app sees both steps. No field carries an option of Docker, a signal, an image or a command.
- **Only what the filter may show** can be started or stopped (the same label filter as a read, 4.4 and DECISIONS 10): a container with no family label and no Compose project is `not_found`.
- **Protected things are refused** with the code `protected`, before Docker is asked for anything: the names and projects of `FILTER_PROTECTED` (comma separated; the root-owned stack file of the machine lists the core's: JulOS, the proxy, the shared database server), and **the filter's own Compose project**, found by its own container id (`HOSTNAME`). So the docker app can never stop itself, its database or the filter. A stack that holds only apps of this machine is free to stop.
- **A restart finishes what it began.** Once the stop phase has begun, the start phase runs with a call of its own (no look at the caller, 60 seconds for each container), also when the stop phase ended on a deadline, a caller that left, or Docker away; the first error is still the answer. A container that cannot be started is `failed`, never a reason to leave the others stopped.
- **Protection fails closed.** The filter must find its own container (its hostname is the short id of a visible container). If it cannot, every start and stop is refused with `self_unknown` and the reason is logged; a name of `FILTER_PROTECTED` that is no plain name is logged and ignored.
- **The logs of protected containers** (the names of `FILTER_PROTECTED` and the filter's own project) may hold setup codes. `logs` and `logs.follow` refuse them (`protected`) unless the caller sends `protected_ok: true`; the app sends it only for a person with `docker.write`, and keeps the feed of such a person apart.
- **Readers cannot starve writes.** One of the four command slots is kept for writes; `logs` answers are kept 3 seconds per container and at most 20 uncached reads are made in 10 seconds (`busy` beyond).
- **One writing command at a time** (`busy` otherwise); a command has 150 seconds in all; a container that does not stop in 10 seconds is killed by Docker.
- **Audited twice.** The filter logs every command with the checked name and its result code (`filter: container.stop todo-app-1 ok`); the docker app writes its own audit line before it starts and when it ends (4.11: `docker.action.start` and the end line).
- **Logs are as secret as the program that wrote them.** A log may hold a token that a program printed. The filter cannot tell, so the page of a container's logs needs `docker.read`, which only the owner and the administrator have, and the filter shows the logs of the containers it may show only.
- **Not here:** `exec`, attach, kill, remove, create, pull. Nothing in V1 builds a container or fetches an image.

### 4.11 V1 in the app: the pages, the services, what is live

The pages are those the owner approved in the UI Designer (the app `docker-app`): **What runs** (`/`), **a stack** (`/stacks/{name}`), **a container** (`/containers/{name}`), **an action** (`/actions/{id}`, the two sheets "running" and "done"), **Updates & Backups** (`/updates`, shows only) and the pages of the databases, unchanged. Made from the base's parts and the kit's classes (`NumberStrip`, `Card`, `Meter`, `Badge`, `LiveRegion`, `PostButton`); the few parts the catalogue lacks are stopgaps in `Components/` that write kit classes only (DECISIONS 38).

| Layer | What |
|---|---|
| `Integrations/` | `FilterClient` (one line in, progress lines, one result; a name is checked before it is sent), `MachineSnapshot` (every 20 s), `LoadSnapshot` (every 5 s while somebody has looked in the last ten minutes, every minute otherwise; rates from two looks; one average per minute for ten minutes, in memory), `LogFeed` (one follower of `logs.follow` per container that is open, at most two), `ActionRunner` (the jobs) |
| `Service/` | `ReadMachine`, `ReadLoad`, `ReadLogs` (shows secrets: never a tool), `ReadUpdates`, `ReadAction`, and **`StartAction`**: `docker.write`, no step-up since DECISIONS 67, never a tool |
| `Logic/` | pure: `LoadMath` (filter answer to raw numbers, rates, minutes), `StackMath` (chips, the state of a stack, what needs a look), `ActionPlan` (steps, progress, health), `Display` |
| `Pages/` | one class per page and one `Part` per live region |

**An action, step by step.** The person presses a button on the page of a stack or a container (a `PostButton` posting `do=restart|start|stop` to that same page). The service checks the input, then asks for the fresh proof (AUTH-15: the base leads to the confirm page and back; one press is enough), then `ActionRunner` writes a line to the security history (`docker.action.start`: who, the verb, the scope, the name; **if that line cannot be written, nothing starts**), makes a job and answers its id. The page leads to `/actions/{id}`. The job sends one command to the filter and turns its progress lines into the steps *stop*, *start*, *check health* (a restart has all three, a start has the last two, a stop the first). After the filter's last line the app looks at the machine every two seconds, for at most a minute, until every container of the action runs and is not unhealthy (a container without a check counts as healthy after three seconds). The job ends as `ok`, `failed` (a container could not be started or stopped), `unhealthy`, or the filter's own code (`protected`, `busy`, `unreachable`, ...); a second line (`docker.action.done` or `docker.action.failed`, with the outcome and the seconds) closes it. One action runs at a time. A job lives in memory for an hour, at most twenty.

**What is live, and how.** Four pieces of the pages are `LiveRegion`s of a `Part` (the base's one fragment function; without script a page is its state at load): the body of "what runs" and of a stack, the load and details of a container, its log, and the body of an action. The worker (or the job, or the log follower) says `PublishRegion`; the browser asks the part again and replaces what changed. Streams: `/api/live/machine`, `/api/live/logs/{name}`, `/api/live/action/{id}`, each guarded like a page.

**Where V1 differs from the design pages (and why)**

- The action sheet has no step "get a new image": nothing is fetched in V1 (updates are V2). It has *stop*, *start* and *check health*.
- On "Updates & Backups" the three numbers are *newer images*, *up to date* and *not in the catalog*; "backed up" and "without a fresh backup" need backups (V2). The list of the last backup of each app is a line that says backups come in version 2.
- The sub line of a container has no badge in its head; the state and the health are the first lines of "Details" and badges in the stack's list.
- The CPU of a stack or a container is shown as its share of the whole machine's processor, so that the bars of the stacks, the containers and the machine mean the same.
- The memory bar of a stack is its share of the machine's memory; the bar of a container is its share of its own limit (or of the machine's memory when it has none).
- The network and disk bars are drawn against 10 MB/s (a rate has no natural top); the words say the real number.

**Not checked on a real machine (for this slice):** a restart of a real Compose stack with health checks of its own through the whole chain (the filter was run against a real rootless Docker 29 with a throwaway project of two containers: stats, logs, follow, start, stop and restart worked); the load numbers on a host with correct cgroup accounting (the development machine's Docker reports the same memory for every container); the pages with script in a real browser beyond the walkthrough.

## 5. Databases

### 5.1 Networks and who may sign in from where

The first line lays down three networks with fixed address ranges: `web`; `db`, which has no way out; and `db-admin`, which has no way out and holds only the database server and the docker app.

The server's sign-in file (`pg_hba.conf`) is a root-owned file, read-only in the server's container:

| Who | From where | Allowed |
|---|---|---|
| the server's first user | the socket inside its own container | yes |
| the server's first user | any network | no |
| the installer | `db-admin` | yes, with its password |
| the installer | anywhere else | no |
| every other user | `db` | yes, with its password, and only to databases it may open |
| anybody | anywhere else | no |

### 5.2 The users

| User | Made by | May |
|---|---|---|
| the first user | the server itself | everything; used by no program in normal running, only by the core program through the server's own socket |
| `installer` | the first line | make users and databases. **It can act as every user it made, so it can read every app's database** |
| `julos`, `docker`, `proxy` | the first line | their own database |
| `app_<id>` | the installer | open the databases `app_<id>_g<n>` and no other; make no database and no user |

- **Why the installer can read all app data.** PostgreSQL 18 says: to make a database owned by another user "you must be able to SET ROLE to that role", and a user that may make users "can gain access to the created role by simply granting that role back to themselves". The draft's "nothing else" was too strong, as the review said.
- **What the installer cannot reach:** the first user, and the users the first line made. So JulOS's database stays outside (PostgreSQL: such a right gives no "power over SUPERUSER roles", and only over users it was granted).
- **Names:** a dash in an app's id becomes an underscore. Every app user and database starts with `app_`, so none can be called like a core one.

### 5.3 Making a database

The docker app does it itself as the installer, over `db-admin`, with no container:

1. make `app_<id>`: sign-in allowed, a connection limit, no other right;
2. make `app_<id>_g<n>`, owned by that user;
3. take every right on that database away from everybody else;
4. set the user's defaults: the longest time of one statement, of an idle transaction, and of a wait for a lock.

The password is made by the docker app, given once to `task.secret`, and then forgotten. The docker app keeps no app's password. (In D2 there is no install task yet, so the page shows the password once instead: [DECISIONS](DECISIONS.md) 29.)

**The order of an install,** in the filter's commands: `image.fetch`; `volume.create` for `secret` and for `data` of generation 1; `task.prepare` for both; `task.secret`; `task.link`; `app.create`; `app.start`.

**The connection limit** of an app's user is its two pools plus two: one for the dump, one spare. So a dump cannot push the running app into "too many connections".

**Honest limits.** The time limits are defaults that the app's user could lift for itself. PostgreSQL calls its connection limit "enforced approximately". There is no limit for the size of a database (A6).

### 5.4 An install that exists today

Today JulOS's user is the first user of its server. PostgreSQL does not let a server's first user lose its rights (from memory, not looked up). So for an existing install JulOS's data moves once, by dump and restore, into a database owned by an ordinary `julos`. This is work of track K with its own test. A fresh install by the first line starts right.

## 6. Bundles and restore, without a tool

### 6.1 What a bundle is now

One folder per bundle in the bundle store, `<app>/<time stamp>/`, with three files:

- `db.dump`: `pg_dump` in its custom form;
- `data.tar`: the `data` volume;
- `manifest.json`: the app, version, fingerprint, generation, time, the size and SHA-256 of both files, and the filter's seal over all of it.

A bundle is written into `<time stamp>.partial` and renamed when it is complete. So a half bundle is never taken for a whole one.

**Not encrypted,** by the owner's answer 3. On the machine this shows nothing that the live volumes on the same disk do not show. It matters the moment a bundle leaves the machine, so **no bundle leaves the machine until the tool is chosen.**

### 6.2 The order, and why the app is stopped

1. stop the app (`app.stop`);
2. `task.dump`, then `task.pack`;
3. start the app again;
4. `task.finish`: the checksums, the manifest, the seal, the rename.

The dump and the copy of the folder are taken at different moments. If the app runs in between, the bundle can hold a row without its file. So the app is stopped for the snapshot: some seconds each night for a small app. When the base offers "prepare for a backup" (F9), an app that has it can stay up. Before an update the app is stopped anyway.

### 6.3 The tasks

Every task runs the shared server's own image, so the tool always matches the server. JulOS's own stack already starts that image once only for its tools.

| Task | Runs as | Mounts | Network | The fixed command |
|---|---|---|---|---|
| `task.prepare` | the container's root, with one capability: change owner | one fresh, empty volume | none | makes the volume's top folder belong to the app's user |
| `task.secret` | the same | the app's secret volume | none | writes two files from the one value and gives each its owner: the password file for the app, and a password file for the dump |
| `task.link` | the app's user | `data` of that generation | none | writes the one-time link file |
| `task.dump` | the task user | the bundle's `.partial` folder; the secret volume, read-only | `db` | `pg_dump`, custom form, as the app's own user, one connection, with a wait limit for locks |
| `task.pack` | the app's user | `data`, read-only; the `.partial` folder | none | `tar` |
| `task.finish` | the task user | the `.partial` folder | none | SHA-256 of both files, writes the manifest, renames the folder |
| `task.verify` | the task user | the bundle, read-only | none | SHA-256 again, compared with the manifest |
| `task.unpack` | the app's user | the bundle, read-only; the new `data` | none | `tar` |
| `task.restore` | the task user | the bundle, read-only; the secret volume, read-only | `db` | `pg_restore` into the new, empty database, as the app's own user |

- **Never `psql`, never plain SQL, never more than one connection.**
- **No password in a task's environment,** except once at install: `task.secret` gets the new password as its `value` (A7). Every later task reads the password file from the app's secret volume.
- **Every task has a deadline** in a label. The filter waits for it, kills it at the deadline and always removes it. At its own start the filter removes every sealed task it finds. So no stopped container keeps a secret.
- **The bundle store is given to these tasks only.** No app container and no other task ever gets it.
- **Why two tasks run as root.** A fresh volume belongs to root, and the app's user could not write into it. So `task.prepare` and `task.secret` run as the container's root with one capability, "change owner", no network, a read-only file system and only that one volume. JulOS's own stack uses the same image for the same job today. "The app's user" is the number the app's image names; it must be a number.
- **The bundle store** belongs to a task group, and every bundle task runs with that group. This is a builder's detail to prove in D4.

### 6.4 Keeping and removing

- **The plan** (seven days, four weeks, six months) is logic in the docker app, with tests.
- **The floor is in the filter.** `bundle.remove` removes one bundle folder and refuses when the bundle is one of the newest three of that app, when it is younger than a day, when fewer than three would be left, or when the name does not match the time-stamp pattern. A bug in the plan can then never empty the store.

### 6.5 Restore, and the weekly test

1. `task.verify`: the seal and both checksums.
2. A new generation: an empty database (by the installer), an empty `data` volume.
3. `task.unpack` and `task.restore`.
4. `app.create` in mode `test`: the app starts on the copy with only the database network, so it reaches nothing and nobody. Its own health check must say healthy. The base's migrator checks every applied script at start, so this also proves that the app accepts the restored database.
5. Stop and remove the test container.
6. For a real restore: stop the live container, `app.create` in mode `live` on the new generation, start, wait for healthy. If it does not come, the old generation is started again by itself. The old generation is kept a week.

**Every week** steps 1 to 5 run for every app, into a throw-away generation.

**Never:** dropping a live database, two restores at once, a restore with too little free disk, a newer bundle into an older app.

### 6.6 What this does not give yet

- **No cover against a dead disk or a stolen machine.** The second copy starts when the tool is chosen (answers 3 and 4). Then: in the house first, outside later.
- **So a gate:** an app whose data matters is not moved onto the docker app before the second copy runs (step D6).

## 7. The core program

### 7.1 What it is

A root-owned program on the machine (working name `julos-core`), beside the helper, in the helper's style: the standard library only, fixed argument lists, no shell, no text from a caller in a path, a file name or a log line. The helper only starts it. The owner can run the same commands as root on the machine.

It does four things: it keeps the machine's copy of the catalog (section 3), it updates a core stack, it watches the update and takes it back, and it says what happened.

It reports its own version. A release that needs a newer core program waits, and JulOS shows "run the first line on this machine" (answer 6).

### 7.2 What the first line lays down

- **One stack file per core stack,** root-owned, never changed by any program. It names its images as `${IMAGE_<service>}`.
- **One pin file** with a fixed grammar: one line per service, `IMAGE_<service>=<name>@sha256:<64 hex>`, and nothing else. This is the only file an update changes: written new to a temp file, synced, renamed.
- The files of section 3, the filter's seal key and caps, the database server's sign-in file, the three networks.
- The units: the fetch without rights, the merge, the work unit, and one that starts the work unit when a note of an unfinished update exists (also after a restart of the machine). No unit name contains text from a caller.

**The base's rule OPS-02** (no variables in a Compose file) is for an app's own file. A core stack file needs one variable per image, because the other way is editing YAML as text with a value from the network, which the review rightly refused.

The core program refuses to work when a folder above its files is not root's or can be written by anybody else.

### 7.3 The commands

| Command | Word | What |
|---|---|---|
| `core.status` | `core` | per stack: the running pin, the state, the last change; the catalog's state; the program's version |
| `core.update {stack}` | `core` | queues an update that obeys the waiting days |
| `core.update {stack, now}` | `core-now` | queues an update that skips the wait: a person's yes (T8, answer 5) |
| `core.hold {on}` | `core` | the pause on the machine |
| `core.veto {app, version}` | `core` | stops one fingerprint; it only takes power away |
| `core.allow {app, version}` | `core-now` | lets one app version run before its wait ends |
| `core.retry {stack}` | `core-now` | lifts the mark "put back" |
| `core.refresh` | `core` | reads the catalog now, at most once a minute |

`stack` and `app` are compared for equality with the names found in the root-owned folders and the view. No caller's text is ever joined into a path.

By hand, as root only: lifting a veto, and `restore-last-good`.

### 7.4 An update, step by step

**In the helper's connection:** check the word, check the stack's name, write the request (a file created under a lock, and only if none exists), start the work unit without waiting, answer "queued". The connection can die; nothing depends on it.

**In the work unit, under one lock:**

1. **Checks.** No hold. No note of another update. The last core update ended more than 20 hours ago. The view names a version for this stack that is higher than the running one, not vetoed, not marked "put back", and waited for (or `now`). An entry marked "cannot go back" needs `now`. For the database server: the same main version. The other core stacks are healthy. The disk has room for the image and the dump.
2. **Dump.** The core program dumps the stack's own database into a root-only folder, with one fixed `pg_dump` through the server's own socket. For the database server itself: everything, with `pg_dumpall`. It needs no JulOS. No dump, no update.
3. **Fetch** the image by its fingerprint, with a fixed, empty Docker configuration.
4. **Note.** Stack, service, old pin, new pin, the phase. Created only if none exists.
5. **Swap the pin** and start the one service with Compose: a fixed project, a fixed folder, the pin file as the only variables, without touching the other services.
6. **Watch** (7.5).

### 7.5 The watch

- **The clock starts when Docker answers and the container runs,** not when the note was written. After a restart of the machine the clocks start again; after three restarts the update counts as not good.
- **"Runs the new one"** means: the container was made from exactly the pin's text. (Docker keeps the reference a container was made from: probe P12. No comparing of image ids is needed.)
- **Health** comes from the health check in the root-owned stack file or, where that has none, from the image. **No health check at all means not good.** (The official PostgreSQL image has none of its own; the stack file gives it one.)
- **The changed service is judged first:** healthy within five minutes, and still healthy ten minutes later.
- **Then the others,** with five minutes of grace after the changed one is healthy, because apps must connect again after the database server restarts. A stack that was unhealthy before never counts against the update; with one unhealthy, the update did not start at all.
- **Good:** the new pin is marked good, the old one becomes "previous", the image before that is removed, and the note goes.

The numbers are first proposals.

### 7.6 The way back, in stages

1. **The old pin.** Back into the pin file, start, wait five minutes for healthy. The new version is marked "put back" with a reason, and is not tried again until a person lifts the mark.
2. **The old pin and the dump of step 2.** If the old version does not become healthy, it has met a database the new one changed. The core program restores the dump **beside** the live database, stops the service, renames the live database to "failed" and the restored one into its place, and starts the old version. The failed database is kept a week. What was written in those minutes is in it, for a rescue by hand.
3. **Needs a person.** If that fails too, nothing more is tried. The state says so, and the owner needs the machine.

- **Stage 2 is automatic.** That changes one line of JulOS's SELF-UPDATE.md ("a restore stays a manual step"), which was written before decision 3 asked for an automatic way back. Section 11, point 5.
- **For the database server itself** there is no stage 2: the old small version works on the same data. If it does not, the full dump is there for a rescue by hand.
- **What stage 2 does not bring back:** a core app's `data` folder (A11).
- **Done-when 5 gets a second test:** a core test version with a migration that breaks the old version on purpose must end in stage 2, healthy.

### 7.7 What the helper must change

The review found three ways to switch the way back off through the helper as it is today. All three are in JulOS's repository.

1. **The `service` verb** must refuse every action on the core's and the catalog's units, as it refuses stop and restart for the agent's own. Today a machine with the word `services` could stop the watch.
2. **The protected paths** must also protect the folders above them and the unit files and drop-ins of these units. Today only a path and what lies below it is protected, so a folder above can be renamed and made new.
3. **A list of files that are never read** through `files.read`: the seal key, the first user's password file, the dump folder, the bundle store.

**And two rules for a machine that has the word `core`:**

- **The agent has no Docker socket there** (not in the `docker` group; the word `docker` and `core` exclude each other). The container buttons of that machine's page move into the docker app.
- **The word `files-root` there means: this machine trusts JulOS and its agent as root.** No list of protected paths can change that, because that word may write any file. The core's guards then still stop a forged catalog, but not a hole in JulOS. The first line says so when both words are asked for. Section 11, point 4.

## 8. What was proven on a real Docker

Docker 29.10.1 (API 1.57, lowest 1.40), a daemon without root rights on the development machine. Containers were only created, never started, and everything was removed.

| # | Probe | Result |
|---|---|---|
| P1 | keys in lower case: `hostconfig`, `privileged`, `binds` | accepted and applied |
| P2 | the same key twice | the last one counts; two `HostConfig` objects are merged |
| P3 | a key written with an escape (`Privileged`) | accepted and applied |
| P4 | unknown fields | ignored, no error |
| P5 | `null` for `HostConfig`; a second object after the first | `null` is accepted; the second object is refused |
| P6 | paths: no version, `//`, `..`, a trailing slash, a percent-escape, a wrong version | no version works; `//` and `..` are answered with a redirect; a trailing slash is not found; **a percent-escape is decoded and works**; a wrong version is refused |
| P7 | creating a volume that exists, with other labels and options | answered as created, **with the old labels**; the new ones are dropped silently |
| P8 | a volume with the options `type=none, o=bind, device=<a folder>` | accepted: a folder of the machine behind a volume's name |
| P9 | a mount that carries volume driver options inside "create container" | the volume is made at once, with those options and labels |
| P10 | `Binds` with a name that does not exist | a volume without labels is made |
| P11 | an image with a volume path of its own (`postgres:18`) | a nameless volume is made at create; with a memory file system on that path, none |
| P12 | a container made from `name@sha256:…` | the container keeps exactly that text as its image; made from a local image id it is accepted too |
| P13 | an alias on the default network | refused there: aliases exist on user-made networks only |

Not run: anything that needs a started container (how names resolve on a network, health, limits), PostgreSQL, Compose, and the helper.

## 9. The review's findings, one by one

**Review 1: the filter**

| # | Finding | Answer | Where |
|---|---|---|---|
| 1.1 | The filter checks one reading of the JSON and Docker acts on another; HTTP tricks; path tricks | **Resolved.** No byte of a caller is passed on. One strict line of JSON in; every request and body is built new. No HTTP on the front. Paths hold no caller text. Proven that Docker does read as the review says (P1 to P6) | 4.2, 4.8 |
| 1.2 | The "create container" list was a list of refusals, not a schema | **Resolved.** Every one of the 168 fields is listed with what is sent; a test made from the API description holds it | 4.9, appendix A |
| 1.3 | Names and aliases can take a core name; creating networks had no list | **Resolved.** Names are made by the filter with a fixed prefix; one alias, made by the filter; networks by full id; the filter creates no network at all | 4.4 |
| 1.4 | Fetching images: other parameters, any registry, and a fingerprint from the caller | **Resolved** as far as it can be without a signature. One parameter only; the place is fixed on the machine; the fingerprint comes from the machine's own catalog copy with its own clock; task images are the machine's own pin. What stays: A1 | 2, 3, 4.6 |
| 1.5 | One label for all; the volume create trap; nameless volumes; a hand-made thing with the label | **Resolved.** A seal per app and generation; name, one look, id, check, act; the labels of the answer are checked; nameless volumes are refused before and after | 4.4 |
| 1.6 | Limits were asked for but had no top | **Resolved** for memory, processes, counts, restart and free disk. What stays: a volume has no size limit (A6) | 4.7 |
| 1.7 | The reads showed the core and passed streams through | **Resolved.** Only sealed things are listed; no events, info or disk call is passed on; logs are bounded; `watch` is the filter's own thin stream | 4.3 |
| 1.8 | The filter's own door was open on a network | **Resolved.** A unix socket, the kernel names the caller, no network, an ordinary user, the standard library, fuzzing before the first write. What stays: it is still the one program with the socket (A10) | 4.1, 4.9 |

**Review 2: the core way back and the databases**

| # | Finding | Answer | Where |
|---|---|---|---|
| 2.1 | Without a signature a forged catalog is root; the timing checks were the asker's duty; "newer" could be forged | **Partly resolved, the rest is accepted or the owner's.** The core program counts the waiting days itself, by its own clock; the history only grows; the owner is told and can veto. Whether JulOS, the docker app, the filter and the proxy still update by themselves is question A. What stays: A1 | 2, 3, 7.4 |
| 2.2 | Changing the stack file as text; values not matched; the stack's name | **Resolved.** A pin file with a fixed grammar; the stack file is never changed; temp file, sync, rename; names by equality; a fixed project, folder and configuration; root-owned folders are checked | 7.2, 7.4 |
| 2.3 | The helper lets a caller stop the watch, move a protected folder, and read secret files | **Resolved in design; it is work in JulOS's helper.** The `files-root` point is stated plainly and is the chief's to settle | 7.7 |
| 2.4 | The way back can leave the machine without JulOS; the backup was the asker's duty | **Resolved.** The core program makes the dump itself and refuses without it; a second stage restores it beside; a test with a breaking migration | 7.4, 7.6 |
| 2.5 | The watch: two callers at once, a killed update, a restart, wrong blame, no health check, comparing fingerprints | **Resolved,** each point | 7.4, 7.5 |
| 2.6 | The flat database network: names, aliases, who can reach the sign-in; the installer's real rights | **Resolved** for names, aliases and sign-in. The installer's rights are now said exactly. What stays: apps can reach each other's ports (A2), and the installer can read every app's database (A3) | 4.4, 5.1, 5.2 |
| 2.7 | Tasks: a free command, no deadline, leftover containers with passwords, many connections; a bundle that does not fit together; a weak weekly test | **Resolved.** Fixed commands; a deadline and a reaper; no password in the environment after install; one connection; the app is stopped; the weekly test starts the app on the copy | 6.2, 6.3, 6.5 |
| 2.8 | The answers on the backup tool and the second copy: plain bundles, no dead-disk cover, our own code for removing | **Resolved** for who can read the store and for the floor under removing. **Accepted** for the rest, by the owner's answer 3, with a gate (A5) | 6.1, 6.4, 6.6 |

## 10. The risks that stay

| # | Risk | Why it is accepted | What limits it |
|---|---|---|---|
| A1 | Whoever controls the owner's GitHub account (catalog and registry) unnoticed for longer than the waiting days controls the machines | the owner's answer 2: no signature | section 2: the guards choose, the wait, the message and the veto, the growing history, the fixed place; question A |
| A2 | Apps on the same network can reach each other's ports | a Docker network cannot filter between two containers | every such port asks for a sign-in; one network per app is possible later |
| A3 | The installer, and so a hole in the docker app, can read every app's database | PostgreSQL needs it to make a database for another user | it cannot reach JulOS's database or the first user; it keeps no password |
| A4 | A hole in the docker app can restore, roll back or remove any app | that is this app's job | the old generation is kept a week; the floor under bundles; later the filter can ask for a person's signed word for swap and remove |
| A5 | Bundles are plain and only on the machine: no cover against a dead disk or theft | the owner's answer 3 | no bundle leaves the machine; no app with data that matters is moved before the second copy runs |
| A6 | An app can fill the disk; the statement limit is only a default; the connection limit is approximate | PostgreSQL and Docker's volumes have no hard limit here | free disk is checked before every fetch, create and update; JulOS already sends "disk full" |
| A7 | A new database password passes through one task's environment for seconds, once per app | a secret cannot reach a volume without a container | only at install; the task is always removed; later tasks read a file |
| A8 | On a machine with the word `files-root`, a hole in JulOS is root there | that word is root by design | the first line says so; the core's guards still stop a forged catalog |
| A9 | A version that says healthy and is wrong | no health check can see it | the waiting days; the owner's eyes |
| A10 | The filter is the one program with the Docker socket; a mistake in it is root | something must hold the socket (decision 1) | one small file, the standard library, no network, a generated test, fuzzing, a review |
| A11 | The core way back restores a core app's database, not its `data` folder | a folder changes rarely | such a release must be marked "cannot go back", and then it waits for the owner |
| A12 | The messages "seen, runs on" pass through the docker app and JulOS; a hole there can hide them | nothing watches the watcher yet (decision 9) | the wait still holds; later the phone's own program |
| A13 | Each app is stopped for some seconds every night for its bundle | the base has no "prepare for a backup" yet | inside the night window; it ends when the base gives F9 |
| A14 | In step D1 the filter shows the names, states, health and image references of every stack that carries a Compose project label, not only of the family's own | the page "what runs on this machine" has to show the core's stacks, which carry no seal (decision 10 of `DECISIONS.md`, confirmed by the chief on 2026-12-02) | reads only; fixed fields, never environment, mounts, ports or command lines; the filter has no network; writes in D3 touch sealed things only; a root-owned list of what may be read comes with D6 |

## 11. Open

**For the owner**

**Question A (header: Core updates).** *You decided that everything updates by itself, the core too, and that releases carry no signature. Four of your own images hold great power: JulOS, the docker app, its filter and the proxy. A forged update of one of them would own the machine. Should these four still update by themselves?*

- **They wait for one tap from you (recommended).** You get "JulOS 0.36 is ready" on the phone and tap once. PostgreSQL and all apps still update by themselves. A forged update can then never install itself while you are away.
- **By themselves, after five days.** You are told when the update is seen and can stop it with one tap. If you miss the message, it runs.

**For the JulOS chief**

1. **The reading of decision 330** (unchanged from the scope): apps through the docker app, the core on the machine. If that needs a changed line in the rule text, it is the owner's yes.
2. **The filter's front and language.** Proposed: its own commands in the helper's line form, in Python with the standard library. It is closer to "fixed commands" than the word "proxy" suggests; the place is what the owner chose: a container in front of the socket, only for the docker app. A Docker-shaped front stays possible, at a higher cost in parsing inside the one program that holds the socket.
3. **The catalog's repository:** built by its own workflow from each app's release and the registry; no app's workflow can write it.
4. **A machine with the word `core`:** the agent has no Docker socket there, and `files-root` is either named as "trusts JulOS as root" (proposed) or refused together with `core`.
5. **SELF-UPDATE.md:** the automatic second stage of the core way back.
6. **JulOS's database user on an install that exists** (5.4).
7. **The nightly stop for the bundle** (A13). People can see it, so it may be the owner's question.
8. **The cuts of the first release:** only apps of one container on the shared server. `ai` with its Codex bridge, and an app with its own database server (decision 2), come with step D8.
9. **The message "seen, runs on" and the veto tap** in JulOS.

## 12. Not checked

- Nothing was built. The probes of section 8 only created containers and volumes.
- **PostgreSQL:** nothing was run. The rights are quoted from the documentation of version 18. That a server's first user cannot lose its rights is from memory.
- **The helper and the agent:** read, not run. The three points of 7.7 are the reviewers', checked against the helper's code for the protected paths and the `service` verb.
- **Compose** on the machine, with a pin file as its only variables, was not tried.
- **The base:** whether its apps run with a read-only file system, and the exact form of `BASE_DB`, were not looked up.
- **The daemon on the development machine has no root rights and enforces no limits,** so nothing about limits or privileged containers was seen at work.
- **Peer credentials on a unix socket shared through a volume** between two containers were not tried.
- The numbers (days, minutes, caps) are first proposals.

## Appendix A. Every field of "create container" (Docker API 1.57) and what the filter sends

Made from the API description: 168 fields with their nested ones. **33 are sent, 135 are never sent.** The address of the call carries one parameter, `name`, made by the filter; `platform` is never sent.

**Sent**

| Field | An app's container | A task container |
|---|---|---|
| `Image` | `<fixed place>/<id>@sha256:<64 hex>`, looked up in the machine's catalog copy | the database server's pin from the root-owned pin file |
| `User` | not sent: the image's own user, which must not be root | a fixed user per kind (6.3) |
| `Env` | three entries made by the filter: the database of this generation, the password file, the data folder | fixed per kind; the one `value` only in `task.secret` and `task.link` |
| `Cmd` | not sent: the image's own | the fixed argument list of that kind |
| `Entrypoint` | not sent: the image's own | the fixed program of that kind |
| `Labels` | kind, app, generation, seal | the same, and the deadline |
| `StopTimeout` | 30 | not sent |
| `HostConfig` | the fields below | the fields below |
| `HostConfig.Memory` | from the catalog entry, at most the cap | fixed per kind |
| `HostConfig.MemorySwap` | the same number as `Memory`: no swap | the same |
| `HostConfig.NanoCpus` | from the catalog entry, at most the cap | fixed per kind |
| `HostConfig.PidsLimit` | from the catalog entry, at most the cap | fixed per kind |
| `HostConfig.LogConfig` | the two fields below | the same |
| `HostConfig.LogConfig.Type` | `json-file` | the same |
| `HostConfig.LogConfig.Config` | `max-size` 10m, `max-file` 3 | the same |
| `HostConfig.NetworkMode` | the full id of `web`; in mode `test` the full id of `db` | `none`, or the full id of `db` for a dump or a restore |
| `HostConfig.RestartPolicy` | the field below | the same |
| `HostConfig.RestartPolicy.Name` | `unless-stopped`; in mode `test` `no` | `no` |
| `HostConfig.Mounts` | two: `data` of this generation, and `secret` read-only | only what the kind needs (6.3), and a memory file system over the image's own volume path |
| `HostConfig.Mounts.Target` | `/data`, `/run/secret` | fixed per kind |
| `HostConfig.Mounts.Source` | a name made by the filter, sealed and checked | the same; empty for the memory file system |
| `HostConfig.Mounts.Type` | `volume` | `volume`; `tmpfs` only for the filter's own memory file system |
| `HostConfig.Mounts.ReadOnly` | false for `data`, true for `secret` | fixed per kind |
| `HostConfig.Mounts.TmpfsOptions` | not sent | the two fields below |
| `HostConfig.Mounts.TmpfsOptions.SizeBytes` | not sent | a fixed small size |
| `HostConfig.Mounts.TmpfsOptions.Mode` | not sent | a fixed mode |
| `HostConfig.CapAdd` | not sent | `CHOWN` for `task.prepare` and `task.secret` only; not sent for every other kind |
| `HostConfig.CapDrop` | `ALL` | `ALL` |
| `HostConfig.SecurityOpt` | `no-new-privileges:true` | the same |
| `HostConfig.ReadonlyRootfs` | not sent | true |
| `NetworkingConfig` | the field below | the same |
| `NetworkingConfig.EndpointsConfig` | keys: the full ids of `web` and `db`; in mode `test` only `db` | one key, the full id of `db`, or not sent |
| `NetworkingConfig.EndpointsConfig.Aliases` | on `web` only: the one name `app-<id>`; in mode `test` not sent | not sent |

**Never sent** (the test of 4.9 holds this list)

- At the top (17): `Hostname`, `Domainname`, `AttachStdin`, `AttachStdout`, `AttachStderr`, `ExposedPorts`, `Tty`, `OpenStdin`, `StdinOnce`, `Healthcheck`, `ArgsEscaped`, `Volumes`, `WorkingDir`, `NetworkDisabled`, `OnBuild`, `StopSignal`, `Shell`
- `Healthcheck` (6): `Test`, `Interval`, `Timeout`, `Retries`, `StartPeriod`, `StartInterval`
- `HostConfig` (58): `CpuShares`, `CgroupParent`, `BlkioWeight`, `BlkioWeightDevice`, `BlkioDeviceReadBps`, `BlkioDeviceWriteBps`, `BlkioDeviceReadIOps`, `BlkioDeviceWriteIOps`, `CpuPeriod`, `CpuQuota`, `CpuRealtimePeriod`, `CpuRealtimeRuntime`, `CpusetCpus`, `CpusetMems`, `Devices`, `DeviceCgroupRules`, `DeviceRequests`, `MemoryReservation`, `MemorySwappiness`, `OomKillDisable`, `Init`, `Ulimits`, `CpuCount`, `CpuPercent`, `IOMaximumIOps`, `IOMaximumBandwidth`, `Binds`, `ContainerIDFile`, `PortBindings`, `AutoRemove`, `VolumeDriver`, `VolumesFrom`, `ConsoleSize`, `Annotations`, `CgroupnsMode`, `Dns`, `DnsOptions`, `DnsSearch`, `ExtraHosts`, `GroupAdd`, `IpcMode`, `Cgroup`, `Links`, `OomScoreAdj`, `PidMode`, `Privileged`, `PublishAllPorts`, `StorageOpt`, `Tmpfs`, `UTSMode`, `UsernsMode`, `ShmSize`, `Sysctls`, `Runtime`, `Umask`, `Isolation`, `MaskedPaths`, `ReadonlyPaths`
- `HostConfig.BlkioWeightDevice` (2): `Path`, `Weight`
- `HostConfig.BlkioDeviceReadBps` (2): `Path`, `Rate`
- `HostConfig.BlkioDeviceWriteBps` (2): `Path`, `Rate`
- `HostConfig.BlkioDeviceReadIOps` (2): `Path`, `Rate`
- `HostConfig.BlkioDeviceWriteIOps` (2): `Path`, `Rate`
- `HostConfig.Devices` (3): `PathOnHost`, `PathInContainer`, `CgroupPermissions`
- `HostConfig.DeviceRequests` (5): `Driver`, `Count`, `DeviceIDs`, `Capabilities`, `Options`
- `HostConfig.Ulimits` (3): `Name`, `Soft`, `Hard`
- `HostConfig.RestartPolicy` (1): `MaximumRetryCount`
- `HostConfig.Mounts` (4): `Consistency`, `BindOptions`, `VolumeOptions`, `ImageOptions`
- `HostConfig.Mounts.BindOptions` (5): `Propagation`, `NonRecursive`, `CreateMountpoint`, `ReadOnlyNonRecursive`, `ReadOnlyForceRecursive`
- `HostConfig.Mounts.VolumeOptions` (4): `NoCopy`, `Labels`, `DriverConfig`, `Subpath`
- `HostConfig.Mounts.ImageOptions` (1): `Subpath`
- `HostConfig.Mounts.TmpfsOptions` (1): `Options`
- `NetworkingConfig.EndpointsConfig` (14): `IPAMConfig`, `Links`, `MacAddress`, `DriverOpts`, `GwPriority`, `NetworkID`, `EndpointID`, `Gateway`, `IPAddress`, `IPPrefixLen`, `IPv6Gateway`, `GlobalIPv6Address`, `GlobalIPv6PrefixLen`, `DNSNames`
- `NetworkingConfig.EndpointsConfig.IPAMConfig` (3): `IPv4Address`, `IPv6Address`, `LinkLocalIPs`

## Appendix B. The calls of the Docker API (version 1.57)

The API description names 108 calls. **The filter makes 21 of them (stats came with V1, 4.10); the other 87 are never made.**

| Call | What the filter sends with it |
|---|---|
| `GET /_ping` | nothing |
| `GET /version` | nothing |
| `GET /info` | nothing; only "limits are enforced: yes or no" is passed on |
| `GET /events` | `filters`, written by the filter: containers only; start, stop and health; the family's label |
| `GET /containers/json` | `all`, and `filters` written by the filter: the family's label |
| `POST /containers/create` | `name`, made by the filter; the body of appendix A |
| `GET /containers/{id}/json` | nothing |
| `GET /containers/{id}/logs` | `stdout`, `stderr`, `tail`, `timestamps`; `follow` only for `logs.follow` (V1, 4.10) |
| `GET /containers/{id}/stats` | `stream=false`, `one-shot=false` (V1, 4.10) |
| `POST /containers/{id}/start` | nothing |
| `POST /containers/{id}/stop` | `t`, at most 60 |
| `POST /containers/{id}/kill` | nothing; only for a task past its deadline |
| `POST /containers/{id}/wait` | `condition`, fixed |
| `DELETE /containers/{id}` | `v` always; `force` only for a task |
| `POST /images/create` | `fromImage` only; never `fromSrc`, `repo`, `tag`, `message`, `changes`, `platform`, and no sign-in header |
| `GET /images/{name}/json` | nothing; the name is the full reference |
| `DELETE /images/{name}` | nothing |
| `POST /volumes/create` | a body of two fields: `Name` and `Labels`; never `Driver`, `DriverOpts`, `ClusterVolumeSpec` |
| `GET /volumes/{name}` | nothing |
| `DELETE /volumes/{name}` | nothing |
| `GET /networks/{id}` | nothing; only at the filter's start, for `web` and `db` |

**Never made** (87), by area:

- _ping (1): `HEAD /_ping`
- auth (1): `POST /auth`
- build (2): `POST /build`, `POST /build/prune`
- commit (1): `POST /commit`
- configs (5): `GET /configs`, `POST /configs/create`, `DELETE /configs/{id}`, `GET /configs/{id}`, `POST /configs/{id}/update`
- containers (16): `POST /containers/prune`, `GET /containers/{id}/archive`, `HEAD /containers/{id}/archive`, `PUT /containers/{id}/archive`, `POST /containers/{id}/attach`, `GET /containers/{id}/attach/ws`, `GET /containers/{id}/changes`, `POST /containers/{id}/exec`, `GET /containers/{id}/export`, `POST /containers/{id}/pause`, `POST /containers/{id}/rename`, `POST /containers/{id}/resize`, `POST /containers/{id}/restart` (V1 restarts as a stop and a start), `GET /containers/{id}/top`, `POST /containers/{id}/unpause`, `POST /containers/{id}/update`
- distribution (1): `GET /distribution/{name}/json`
- exec (3): `GET /exec/{id}/json`, `POST /exec/{id}/resize`, `POST /exec/{id}/start`
- images (10): `GET /images/get`, `GET /images/json`, `POST /images/load`, `POST /images/prune`, `GET /images/search`, `GET /images/{name}/attestations`, `GET /images/{name}/get`, `GET /images/{name}/history`, `POST /images/{name}/push`, `POST /images/{name}/tag`
- networks (6): `GET /networks`, `POST /networks/create`, `POST /networks/prune`, `DELETE /networks/{id}`, `POST /networks/{id}/connect`, `POST /networks/{id}/disconnect`
- nodes (4): `GET /nodes`, `DELETE /nodes/{id}`, `GET /nodes/{id}`, `POST /nodes/{id}/update`
- plugins (11): `GET /plugins`, `POST /plugins/create`, `GET /plugins/privileges`, `POST /plugins/pull`, `DELETE /plugins/{name}`, `POST /plugins/{name}/disable`, `POST /plugins/{name}/enable`, `GET /plugins/{name}/json`, `POST /plugins/{name}/push`, `POST /plugins/{name}/set`, `POST /plugins/{name}/upgrade`
- secrets (5): `GET /secrets`, `POST /secrets/create`, `DELETE /secrets/{id}`, `GET /secrets/{id}`, `POST /secrets/{id}/update`
- services (6): `GET /services`, `POST /services/create`, `DELETE /services/{id}`, `GET /services/{id}`, `GET /services/{id}/logs`, `POST /services/{id}/update`
- session (1): `POST /session`
- swarm (7): `GET /swarm`, `POST /swarm/init`, `POST /swarm/join`, `POST /swarm/leave`, `POST /swarm/unlock`, `GET /swarm/unlockkey`, `POST /swarm/update`
- system (1): `GET /system/df`
- tasks (3): `GET /tasks`, `GET /tasks/{id}`, `GET /tasks/{id}/logs`
- volumes (3): `GET /volumes`, `POST /volumes/prune`, `PUT /volumes/{name}`
