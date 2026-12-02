# Paper security review of the scope (D0)

Kept as written on 2026-12-02. `DESIGN.md` section 9 answers every finding.

Two independent reviewers (JulOS chief's workflow). Owner answers of 2026-12-02 apply: repo docker-app, NO release signature, backup tool later (bundles unencrypted on the machine until then), second copy in the house first, irreversible updates wait for the owner, the root helper updates only by the one line.

## Review 1: the filter proxy (section 5)

**docker-app-scope.md, section 5 (filter proxy): design holes, most severe first**

I read the draft only and ran nothing. The Docker and Go JSON behaviours below come from my knowledge, not from a test against a live daemon.

1. **The filter checks one parse and Docker acts on another (rules 1 and 2, "allow-list").**
   - **Scenario:** dockerd decodes with Go's `encoding/json`, which matches keys case-insensitively, takes the last of duplicate keys, treats `null` as zero, and decodes `\u0050rivileged` as `Privileged`. A filter in .NET or Python that reads the first duplicate, or normalises keys differently, approves `{"HostConfig":{"Binds":["x:/a"],"Binds":["/:/h"]}}`. The same holds if it matches keys case-insensitively and checks values by exact key.
   - **Transport version:** an HTTP forwarder that mishandles `Content-Length` vs `Transfer-Encoding: chunked`, pipelining or connection reuse can smuggle a second unfiltered request. Paths like `//containers/create`, `%2e%2e`, a trailing slash, or the version prefix omitted or repeated can also slip past path matching.
   - **Fix:**
     - The filter never forwards client bytes. It parses strictly, rejecting duplicate keys, non-canonical case, escaped keys, trailing data, invalid UTF-8, `null`, and a body over a size cap.
     - It rebuilds a fresh JSON body and a fresh upstream request, with one request per upstream connection.
     - It refuses `Transfer-Encoding` together with `Content-Length`, `Upgrade` and `Connection` tricks, and any path that is not byte-exact after one decode.
     - Match method plus exact path pattern. Anything unmatched gets 403.

2. **The "create container" list is a deny list, not a schema (sections 5 "Always refused" and the two profiles).**
   - **Scenario:** these fields are not named, so only a per-field allow-list at every nesting level refuses them:
     - `HostConfig.Mounts[]`, with `Type` bind, tmpfs or image, and `VolumeOptions.DriverConfig` (creates a volume with driver options inline, bypassing rule 5), `Subpath`.
     - `Config.Volumes`.
     - `LogConfig` (the root daemon connects to a chosen `syslog-address` or `fluentd-address`).
     - `CgroupParent`, `CgroupnsMode`, `DeviceCgroupRules`, `DeviceRequests`, `Runtime`, `StorageOpt`, `MaskedPaths`, `ReadonlyPaths`, `Links`, `ExtraHosts`, `Annotations`, `Init`, `GroupAdd`, `Ulimits`.
     - `Image` given as a local image ID instead of a digest reference.
   - **Fix:** in D0, derive the full schema from the pinned API's swagger and write it as an explicit table, with one allowed value or pattern per field, defaults forced, and arrays and maps closed. Add a test that generates every field in the spec and expects a refusal, so that a new Docker version fails closed in the test too.

3. **Names and network aliases let a created container take over a core name (rule 6, networks).**
   - **Scenario:** on a user-defined network the container name and `EndpointsConfig.Aliases` are DNS names. An app container named or aliased `postgres`, `julos` or `proxy` on `db` or `web` receives the password connections meant for the shared database or JulOS. It can also squat a core container name so the core update fails.
   - **Network creation:** the body has no allow-list in the draft. `Options` such as `com.docker.network.bridge.name`, a macvlan `parent`, or `Driver` other than `bridge` can attach to a host bridge or interface, and an inner network that is not `Internal` has outbound access.
   - **Fix:**
     - Filter-generated names only (`docker-<app>-g<n>`).
     - Refuse client `Aliases` and the `name` query parameter.
     - Network create is `Driver=bridge`, `Internal=true`, no `Options` or IPAM, and a generated name.
     - Reference networks by resolved full ID only.

4. **Image fetch and the empty value of "by fingerprint" without a signature (rule 4, "Images").**
   - **Scenario:** `POST /images/create` also takes `fromSrc` (import from a URL), `changes`, `repo`, `tag`, and `X-Registry-Auth`. The image name can name any registry host. With no owner signature, the filter has only a root-owned name list, and the caller itself supplies the fingerprint. So whoever can push to an allowed repository, or write the catalog through a stolen GitHub login, gets any content run with the app's data, and for the task image with the app's volume too.
   - **Fix:**
     - Allow only `fromImage=<listed-name>@sha256:<64 hex>`, refuse `fromSrc` and the other parameters, and drop the registry auth header.
     - The filter must accept a fingerprint only if it comes from its own read of the catalog at the fixed address and is older than the waiting days. The task image fingerprints (Postgres, backup tool) should be pinned in a root-owned file, not taken from the caller.

5. **The ownership label is family-wide and its checks are fragile (rule 3, rule 5).**
   - **Scenario:**
     - `POST /volumes/create` returns an existing volume of the same name without error and without applying the new labels. If a name is checked as "exists and labelled", a race or a name-versus-ID mix-up lets an unlabelled volume pass.
     - Anonymous volumes from an image's `VOLUME` line are never labelled.
     - One label for all apps means a compromised installer mounts app B's volume into app A's container. The profile table's "its own `data` generation" is not enforced by anything written.
     - A hand-made object carrying the label is touched (risk 11).
   - **Fix:**
     - Resolve every name to a full ID with one inspect, then act on that ID, and check the labels in the create result.
     - Make the label carry the app id and generation, and refuse a mount whose labels differ from the container's.
     - Refuse anonymous volumes (`Config.Volumes`, empty mount source).
     - Use a label value the filter keeps, such as an HMAC of the ID. Never trust a client-supplied label value.

6. **Resource limits are required but not capped (rule 7).**
   - **Scenario:** `Memory` of 1 TB, `PidsLimit=-1`, no CPU limit, `ShmSize`, tmpfs sizes, `RestartPolicy=always`, and unlimited container and volume counts. This starves the core and fills the disk that the core way-back needs (7.4 point 5).
   - **Fix:** set maximum values per profile, and a maximum number of containers, volumes and networks. Allow only restart policies `no` and `unless-stopped`. Check free disk before every create.

7. **Read endpoints leak the core (the "Read" group in the allowed table).**
   - **Scenario:**
     - `events`, `/info`, `/images/json`, `/volumes`, `/system/df` and `containers/json` show every container, including core and hand-made ones. `events` also carries exec command lines. The caller controls `filters`.
     - A stream that is rewritten (list cut down) has to be parsed. A streamed fetch or logs body gets passed through raw.
   - **Fix:** the filter sets the label filter itself and overwrites the caller's `filters`. Drop the `events`, `/info` and `df` endpoints, or return fixed, cut-down output. Log and fetch streams are bounded in bytes and time.

8. **The filter itself is the single root-equivalent process, and its own door is open (rule 8).**
   - **Scenario:** it has the socket, so any parser bug is root. It listens on a network, and anything wrongly placed on that inner network (a task container, a future app) can call it with no authentication.
   - **Fix:** bind it to a unix socket in a volume that only the docker app mounts, not to TCP. Add a per-start shared secret as a belt. Use only the standard library, no shell, a non-root user with just the socket's group, `seccomp` default, and fuzz it with the swagger-derived corpus before the first write call.

**What is sound**
- The allow-list as a principle, with one pinned API version, so a Docker change fails closed.
- No `exec`, attach, archive, build, plugin or swarm access, and mounts limited to labelled volumes only, so no host folder, device or host namespace can reach a container.
- The filter's own container is the only one with the socket, and the generation scheme keeps live data from being overwritten. The caveat is that the draft shows no hole giving the machine through a *correct* filter, but the points above sit in the filter's implementation, not in these principles.

Not verified: all behaviours named above were not run against a real dockerd.

## Review 2: the core way back and databases (sections 6 and 7)

Review of docker-app-scope.md, sections 6 and 7. Read-only; nothing was run. Verified against julos-agent-helper.py (line numbers are from the file as read) and HOST-AGENT.md.

HOLES, most severe first

1. Section 7.4 point 3 with no signature (owner answer): a forged catalog gives root-equivalent code on every machine, and the core program skips its own timing checks.
- The only guard left is the fixed address plus exact fingerprints, and an attacker who owns the catalog repo or the registry account controls both. The "same image name" check protects nothing, because the attacker pushes under that name.
- The filter image mounts the Docker socket (section 5, rule 8). A forged fingerprint for it, taken by `core.update` at night, is root on the machine.
- A forged JulOS image reaches the fleet-wide rights JulOS holds.
- The waiting days and the one-stack-a-night window (7.7) are only "the asker's duty". 7.4 checks just the 20 hours and "newer". A compromised JulOS or docker app can call `core.update` the minute a fingerprint appears.
- "Newer than the running one" can use an attacker-set version. That allows a downgrade to a known-vulnerable image that is still healthy.
- Fix:
  - Never auto-update the filter, the docker app or JulOS. Core auto-update covers the database server's small versions only. The rest goes through K1, where a person asks.
  - The core program enforces the waiting days and the window itself, using its own "first seen" clock and not a date from the catalog.
  - Read the catalog as an append-only history: a fingerprint, once seen, never changes its meaning, and versions only rise.
  - The machine tells the owner "update seen, it runs in N days", and a per-fingerprint veto sits in a root-owned file.

2. Section 7.5 step 3: "change one thing in the stack file" with the standard library only.
- Python has no YAML parser, so this is a text edit of a Compose file using a string from an untrusted catalog.
- 7.4 never says the fingerprint is checked against a strict pattern. A catalog value containing a newline, such as `sha256:ab..\n    volumes: ["/:/host"]`, becomes a host mount of a core container.
- The `{stack}` argument of 7.3 has the same risk. Nothing says it is matched by exact string against the names found in the root folder, with no path joining of caller text. The same goes for the version, name and note text that end up in state file names and log lines.
- Fix:
  - Keep the pin in a separate root-owned file with a fixed grammar, for example one line `IMAGE_x=name@sha256:<64 hex>`. The stack file only references `${IMAGE_x}`.
  - Match the fingerprint with `^sha256:[0-9a-f]{64}\Z` before writing.
  - Write by temp file, fsync and rename.
  - Look the stack up by `os.listdir` equality.
  - Run Compose with `up -d --no-deps <service>`, a fixed working directory and a fixed `DOCKER_CONFIG`.
  - Refuse to run if any parent of the stack folder is not root-owned and not mode 0755 or tighter.

3. The helper gives a caller ways to switch off the way back (julos-agent-helper.py:553, `PROTECTED` at line 53).
- `verb_service` protects only `julos-agent*`, and only against stop and restart. With the word `services`, a compromised agent or JulOS can `systemctl stop julos-core-watch.service` while an update is being watched. The bad version then stays and nothing takes it back. Starting any unit name matching `UNIT_RE` is also allowed, including a templated `julos-core@<text>`.
- `protected()` checks only the path itself and its children, not its ancestors. With `files-root`, `rename /usr/local/libexec → libexec.x` followed by `mkdir` recreates a fake core folder. A unit override in `/etc/systemd/system/` is not protected either. 7.2 ("both folders join the protected paths") does not close this.
- `files.read` has no protected check, so with `files-root` the first user's password file and other root secrets are readable.
- Fix:
  - Protect `julos-core*` against stop and restart as well.
  - Use no instance units with caller text.
  - Protect ancestors, unit files and drop-ins.
  - Add a protected-read list.
  - State plainly that a machine with `files-root` is not hardened, or forbid `core` together with `files-root`.

4. Section 7.6: the way back can fail and leave the machine without JulOS.
- "A backup first is the asker's duty, the core program cannot check this" means a buggy or hostile asker skips it.
- "Cannot go back" is a human mark in the catalog. If it is missed, the old image meets a renamed or dropped column, never becomes healthy, and the state becomes "needs a person" with JulOS and the docker app down. The restore path (D4) needs the docker app, so only a terminal remains.
- Fix:
  - Before any `core.update`, the core program itself dumps the core databases into a root-only folder. This is one fixed `pg_dump` call and needs no JulOS.
  - It checks the free disk for that dump.
  - It offers a root-side `core.restore-last-good`.
  - A test with a deliberately breaking migration is part of done-when 5.

5. Section 7.5: mechanics of the watch.
- **Concurrency.** The helper serves up to 4 connections at once (`Accept=yes`, MaxConnections=4). The checks "none being watched" and "20 hours" then write the note, with no lock between them. Two parallel `core.update` or `core.hold` calls race. Use `flock` plus an exclusive create of the note.
- **Killed update.** `core.update` runs inside the helper's per-connection service. If the helper is killed or hits a timeout between steps 3 and 4, a half-edited file results. Make `core.update` only queue the work and start a separate unit with `systemctl start --no-block`.
- **Reboot.** The "5 minutes + 10 minutes" deadline is absolute. After a reboot (7.5 step 4 says it also starts then), Docker and the databases are still starting, so a healthy new version is rolled back and marked failed forever. Count from "Docker is up", not from the note.
- **Wrong blame.** A small database-server update briefly makes JulOS unhealthy (apps must reconnect). Step 6 then rolls back the database server and bans that fingerprint. Judge the changed service first, and give the others a grace period.
- **No health check.** The health check comes from the new image itself. An image with no HEALTHCHECK needs a defined rule: no health check means fail, never good.
- **Fingerprint comparison.** Section 14 admits it is unproven for multi-platform images. If the comparison always fails, every update rolls back.

6. Sections 5 and 6.1: the shared `db` network, container names and database login.
- The filter's refuse list does not cover container names, network aliases, hostname, links, dns or extra_hosts. A labelled container can take a core name or an alias like `postgres` on `db`, especially when the real one is down during an update or a rollback. Docker DNS then answers with the impostor, and the apps' database traffic goes to it. A task container on `db` can do the same.
- Every app, task and the docker app share one flat `db` network. Apps can reach each other's ports, and every app can reach the first user's and the installer's login on port 5432.
- Fix:
  - Allow-list names (`<id>_g<n>`) and refuse aliases.
  - In `pg_hba.conf`, limit the first user to a local socket, limit the installer to the docker app's address, and make everything else `reject`.
  - State the CREATEROLE point for PostgreSQL 18 more exactly. The creator gets ADMIN only on roles it created, and `CREATE DATABASE ... OWNER app` needs membership in the app role. The installer is therefore a member of every app role, so it can read all app data. The "make no database, nothing else" wording in the 6.1 table is too strong.
  - Reject catalog ids that collide with core names.

7. Section 6.3 and 6.5: task containers and the restore.
- A task's command is free and it runs on `db` as the app's own user. There is no deadline, so a hung `pg_dump` or `pg_restore` (a lock wait) holds that user's connection slots and the live app gets "too many clients". Leftover exited containers keep the password in their environment after a crash.
- `pg_dump -j` multiplies the connections.
- The filter cannot enforce "only the volumes of that job", because it does not know the job.
- Fix:
  - Put a deadline label on every task and have a reaper kill and remove expired ones.
  - Give the dump its own connection budget.
  - Allow only the custom format (`-Fc`) and `pg_restore`, never plain SQL through `psql`.
- The weekly restore test shows only that `pg_restore` ended clean and the migration list matches. Without "prepare for backup" (the base lacks F9), the dump and the `data` copy are taken at different times, which gives an inconsistent bundle. The swap and the health check will not notice that.
- Fix: stop the app (or use maintenance mode) for the snapshot, and have the weekly test start the app on the throw-away generation and call its health endpoint.

8. Owner answers: no backup tool, and the second copy in the house.
- Until the tool is chosen, the bundles are unencrypted in a store volume. Any task container that mounts it, which the filter does not prevent, reads every app in clear text. The bundle labels used by the 6.5 check are unauthenticated.
- "Nothing is copied off the machine" (question 3, option 3) contradicts "second copy in the house first". Dead-disk recovery (8.10) is not met until a tool exists.
- Retention (7 days, 4 weeks, 6 months) becomes our own deletion code. A bug or a missing mount can wipe the bundles.
- Fix:
  - Mark D4 as "not for real data" until the tool is decided.
  - Restrict the bundle store volume to the backup task profile.
  - Write the retention code with a never-delete-the-last-N rule.

WHAT IS SOUND
- The split between "docker app and filter do apps" and "root program does the core" is the right one. The caller names the stack and never the command. Fixed argument lists, no shell and the word `core` are never a default.
- Generations with restore-beside, the swap by start and stop, never dropping a live database, and the previous image kept until good are a safe pattern. The database password stays out of bundles and out of the installer's reach.
- The design admits that the statement timeout is only a default and not hard, and that a "healthy but wrong" release is not caught. It lists its unchecked items in section 14.
