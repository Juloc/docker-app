# Deploy tools of the docker app: design

> **Replaced (2026-12-07, [DECISIONS 66](DECISIONS.md)).** This page describes the V1 design with a separate deployer container (Python), a stack repository and a restore record in the deployer's volume. The deployer is gone: the app runs `docker compose` itself (`Integrations/Docker/ComposeCli`), keeps stacks and their versions in its own tables, checks a Compose file in C# (`Logic/Stacks/ComposeCheck`) and runs the guard as a task of its own (`DeployDesk`). Read the rules of sections 3 to 7 as the intent; the places (signed jobs, the socket, the repository, `deployer.py`) no longer exist. The tool names and limits stay.

Status: design, V1 built on the branch `claude/deploy-tools` (services and the deployer, no pages; nothing deployed, the stack repo untouched). Second version, 2026-12-03. Owner's decisions: the docker app gets deploy tools on its tool door for the JulOS chief, freed for the chief's key, and **"our Docker app is meant to replace Dockhand"**. So the app deploys stacks itself, and Dockhand can be switched off later. The protected core can never be stopped or updated through the tools.

Read with [DESIGN.md](DESIGN.md) (4 the filter, 7 the core program), [DECISIONS.md](DECISIONS.md) 33 to 39 and `base/RULES.md` TOOL-01 to TOOL-05.

## 1. Rules that shape it

- **TOOL-03:** a dangerous tool cannot be freed; so the tools are `None` (reads) or `Routine` (writes), and the safety lives in the guards below.
- **TOOL-04:** a service with a step-up is never a tool. `docker.action` has one, so the tools are **new services without a step-up**.
- **No new container, service, image or repo without the owner's yes** (lesson 2026-12-03). Section 3 names the one this design adds, and section 9 asks.

## 2. What Dockhand does today, and what we must cover

| Dockhand job we use | Today in the app | Plan |
|---|---|---|
| **Stack from git: sync, then deploy** (compose up of a folder of the stack repo) | nothing | **V1, the new part** (section 3) |
| Container start, stop, restart | filter, DESIGN 4.10 | done |
| Logs, inspect, list, load | filter | done |
| **One-off containers** for maintenance (a `pg_dump` into a throwaway container, a trial run on a sealed network with `network_mode: none`) | nothing | **V1 for the dump** (a guarded update of a database stack needs it); the trial run waits |
| **Pull images**, also from a private registry (ghcr) | nothing | **V1**, inside the deploy; the registry token lives with the deployer (3.3) |
| Networks and volumes: read | filter shows neither | can wait (a page, V2) |
| Environment variables and secrets of a stack | held by Dockhand | **a blocker to check first:** the base's OPS-02 says a compose file has none. Step 0 of section 8 lists what Dockhand holds per stack; each item moves into a file or a volume before the stack moves |
| Scheduled updates, update checks, vulnerability scan, git webhooks, other hosts | not used | can wait; the catalog and the core program of DESIGN 7 are the later way |

## 3. Where the power lives

Today the filter has **no network, no shell, no git, no compose**, and its only writes are `start` and `stop` of one container. `compose up` creates containers from a file and needs a network to reach GitHub and the registries. Two ways to give the app that power:

| | **(X) extend the filter** | **(Y) a separate deployer container** |
|---|---|---|
| New containers | none | **one permanent: `docker-app-deployer`** |
| The filter | gains a network, git, ssh, the compose CLI and the raw socket; its stdlib-only, no-network, read-only, narrow shape is gone | **unchanged**: still no network, still the small reader |
| One breach gives | reads and start/stop **plus** the internet and root | the reader alone cannot deploy; the deployer alone has no way in from outside |
| Review | the reviewed 4.x of the filter is void | the filter's review stands; the deployer is one new, small program |
| Size | smaller | one more image to build and pin |

**Recommendation: (Y).** The filter's value is that it is small and cut off; adding git, ssh and a network to it removes exactly that. The cost is one container, which is why this is a question (section 9).

### 3.1 What the deployer is

- A container of **the docker-app stack** (same repository, a `deployer/` folder, a second image `docker-app-deployer` built by the same workflow). The program is **Python, standard library only, one file**, like the filter. The *image* also holds `git`, `ssh`, the Docker CLI and the Compose plugin (versions looked up live when built, C-17). User 10030 in the docker group; read-only root file system, a data volume for clones and the key; no capabilities beyond what the CLI needs; it **publishes no port and listens on no network**.
- **The only way in is a unix socket** in a small volume that only the deployer and the docker app mount, with the kernel's peer user id checked on every connection (as the filter, DESIGN 4.1). **The only way out is egress** to GitHub and the registries.
- **One connection is one job:** a line of JSON in, progress lines out, one result with a fixed code (as DESIGN 4.2).

### 3.2 The fixed jobs, and how they are signed

| Job | Fields | What it does |
|---|---|---|
| `stack.list` | none | the stacks of the repo at the last fetch, with the commit and the images each names |
| `stack.plan` | stack | fetch, then the services whose **image reference** differs from what runs; no change |
| `stack.deploy` | stack, commit | check out that commit, lint (3.4), pull, `compose up -d` of that one stack, wait until the containers run |
| `stack.guarded` | stack, commit, health | the guarded update of section 5: restore record, guard, deploy |
| `stack.rollback` | stack | the guard with the last restore record |
| `oneoff.run` | template, stack | a **fixed template** (`dump`, later `restore-trial`), never a command; made and removed by the deployer |
| `job.status` | job | state and the last lines of the guard |

- **Signed:** every job is canonical JSON with a job id, a nonce, an expiry of 60 s, the person and the tool, signed by the app with HMAC-SHA-256 under a key in a root-owned file that only the app and the deployer read (laid down by the first line, like the filter's seal key). The deployer checks the signature, the expiry and a nonce it has not seen. **This stops anyone else on the channel and any replay. It does not stop a compromised app,** which holds the key; section 6 says what then limits it.
- **The deployer enforces the protected list itself,** from a root-owned file (the same names as `FILTER_PROTECTED`, plus JulOS, the proxy, the shared database server, the dev machine). The app is not asked. It **fails closed** (`self_unknown`) when it cannot find its own container.
- **One job at a time** (`busy`), a deadline for each job, and every job logged with the checked names and the result code.

### 3.3 The secrets, and where they live

- **The repo key is made by the deployer** (`ssh-keygen`, on first start) and its private half **never leaves the deployer's volume**. The app shows the public half once; the owner pastes it into GitHub as a **read-only deploy key** of the stack repo (one repo, no write). Nobody types or sees a secret (C-07). `known_hosts` for GitHub is a pinned file (fingerprints looked up live).
- **A registry token** for private images (`read:packages` only) goes into the deployer's Docker config file, laid down by the first line, root-owned, not in the app's database. The app never holds it.
- **The app holds one secret only: the signing key**, a file, not in SecretBox, because the deployer must read it too.

### 3.4 What the deployer allows in a compose file

The stack repo is private and only the chief pushes to it, but the deployer does not trust the text. The lint is an **allow list**: a service may use only the keys `image`, `command`, `entrypoint`, `environment`, `ports`, `expose`, `networks`, `volumes`, `restart`, `healthcheck`, `depends_on`, `labels`, `user`, `working_dir`, `logging`, the memory and cpu limits, `deploy` (resources, replicas, restart policy), `read_only`, `tmpfs`, `stop_grace_period`, `stop_signal`, `init`, `extra_hosts`, `group_add`, `pull_policy`, `pids_limit`, `shm_size`, `oom_score_adj`, `hostname`, `tty`, `stdin_open`, `profiles`, `cap_drop`, and `x-` keys. Checked values: `security_opt` only `no-new-privileges`; `network_mode` only absent, `bridge`, `none` or a network of the file; `pid`, `ipc`, `uts`, `userns_mode` and `cgroup` only absent; only named volumes (no bind mount, no socket), top-level volumes without `driver_opts` or a driver but `local`, top-level networks with the `bridge` driver only.

Everything else is refused (`unsafe_compose`, with the list of `service:rule`) unless the owner named it as an **exception for that stack** in the root-owned allow file (`key_<name>`, `cap_add`, `container_name`, `bind_mount:<path>`, `docker_socket:<path>`). **No exception can allow:** `build` (stacks deploy images only), `volumes_from`, `env_file`, joining another container's network, pid or ipc (`container:`, `service:`), a volume, network or container name that is, or starts like, a protected, core or own stack (`<name>_`, `<name>-`), an external network or volume that the policy file does not list (`external_allowed`, default only `proxy`), the network names `host`, `none`, `bridge` and `default`, an alias or address on an external network, and a label starting with `com.docker.` or `io.julos.`. Published host ports below 1024 or in `reserved_ports` (default 22, 80, 443, 2375, 2376, 3000, 5432, 8104) need an exception for that port (`port:<n>`), and a `host_ip` other than absent or 127.0.0.1 needs `host_ip`. `deploy` holds only `resources` (limits and reservations of cpus and memory) and `restart_policy`; `oom_score_adj` below 0 and `pids_limit` of 0 or less are refused. The stack folder holds `docker-compose.yml`, `health.json` and a README, nothing else (no `.env`, no link, no folder), and the source text is searched for the words `extends`, `include`, `env_file`, `build` and `volumes_from` anywhere. A folder that is refused is removed at once. The policy file refuses unknown keys, so a typo cannot unprotect a stack. The file is rendered by `docker compose config --no-env-resolution`, so `env_file` stays visible, and the text as written is searched too for `env_file`, `build`, `include`, `extends`, `volumes_from` and variables (OPS-02).

### 3.5 The rule for core stacks (built, tested)

Core stacks are the names in `core` of the root-owned configuration (planned: `caddy`, `julos`, `docker-app`, `arr`). The exact rule, enforced in the deployer and covered by `CoreStacks` in `test_deployer.py`:

1. A job on a core stack **without** `core: true` is refused `protected`. A job with `core: true` on a stack that is **not** core is refused `not_core`.
2. A job with `core: true` must carry `stepup` = `{person, at}` (the owner's name and the second the passkey was used) **and** the tool mark `page.core_update`. Without either: `stepup_required`. `at` older than 60 seconds or more than 5 seconds ahead of the deployer's clock: `stepup_required`. A malformed proof, or a proof on a job without `core`: `bad_request`.
3. Only `stack.guarded` and `stack.rollback` change a core stack. A plain `stack.deploy` of one is refused (`no_health` in the app, which has no `use_guarded` any more), proof or not: a core change always has the guard that takes a bad update back. Decision 164: in the app a tool may update a core stack (`update_stack`, `update_stack_guarded`, `rollback_stack`), always under the guard; down, forget, uninstall, terminal and edits of a core stack stay a person's.
4. `stack.plan` may look at a core stack without a proof (it changes nothing). The protected stacks outside `core` (`protected` list) are refused for every job, plan included.
5. The proof is **covered by the signature and the expiry** of the job, so a replay or a changed flag is refused (`replay`, `bad_signature`).
6. The tool door has **no way** to send `core` or `stepup`: no service in `Service/Deploy/` has such an input (TOOL-04), and a test reads the C# files for it.

What this is not: the deployer **cannot check a passkey** (WebAuthn is never written here, C-13), so the proof is the app's attestation, like `protected_ok` of the filter (DECISIONS 39). It stops every tool call, every other process on the socket and every replay; it does not stop a **compromised app** that holds the signing key. That limit is stated in section 6 and stays. The page button that makes the proof (a step-up service, so never a tool) is built with the page, after its mockup.

### 3.6 The files of the first line, and the compose entry

Root-owned, on the host, never in a repository: `/etc/deployer/config.json` (`repo`, `branch`, `protected`, `core`, `guarded_only`, `allow`, `external_allowed`, `reserved_ports`; the example is `deploy/stack/deployer-config.example.json`), `/etc/deployer/signing.key` (one random line, group 10031, mode 0440, so the app and the deployer read it), `/etc/deployer/known_hosts` (the pinned host key of GitHub). The folder is mounted read-only into the **deployer only**; the app gets the single file `signing.key` (read-only), never the folder, because `/etc/deployer/docker/config.json` holds the registry pull token. Owner `10030` (the deployer's user) for the folder `docker/` (mode 0700) and its files (0600); the key is root-owned, group 10031, 0440. The lint's exceptions are bound to the services: `docker_socket:` only for `filter` and `deployer`, `bind_mount:/etc/deployer` only for `deployer` and only read-only, `bind_mount:/etc/deployer/signing.key` only for `app` or `deployer` and only read-only; anywhere else the bind is refused even with the entry. The deployer service in `deploy/stack/docker-compose.yml`: no port, its own network `egress` (the way out to GitHub and the registries, not the stack's network with the database), the Docker socket only here and in the filter, the socket volume `deployer_sock` shared with the app only, read-only root, `cap_drop: ALL`, `no-new-privileges`, 256 MiB, 128 processes. `scripts/check-stack.sh` says so (CI runs it). Because the stack `docker-app` is core, its own lint needs the two exceptions in `allow` (`bind_mount:/etc/deployer`, `bind_mount:/etc/deployer/signing.key`, `docker_socket:/var/run/docker.sock`); that was checked by rendering the stack file with Compose 5.8 and running `lint` on it: four findings without the exceptions, none with them.

## 4. Tools

New services without a step-up, next to `read_machine`. Names are the class names in snake case; each has a line in `Texts/tools.en.txt`.

| Tool | Input | Danger | Write | What it does |
|---|---|---|---|---|
| `list_stacks` | none | None | no | `stack.list` joined with what runs: state, version, protected, health row |
| `plan_stack_update` | `stack` | None | no | `stack.plan`, and why a real update would be refused |
| `update_stack` | `stack` | Routine | yes | `stack.deploy`; a stack with a health row is updated under the guard by itself (decision 164), a core stack only under the guard; refuses the docker app and deployer themselves; answers at once with a job id, the pull, `up` and the wait run as a job of the app (DECISIONS 159) |
| `update_stack_guarded` | `stack` | Routine | yes | the same as `update_stack` (alias, decision 164); answers `accepted` with a job id |
| `read_update_list` | none | None | no | the last check as fixed words: app, running and new version (digits, dots, one short word, else `other`), state (`ready` or a refusal of `update_apps`), checked at (decision 236) |
| `read_update_status` | none | None | no | the run that goes on, else the last one: per app `waiting`, `running`, `done` or `failed`, the step (`copy`, `update`, `check`, `back`) and a result word |
| `update_apps` | `apps` or `all` | Routine, does not ask | yes | decision 235: newest version of the same source, pinned by fingerprint; per app `started` or why not |
| `update_unproven` | `app` | Routine, always asks | yes | decision 235: one app where "newer" cannot be told; older and other source stay refused |
| `rollback_stack` | `stack` | Routine | yes | `stack.rollback`; a core stack is refused `back_needs_person` (decision 183) |
| `step_back_core_stack` | `stack`, `version` | Dangerous | yes | decision 183: the one way a tool puts a core stack back to an older stored version, under the guard; the hub asks the owner every time. The other tools move a core stack only forward (`back_needs_person`) |
| `hold_app_version` | `app`, `versions`, `reason` | asks nobody | yes | decision 254: held versions are offered and started nowhere |
| `release_app_version` | `app`, `versions`, `reason` | asks the person | yes | decision 254: they appear in the list again; the way back of a hold |
| `release_app_version_by_right` | `app`, `versions`, `reason` | asks nobody, only while the owner allows it | yes | else `not_allowed` |
| `read_version_marks` | | None | no | per app: running, offered, waiting, marks with why and who |
| `deploy_status` | `job` or none | None | no | state (`running`, then `ok` or `failed`; a guarded one also `rolled_back`, `rollback_failed`, `guard_error`), the code why it failed, the steps `pull`, `up`, `wait` (each `wait`, `running`, `done`, `failed`: a pull that goes on is `running`), the last 20 guard log lines (cut to 200 characters, controls removed) |
| `save_stack_version`, `restore_stack_version` | `stack`, text or version | Routine | yes | save the next version and roll it out as a job (answer at once with its job id); a text and settings equal to the newest version save nothing: that version is rolled out when it has not run (`outcome: existing_version`), else the answer is `outcome: nothing_changed` with no job (DECISIONS 159) |
| `start_container`, `stop_container`, `restart_container` | `name` | Routine | yes | the filter's V1 commands; separate so the owner can free restart and keep stop on "ask first" |
| `container_logs` | `name`, `lines` 1 to 200 | None | no | the filter's `logs`; **never sends `protected_ok`** |
| `install_app` | `app`, `host?`, `reach?`, `protected?` | Routine | yes | the store's install (decision 167): database, stack, containers, route (Caddy's proposal without asking); no hub link (`hubLink: "missing"`); answers a job id, ask `install_status`; an entry with exceptions waits for a person's yes on its page |
| `install_status` | `id` | None | no | the steps and outcome of an install, reinstall, uninstall, connect, address or take-over job |
| `reinstall_app` | `app` | Routine | yes | the store's replace: next version from the catalog, data stays |
| `uninstall_app` | `app`, `deleteData?`, `confirm?` | Routine | yes | takes the app away, data stays; `deleteData` needs `confirm: true` (`confirm_needed`) and deletes the volumes (after a copy) and the database |
| `connect_app` | `app`, `host?` | Routine | yes | route and restart of the running version, no hub link (step skipped) |
| `set_stack_address` | `stack`, `host?` | Routine | yes | Caddy route for a stack with none (`has_address` otherwise) |
| `set_stack_reach` | `stack`, `reach` (`home`\|`internet`) | Routine | yes | switches an installed stack with an address between home only and from everywhere, kept on the stack (decision 190); `invalid`, `protected`, `not_installed`, `no_address`, `caddy_not_connected`, `nothing_to_do`, `protected_needs_internet` |
| `forget_stack`, `down_stack` | `stack` | Routine | yes | forget a kept stack with no container / take a stack down (volumes stay); the core and the docker app are `protected` |
| `take_over_stack` | `stack`, `host?` | Dangerous (slice 4b: it replaces a running app) | yes | decision 117's take-over; `exceptions_need_person` when it would grant any |
| `remove_database` | `app`, `confirm` | Routine | yes | removes the app's database for good (`confirm_needed` without `confirm: true`) |
| (not a tool) | | | | decision 183: publishing the catalog is the Install page's two buttons only (decision 171's build and its refusals stay: `would_lose`, `catalog_refused`, `too_many`, `busy`); a tool does not run it |
| `set_database_limit` | `app`, `connections` | Routine | yes | the role's limit; the pool size follows in a new version |

- Inputs are only a stack name, a container name, a number or a job id, checked by `\A[a-z0-9][a-z0-9_-]{0,62}\z` and **looked up in a list the deployer or filter returns** (`not_found` otherwise). No path, image, command, variable or port from a caller.
- **Who:** `docker.write` for writes, `docker.read` for reads, as the person behind the token (TOOL-02). The owner frees the writes for the chief's key; a freed call asks nothing and is in the history.
- **Limits** (decision 164): one deploy per stack (`deploy_busy`: "Another deploy of this stack is running."), different stacks run at the same time, at most three deploy jobs on the machine (`deploy_busy`: "Three deploys are running."); no wait after a good guarded update, 10 minutes for that stack after an automatic way back; 30 deploy starts and 30 start/stop/restart calls per hour; 20 log reads per minute (the filter's cap). Beyond: `rate_limited` with the seconds to wait.
- **Marks** (decision 234): each tool says whether it goes out (then it asks the person every time) and whether its answer holds foreign text.
- **Undo:** start and stop undo each other (TOOL-03); the update's undo is `rollback_stack`.
- **The core is not in these tools.** Core stacks (JulOS, the proxy, the docker app itself, arr) are updated by a **page button with a fresh passkey** (a step-up service, so never a tool): job `stack.guarded` with `core: true` and the proof of 3.5, accepted by the deployer only for the stacks in its root-owned core list. The deployer trusts the app's attestation here, as the filter trusts `protected_ok` (DECISIONS 39); a compromised app could abuse it. Decision 47 puts the docker app itself into `core` (it was "guarded by a tool" in decision 44).

## 5. The guarded update, and the way back

The way back must not need the app, the deployer or the proxy to be healthy: the owner reaches the chief only through JulOS and the proxy.

1. **Restore record** (kept in the **deployer's volume**, DECISIONS 45; the app keeps only the audit lines): the old compose file **as it last ran** (kept by the deployer from the last deploy), per service the image reference and image **id** (through the filter), the old and new commit.
2. **Refuse** if: protected; another job runs; the stack is not healthy now; less than 2 GiB free; no health row; a service has a moved or `latest` tag (`unpinned`); an `environment` key named like a secret.
3. **Dump,** for a stack with a database: `oneoff.run dump` into a root-only folder, or the job is refused without it (question 3).
4. **The guard is started before the deploy:** a one-off container made by the deployer from **its own image in `guard` mode** (no extra image), host network, the socket, label `io.julos.kind=deploy-guard`, a hard stop after 15 minutes, holding the old compose file and the health rule. It lives on its own, so the deployer or the app can be replaced under it.
5. **Deploy** (`stack.deploy` steps), then the guard **watches**: every container `running` and, where there is a Docker health check, `healthy`, **and** the HTTP check from the stack's health row through the proxy (`curl --resolve <host>:443:127.0.0.1`, as Caddy 0.4.0 did). Up to **7 minutes** for the first good check, then **6 good checks 10 s apart**; a bad check restarts the count. First proposals; the row may change them (3 to 15 minutes).
5a. **The pre-update point (decision 187), taken as a step of the job after the pull and before `up`.** For a roll-out that changes images or the file of a stack that runs (not the docker app, not the shared database stack): a dump of each database in the stack's own postgres/mariadb/mysql container, made inside it by `docker exec` and streamed to a 0600 file in the backup folder; for a stack with a database on the shared server, `pg_dump -Fc` of only that database, run inside the shared server's container; and the volume copy (decision 69) of each named volume that is not a database's data volume. The point (job, stack, version before and after, each file with sha256 and size) is in `update_points` and `update_point_files` and lives as long as the copies (7 days). No backup folder, or a disk that would pass 90 % with the point: `backup_space` (a person may go on without the point on the page; a tool may not). A dump that fails or is empty: `backup_failed`, before anything changed.
6. **Bad:** the guard runs `compose -p <project> -f <old file> up -d --force-recreate`, waits 5 minutes for the same rule, and ends `rolled_back` or `rollback_failed` (nothing more is tried; a person is needed). **With data (decision 187):** when the job took a point, the guard first stops the new version (`down`), puts each volume back from its copy (the volume is removed and made again), puts each database back (own container: only that service of the OLD version is started and the dump restored with `pg_restore --clean --if-exists --single-transaction` or the mariadb client; shared server: only that app's database is dropped and made again, owned by its user, then restored), and then starts the old version as before. If putting the data back fails the stack stays stopped (`rollback_failed`, step `data`) and the hub gets a notice: a half-restored app must not run. A person's way back from the page, and `rollback_stack` / `restore_stack_version` with `withData: true`, take the data back the same way from the point made for exactly that step.
7. **After a way back the repo still names the new version** and the next deploy would take it. The result names the commit to revert; no tool writes to the repo (question 5).

**The health row is kept in the app** (one row per stack, in `health.json` of the data folder until a settings page exists, DECISIONS 45; the page needs its mockup first). Reason: the deployer's repo access stays read-only and the person who pushes cannot widen the check in the same push.

### 5.1 When the docker app, the deployer or the proxy is updated

- **The proxy, JulOS, Dockhand, the dev machine, the shared database server:** refused by every tool. The proxy has its own deploy tools and check (Caddy's page).
- **The docker app:** guarded only. Since decision 47 it is a core stack: by the page button with the owner's proof (3.5), no longer by a tool. The filter protects the app's own project (DECISIONS 34), so the plain update and every restart of it stay refused. The call answers `accepted` **before** the deploy starts; the guard does not depend on the app; the new app **adopts** the job on start (finds guard containers by label, reads their state, writes the closing audit line `adopted`). If the app never returns, the guard rolls back alone. The chief polls `deploy_status` until the door answers.
- **The deployer:** guarded only, by the same guard. The guard started by the old deployer outlives it and may be the only thing that restores it. If a broken deployer is deployed and the guard cannot restore it, the app has no way to deploy and the owner's hand step on the machine (`compose up`) is the last resort. The filter is never updated by a tool; it is a hand step.

## 6. What stays forbidden, and what limits a compromised app

Forbidden for every tool, service and input: protected names (checked by the app, again by the deployer, again by the filter for container calls); **prune** of any kind; **volumes** (create, remove, read, mount by a caller); **networks** (create, connect, remove); **exec**, attach, kill, build, copy files in or out; a compose file, command, variable, port, mount or image from a caller; writing to the stack repo; reading the key, the registry token or any env value; changing the protected list.

A compromised app holds the signing key, so it can send any **valid** job. What it still cannot do: touch a protected name, make a privileged or host-mounted container (the lint), deploy anything the repo does not hold at a commit, run a command, read the key, or run two jobs at once. It **can** deploy any unprotected stack at any commit of the repo. That is stated plainly: the repo and the app's signing key are the trust.

## 7. What the history holds

The base writes one line per call (TOOL-05). The docker app adds `deploy.start` and `deploy.ok`, `deploy.rolled_back` or `deploy.failed` with: job id, stack, person, client; per changed service the old and new **image reference** and the two commits; result code; the guard's container id; seconds. **Never** an env value, a volume path, a compose file, a log line, a key, a token, or a header. The restore record stays in the deployer's volume for 7 days, not in the history. Container calls hold the full name and phase as the filter's line does.

## 8. The move: what must be true before Dockhand is stopped

**Dockhand stays up and untouched until the end.** It is the chief's way back during the whole move.

0. **Spike (no code to ship):** list what Dockhand holds per stack (env, registry logins, networks, schedules); find out whether `compose -p <same project>` from the deployer **adopts** containers Dockhand started without recreating them (the compose labels and config hash decide), and what "remove stack from Dockhand" does to its containers.
1. Build the deployer, its lint, the signing and the reads (`list_stacks`, `plan_stack_update`) on a **test stack**; the filter stays as it is.
2. **Shadow:** `plan` against every real stack must match Dockhand's state for a week; no writes.
3. **Real deploys, one stack at a time, simplest first** (UI Designer, Todo, the AI app); after each, that stack leaves Dockhand's git sync (detached, not removed, as step 0 found). **N = 5 real deploys** with no help from Dockhand.
4. **Proofs before Dockhand stops:** a guarded update that **breaks on purpose and ends healthy** by the way back (like DESIGN 7.6); a guarded update of a **database stack** with a dump; an update of a **test copy of the docker app itself** with adoption; a deploy of the **deployer's own test copy**; the core's step-up update on a test stack; the pull of a private image.
5. **Stop, do not remove,** the Dockhand container for 14 days (its stack file stays). The chief can start it again by hand on the machine. Then remove it, and take it out of the protected list and the notes.
6. **Until step 5, any failure goes back to Dockhand;** a list says which tool is in charge of which stack.

## 9. Open questions for the owner

1. **May I add one permanent container, `docker-app-deployer` (and its image), in the docker-app stack?** Recommend **yes**: it keeps the filter small and cut off. Alternative: put git, network and compose into the filter (no new container, but the filter's whole review is void).
2. **Does the deployer make the deploy key, and you paste its public half into GitHub as a read-only deploy key?** Recommend **yes**: no secret passes through a chat. Alternative: a fine-grained token you paste, stored with SecretBox.
3. **A database stack: image-only way back, with a dump taken first?** Recommend **yes**: the guard never restores data; the deployer dumps first and refuses without it. Alternative: wait for the bundles of V2 and let the guard restore them.
4. **How are core stacks (JulOS, proxy) updated after Dockhand is off?** Recommend **a page button with your fresh passkey**, same guard, never a tool. Alternative: wait for the core program of DESIGN 7 and keep Dockhand for the core until then.
5. **After a way back, does the chief revert the repo commit by hand?** Recommend **yes**: no write access to the repo. Alternative: a write token for the repo.
6. **May the docker app and the deployer update themselves, guarded only?** Recommend **yes**: the guard is independent. Alternative: by hand on the machine.
7. **Is "Routine" right for the update (so you can free it), and must a stack with a health row use the guarded one?** Recommend **yes to both**. Alternative: mark it dangerous, and every update asks you.
8. **Stop Dockhand after 5 real deploys and the proofs of section 8, keep it 14 days, then remove it?** Recommend **yes**. Alternative: a longer shadow time.

## 10. What is built (V1, on the branch) and where it differs from the design

Built: `deployer/` (the program, its image, `test_deployer.py`), and in the app `DeployClient` (signing), `HealthFile`, `DeployDesk` (now `Workers/Deploy/`) (limits, history, restore of the job's story), the ten tool services in `Service/Deploy/`, their texts, and `DeployTests`. **No page, no change of the Compose file, no deploy, the stack repo untouched.**

Differences, each small:

- **The restore record is in the deployer's volume** (`state/<stack>/current|previous|candidate`), not in the app's database (DECISIONS 45). A guarded update writes a `candidate`; its guard's exit code decides when the next job of that stack runs (`reconcile`): good, it becomes `current`; rolled back, it is dropped.
- **A baseline comes first:** the deployer has a stack's `current` only after it has deployed it once. `update_stack_guarded` and `rollback_stack` refuse with `no_baseline` before that. During the move: deploy the version that runs now once (a plain `update_stack` of the unchanged commit changes nothing), then guarded updates work.
- **Dump:** the `dump` template of `oneoff.run` is **not built**. Decision 164: the app asks for no dump any more (`dump_taken` is ignored; nothing ever checked that one was made). How a dump is taken without Dockhand (the database's credentials) is a question for the spike.
- **No undo wiring** for start and stop yet (TOOL-03 `Undo`); the update's undo is `rollback_stack`.
- **The health rows are in `health.json`** of the data folder until the settings page exists (no page this round).
- **Closing lines of a guarded update** are written when `deploy_status` first sees the end of a job, not by a worker that adopts jobs after a restart (that stays open).
- **One-shot services** (an init or a migration that exits with code 0) count as fine, for the plain update and for the guard; one that exits with another code is a failed update.
- **Finished guard containers are not removed yet** (they stay for `deploy_status`); a cleanup after 7 days is open.
- **Fixed after the light review:** a plain deploy keeps the baseline as soon as `up -d` worked; `stack.list` fetches at most every 30 s and one fetch runs at a time; at most 8 connections are served at once (`busy` beyond), and the app lists at most 6 times a minute; the nonces are in memory, so every job is refused (`starting`) for 65 s after the start, and a job may be valid for 60 s (the app's own); old work folders and guard files are cleaned (the newest 3 stay); the room is checked before the export and in a rollback; the configuration stops the start when a list holds something that is no plain name.
- **A stopped guard is removed** once its result is read (the next job of the stack), and the result stays in a small file for `deploy_status`.
- **Stacks that bring other files** (a seccomp profile, a `.env.example`, an `image/` folder, a backup folder) are refused until the files move out of the stack folder.
- **The deployer refuses to start** without its own project (`self_unknown` for every job), without a readable signing key, or with a repository address that is not a GitHub SSH address.

### The spike (step 0): the nine items, with what was done (2026-12-04, branch `claude/deployer-live`)

Items 1 to 7 need a look at Dockhand, the stack repository or the live machine, and this branch may touch none of them; they stay with the chief and are **not done**. 8 and 9 were done as far as a dev machine allows.

1. **Environment, secrets and registry logins per stack: not done** (needs Dockhand's database). Until it is listed, no stack moves.
2. **Where Dockhand keeps each stack's file and which commit runs; are stack names equal to project names: not done** (needs the live machine). The deployer uses the folder name as the project name, so any difference needs a rename before the first deploy.
3. **Adoption of Dockhand's containers by `compose -p <project>` without recreating them: not done** (needs a live stack). It cannot be proven on a test stack alone, because the hash depends on how Dockhand wrote the labels. Ask for it in the shadow phase: `stack.plan` shows an image difference only, so a recreate by config hash is not visible there; the first plain deploy of an unchanged commit is the test, on the simplest stack.
4. **Bind mounts, socket, host network, capabilities per stack: not done** (needs the stack repository). The lint names each as `service:rule`; the `plan` against every stack in the shadow phase prints them, and each needs a line in `allow` or a change.
5. **Private images: not done** (needs the registry accounts). The token goes into the deployer's Docker config (`/data/docker`), laid down by the first line.
6. **Database dumps per database stack: not done** (needs the databases' credentials); `dump_taken` is ignored since decision 164.
7. **Health URLs: not done** (needs the proxy's routes). They go into `health.json`.
8. **Group number and the root-owned files: done in the stack file, not on the server.** The files and their modes are written down (3.6) and put in `deploy/stack/docker-compose.yml`; the machine's docker group is a number to read on the server (999 is a placeholder; on this dev machine it is 991, which proves it differs). New: the signing key's group (10031, the app and the deployer join it).
9. **Docker CLI and Compose in the image: done, and it found a defect.** The Debian packages give Compose 2.26.1, which has **no `--no-env-resolution`**; the deployer's `config` call would have failed on every stack. The image now copies the static Docker CLI (29.10.1) and Compose 5.8.1 from the official images (looked up live, C-17) and stops the build when the flag is missing. Built here (422 MB), started with a probe config: it makes its key, listens, answers a signed `ping` and `key.public` from the app's user id, refuses everything else, and with no Compose project of its own refuses every job (`self_unknown`).

Found on the way: Compose 5.8 renders every stack's own network as `networks.default.name = <project>_default`, and the lint refused the word `default` (so it refused every stack). The lint now accepts that one entry (not external, no other name), and refuses every other use of the words (decision 48).

Not checked: a real deploy, the guard in a real container, the adoption after a restart, the `arm64` image (CI builds it), the stack file on the server, the page for core updates (not built).
