# Deploy tools of the docker app: design

Status: design only, nothing built (2026-12-03). Owner's decision of the same day: the docker app gets tools on its tool door so the JulOS chief can deploy through MCP instead of clicking in Dockhand. The owner frees them for the chief's agent key, and the protected core can never be stopped or updated through them.

Read with [DESIGN.md](DESIGN.md) (4.10 for the filter's start and stop, 7 for the core program), [DECISIONS.md](DECISIONS.md) 33 to 39 and `base/RULES.md` TOOL-01 to TOOL-05.

## 1. What the owner asked for, and two rules that shape it

- **Tools:** update a stack from the stack repo (a private GitHub repo, one folder per stack, one `docker-compose.yml` each), restart, start and stop a container, read logs, and a guarded update with an automatic way back.
- **TOOL-03: a dangerous tool cannot be freed.** The owner wants these freed, so every tool below is `Danger.None` (reads) or `Danger.Routine` (writes). The safety is in the guards of this page, not in the danger mark.
- **TOOL-04: a service with a step-up is never a tool.** The existing `docker.action` has one (AUTH-15), so it stays a page service. The tools are **new services without a step-up**, next to it. They share the job runner and the filter calls of V1 (DECISIONS 37), not the service.
- **Memory "ask before architecture":** this page adds **no container, no service and no repository**. Where a choice would need one, it is a question in section 8.

## 2. How a stack update runs: the two ways

Today: Dockhand holds the stack repo's address and credentials, the chief pushes a new tag into the stack's compose file, then clicks "Sync from Git" and "Deploy". The filter (`docker-app-filter`) has no network, no shell, no `git`, no Docker CLI, and sends only `start` and `stop` to Docker (`ALLOWED_POST`). That fixes what each way costs.

### (a) The filter runs `docker compose` from a read-only clone

| Needs | Honest cost |
|---|---|
| A clone of the stack repo with a **read-only GitHub deploy key** (SSH, one repo, no write) or a fine-grained token (contents read, one repo, expiry). Stored with the base's SecretBox in the app's database, entered by the owner on a settings page (C-07). | The filter has no database and no network, and the key has to reach whoever runs `git`. |
| `git` and the Compose CLI somewhere. | **Not in the filter** (standard library, one file, read-only file system, `network_mode: none`). So either a new container (a "deployer") or the filter gains network and tools. |
| `compose up` creates containers from text in a file. | The filter creates nothing today and its Appendix A forbids most fields (privileged, host mounts, socket). A deployer must have the **raw Docker socket**, which is root on the machine and bypasses every limit of the filter. |

(a) is the clean end state, but it is the **core program of DESIGN 7** (root-owned stack files, pin files, a work unit), not a feature to add in a day. It also keeps working when Dockhand retires.

### (b) Calling Dockhand's own API

| Needs | Honest cost |
|---|---|
| One **Dockhand API token**, stored with SecretBox, entered by the owner himself. The app's client calls a **fixed list of paths**, never a path or a header from a caller. | The token has **full access** (SELF-UPDATE.md found no scopes). Whoever breaks the docker app controls every stack. That is the same power the chief's signed-in browser session has today, and it sits in one place. |
| Dockhand pulls the repo itself (it already holds the repo credential), so **no deploy key and no clone** in this app. | Dockhand stays in the path, and its API paths are not verified (below). |
| A one-off container (the guard, section 3) through Dockhand's container API, as the Caddy 0.4.0 update did by hand. | Dockhand must be up. It is protected core, so it is never updated through these tools. |

**Unverified:** every Dockhand path (sync from Git, deploy, read the stack file, create a one-off container, logs) is known only from the chief's browser use and from notes. **Step 0 of the build is a spike on a test stack** that writes the real calls and the answers into this page. If a call is missing, the design returns to the owner.

### Recommendation: (b) now, behind one small interface

Reason: (b) needs **no new container, service or repository and no change of the filter**, uses the one secret the chief already uses, and ships in days. (a) needs a new part with the raw socket, which is the very thing the filter exists to prevent. Keep the app's side as an interface (`IStackDeployer`: `Plan`, `Apply`, `ReadCurrent`, `RunGuard`) so the core program of DESIGN 7 can replace Dockhand later without changing the tools. The token is a deliberate, named risk; section 6 says what limits it.

## 3. The guarded update

The proven way (Caddy 0.4.0, 2026-12-03) turned into a job of the app. The way back must **not** need the app, Dockhand or the proxy to be healthy, because the owner reaches the chief only through JulOS and the proxy.

### 3.1 What is kept before anything changes

The app writes a **restore record** (its database, one row per job, no secrets):

- the stack's name, the Compose project and the job id;
- the **old compose file, exactly as Dockhand holds it** (read through Dockhand, not from the repo, so it is what runs);
- per service the **image reference and the image id** read through the filter (`inspect`, `images`), so a moved tag cannot change the way back;
- the stack repo's commit that was deployed (from Dockhand's sync answer) and the one about to be.

The compose file holds no secret by the base's OPS-02 (no variables, secrets are files or volumes). A stack whose file has an `environment` key with a name that looks like a secret (`PASSWORD`, `SECRET`, `TOKEN`, `KEY`) is refused for the guarded update with `has_secret_env`: it goes through the plain update, with the chief's own care.

**Pinned images only.** A service with the tag `latest`, no tag, or a tag the filter shows as moved since the last look is refused (`unpinned`). The old images stay on the machine: no tool prunes (section 7), and the guard never removes an image.

**Data is not restored.** Rolling back an image does not roll back a database a new version has migrated. Section 8, question 3.

### 3.2 The steps

1. **Plan** (a read, no change): Dockhand's current file against the repo's, as a list of services with old and new **image references only**. Nothing is shown of env or volumes.
2. **Refuse** if: a protected name (section 7); another deploy job runs; the stack is not healthy now (a stack that was broken before never counts against the update, and is not updated blind); the disk has less than 2 GiB free; no health check is set (3.3).
3. **Restore record** (3.1), then the audit line `deploy.start`.
4. **Start the guard first**, then deploy. The guard is a one-off container made through Dockhand: image pinned by digest (`docker:cli`; the tag is looked up live when this is built, C-17), host network, the Docker socket, label `io.julos.kind=deploy-guard`, a hard stop after 15 minutes. It gets the old compose file (base64 in its start arguments; no secret by 3.1), the project name, the health URL, the job's deadline.
5. **Deploy** through Dockhand: sync from Git, then deploy (one call each, fixed paths).
6. **Watch**, by the guard and not by the app (3.3).
7. **Good:** the guard ends with code 0, the app (or its successor, 3.5) records `deploy.ok` and keeps the restore record 7 days. **Bad:** the guard has already run the way back (3.4); the record says `rolled_back` and why.

### 3.3 The health check and the time limit

- **Where it is kept: in the app, one row per stack** (`docker.health`: URL path, optional host, expected status), set by an `admin` on a settings page and shown on the stack's page. Reason: the app does not read the stack repo in (b), a file in the repo would need a second credential and a second reader, and the person who deploys must not be able to widen the check in the same push. A stack with no row cannot use the guarded update.
- **What counts as healthy, both:** every container of the project is `running` and, where it has a Docker health check, `healthy` (read through the filter or `docker inspect` by the guard), **and** the HTTP check returns the expected status. The HTTP check is made by the guard with `curl --resolve <host>:443:127.0.0.1` against the proxy, as Caddy 0.4.0 did, because that is the way a person comes in. For a stack with no route, the container state alone counts, and the page says so.
- **Time:** the guard waits up to **7 minutes** for the first good check, then needs **6 good checks 10 seconds apart in a row**. A bad check after the first good one starts the count again. The numbers are first proposals, per stack changeable in the row (3 to 15 minutes).

### 3.4 The automatic way back

If the 7 minutes pass, a container is `exited` or restarting more than 3 times, or the HTTP check fails after it had been good: the guard runs `docker compose -p <project> -f <old file> up -d --force-recreate` with the kept file, waits again for the same health rule (5 minutes), and ends with code 2 (`rolled_back`, healthy) or code 3 (`rollback_failed`: needs a person, nothing more is tried). The guard needs nothing from the app, Dockhand or the proxy for this, only the Docker socket and the loopback.

After a way back **the repo still names the new version and Dockhand will deploy it again on the next sync.** The result says so and names the commit to revert. No tool writes to the repo (section 8, question 5).

### 3.5 When the docker app itself or the proxy is the thing being updated

- **The proxy, JulOS, Dockhand and the dev machine:** refused by every tool (section 7). The proxy has its own deploy tools and its own check (Caddy's page); the way back there is the guard of Caddy 0.4.0.
- **The docker app, guarded update only.** The filter protects the app's own Compose project (DECISIONS 34), so the **plain** update and every restart of it are refused. The guarded update is allowed (question 1), because the guard is an independent container:
  1. The tool answers `accepted` with the job id **before** the deploy starts; the update is always asynchronous, so a dying app cuts no answer.
  2. The guard is started first (3.2 step 4) and does not depend on the app, so the app can be replaced and even broken, and the way back still runs.
  3. The job lives in the app's memory (DECISIONS 37), so the new app **adopts** it: on start it looks for guard containers with the label, reads each one's state and last log lines through the filter, and writes the closing audit line (`deploy.ok` or `deploy.rolled_back`, `adopted`). If the app never comes back, the guard rolls back by itself.
  4. The tool door is down while the app restarts; the chief polls `deploy_status` until it answers again. A chief that gets no answer for 15 minutes reads the guard's logs in the Dockhand page.
- **The filter is part of the docker app's project** and is never updated by a tool at all; it is a hand step of the first line (DESIGN 7.2).

## 4. The tools

Names follow the base (class name in snake case); each needs a line in `Texts/tools.en.txt`, written for a model. All are new services **without** step-up (section 1). The current `read_machine` stays as it is.

| Tool | Input | Danger | Write | What it does |
|---|---|---|---|---|
| `list_stacks` | none | None | no | stacks of Dockhand with state, the version each runs, whether it is protected, whether a health check is set |
| `plan_stack_update` | `stack` | None | no | 3.2 step 1: the services whose image changes (old and new reference only), and why a real update would be refused |
| `update_stack` | `stack` | Routine | yes | the **plain** update: sync from Git, deploy, wait for the containers to run; refuses a stack that has a health row (`use_guarded`) and the docker app itself |
| `update_stack_guarded` | `stack` | Routine | yes | section 3; answers `accepted` with a job id |
| `rollback_stack` | `stack` | Routine | yes | the same guard with the **last restore record** (7 days); refuses if none exists |
| `deploy_status` | `job` (or none: the last 10) | None | no | steps, state, result code, and the last 20 log lines of the guard (cut to 200 characters, colour codes and control characters removed, like the filter's logs) |
| `start_container` | `name` | Routine | yes | `container.start` of the filter, V1 (DESIGN 4.10) |
| `stop_container` | `name` | Routine | yes | `container.stop`; its own tool so the owner can free the restart and keep the stop on "ask first" |
| `restart_container` | `name` | Routine | yes | `container.restart` |
| `container_logs` | `name`, `lines` (1 to 200) | None | no | the filter's `logs`; **never sends `protected_ok`**, so the logs of protected things stay closed to the tool door (a log may hold a setup code) |

- **No project-wide tool** (`project.*`) and no `update` that takes a free path, image or command. The inputs are a stack's name, a container's full name, a number, a job id. Every name is checked by a pattern (`\A[a-z0-9][a-z0-9_-]{0,62}\z`) and **looked up in the list Dockhand and the filter return**; a name that is not in it is `not_found`.
- **Who may call:** `docker.write` for the writes, `docker.read` for the reads, as the person behind the token (TOOL-02). The owner frees the writes for the chief's key on `/settings/ai-tools`. A freed call asks nothing but is in the history.
- **Limits:** **one deploy job at a time** on the machine (`busy`); a stack's guarded update at most **once in 20 minutes** (after a way back, 60 minutes: a loop is the thing to stop); at most **10 deploy starts and 30 start/stop/restart calls per hour**, 20 log reads per minute (the filter's cap, DECISIONS 39). Beyond a limit: `rate_limited`, with the seconds to wait. The base's own tool-door limits stay on top.
- **Undo:** `start_container` and `stop_container` undo each other (TOOL-03 `Undo`); the update has no undo tool, its undo is `rollback_stack`.

## 5. What the history holds

The base writes one line per call (TOOL-05): person, way in, client, tool, result code. The docker app adds its own audit line in the security history, as it does for every action (DECISIONS 37): `deploy.start` and `deploy.ok` / `deploy.rolled_back` / `deploy.failed` with

- the job id, the stack's name, the person and the client;
- per changed service: old and new **image reference** (name and tag or digest, as in the compose file) and the two commit hashes;
- the result code, the guard's container id, the seconds it took.

It **never** holds an env value, a volume path, a compose file, a log line, the Dockhand token, a health URL's query or a header. The restore record is in the database, not in the history, and is deleted after 7 days. Container calls hold the full name and the phase (`begin`, `done`, `unchanged`, `failed`) as the filter's own line does.

## 6. The Dockhand token, and what limits it

- **Entered by the owner on a settings page** of the docker app, never by a chat (C-07, never a real secret in a chat). Stored with SecretBox, shown once as the last four characters; replaced by pasting a new one; removed with one button. A page for this is a new page: **a mockup goes to the owner before any code** (memory "UI before build").
- **Used only by the one client class,** which has a fixed list of calls. No caller text becomes a path, a header or a body field other than the checked names. The token never reaches the filter, the guard, a log or an error message.
- **Reached only on the internal network.** The Dockhand address is a setting of the app, not in the repository (C-06).
- **Limits are in the app, not in Dockhand,** so they do not hold against a compromised app. That is stated plainly: **the app holding this token is as powerful as Dockhand**. The second belt is the filter, which still protects its own project and `FILTER_PROTECTED` for every container call, but cannot see what Dockhand deploys.

## 7. What stays forbidden

No tool, no service of this feature and no input can do any of these:

- **Protected names:** the stacks, projects and containers of JulOS, the proxy, Dockhand, the shared database server, the dev machine, and the docker app's own project and filter. The list is the filter's `FILTER_PROTECTED` plus the filter's own project (found by its container id, as today); the app gets the same list from the same root-owned stack file and **fails closed** (`self_unknown`, as the filter does) when it has none. Checked in the app before Dockhand is asked, and again by the filter for every container call. The one exception is the guarded update of the docker app (3.5).
- **`prune`** of any kind (images, containers, volumes, networks, build cache): lessons of the base (a prune emptied the shared cache) and 3.1 needs the old images.
- **Volumes:** no create, no remove, no read of contents, no mounting by a tool.
- **Networks:** no create, connect, disconnect or remove.
- **`exec`, attach, kill, create a container from a caller's text, pull an image on its own, build, copy a file in or out, a Compose file from a caller, a command, an environment variable, a port, a mount.** The only text that becomes a container is the stack repo's compose file, which a person pushes into a private repo.
- **Writing to the stack repo,** and reading the Dockhand token or the stack's env back out.
- **Updating the proxy, JulOS, Dockhand or the dev machine,** and any change of `FILTER_PROTECTED` (it is root-owned).
- **The tools are not a way round a step-up:** account, key and bundle services, `app.create` and `db.remove` stay outside the tool door (TOOL-04).

## 8. Open questions for the owner

1. **May the docker app update itself through the guarded update (never plain)?** Recommend **yes**: docker-app 0.1.1 is waiting, and the guard of 3.5 does not need the app to come back. Alternative: no, by hand through Dockhand every time.
2. **Is a Dockhand token in the docker app, entered by you, acceptable for the bridge?** Recommend **yes**, as the one secret, with the limits of section 6 and the interface of section 2 so the core program can replace it. Alternative: (a), which needs a new "deployer" container with the raw Docker socket (a new part: only with your yes) and a longer build.
3. **A database stack: restore data on a way back?** Recommend **v1: image only**, and the chief takes a dump before a guarded update of a stack with a database, as for Caddy 0.4.0. The guarded update would refuse a stack with a database unless the call says `dump_taken: true`. Alternative: wait for the bundles of V2 and let the guard restore them.
4. **Where is the health check kept?** Recommend **in the app** (3.3), set by an admin on a settings page (a mockup first). Alternative: a `deploy.json` in each stack folder, which needs a way to read the repo.
5. **After a way back, who reverts the repo's commit?** Recommend **the chief, by hand**, told in the result (no write access to the stack repo, no new secret). Alternative: a write token for the repo (a fine-grained token cannot be limited to one folder).
6. **Is `Routine` right for the update?** TOOL-03 says a dangerous tool cannot be freed, so freeing the update means it is not marked dangerous. Recommend **yes**: the guard and the limits are the safety. Alternative: mark the update dangerous, and every update asks you.
7. **Which stacks must use the guarded update?** Recommend **every stack with a health row** (plain update refuses it); the plain update is for stacks that have none (a throwaway, a test stack).

## 9. Not checked, and the order of building

Not checked: every Dockhand call, `docker:cli` and Compose behaviour on this machine, that a guard started through Dockhand outlives its stack's deploy, the adoption in 3.5 on a real restart.

Order, each step small and run on a test stack first: **0** the spike on Dockhand's API (a page, no code to ship); **1** the settings page for the token and health rows (mockup first); **2** reads (`list_stacks`, `plan_stack_update`, `container_logs`) and the container tools on the existing filter calls; **3** the plain update; **4** the guard and the guarded update with a test stack that breaks on purpose (the way back must end healthy, as in DESIGN 7.6); **5** the adoption test: update a test copy of the docker app itself; **6** free the tools for the chief's key.
