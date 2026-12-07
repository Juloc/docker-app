# V1: how it is built (plan of the chief, 2026-12-07)

The owner's decisions are DECISIONS 49 to 64 and [CONCEPT-FULL-CONTROL.md](CONCEPT-FULL-CONTROL.md). The agreed look is the third round of the mockups in the
ui-designer repository (`designer/src/live/docker-v1/`, branch `claude/project-thread-gqkph5`): dense on a computer, no dividing lines (every second row tinted),
the state as a soft tag with its icon, buttons in every row and a tick box for several rows. The phone keeps the kit's look. The menu (owner, card of 2026-12-07,
"Menü nach Dingen"): Overview, Stacks, Containers, Images, Volumes, Updates, History; at the foot Databases and Settings.

Each slice is one branch off `dev`, built by a Sonnet build chat, reviewed by the chief (Opus), merged into `dev` when the build and the tests are green
(owner, card of 2026-12-07). Nothing is released or deployed.

## The shape after slice 0

```
app container (user 10020, group of the machine's docker group)
 ├─ Integrations/Docker/DockerEngine   Engine API over /var/run/docker.sock (HttpClient with a unix-socket ConnectCallback; API version pinned, checked at start)
 ├─ Integrations/Docker/ComposeCli     `docker compose` as a child process: an argument list, never a shell line; time limits; output into the job
 ├─ Logic/Stacks/ComposeCheck          pure: what a Compose file may do (the deployer's lint and the filter's refusals, moved to C#)
 ├─ Logic/Stacks/StackFiles            a version -> /data/stacks/<name>/compose.yml + .env (0600), written before every compose call
 ├─ Workers/                           MachineWatcher, LoadWatcher (unchanged roles), later EventWatcher (slice 7), UpdateWindow (slice 6)
 └─ Migrations/ (set "app")            stacks, stack_versions, history, copies (shared PostgreSQL, the app's own database)
```

- **The image** gets the Docker CLI and the Compose plugin from the official images, exactly as `deployer/Dockerfile` does today (versions looked up live
  when the slice is built, C-17); the build stops if `docker compose config --no-env-resolution` is missing.
- **The socket** is mounted read-write into the app; the stack file adds the machine's docker group. `DOCKER_HOST` may point elsewhere for tests.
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
| 1 | See: overview dashboard, stacks, stack, containers, container (settings masked, logs live, load with 24 h history), images, volumes (read only) in the agreed look | every page of the mockup's read side, page budgets green |
| 2 | Adopt: find running Compose projects, show the file, take one over with a click (version 1 of the stack) | the list and the take-over with a test per refusal |
| 3 | Act with a copy: restart, stop, start, remove container; pull and remove image; delete volume with its copy; clean-up with preview; history with undo | each action writes history and, where something is lost, a copy first |
| 4 | Edit and versions: form plus text, check, difference, save as a new version and roll out, roll back to any version | round trip form -> text -> form loses nothing |
| 5 | Install: the call from the JulOS store, database on the shared server, progress, address proposal to Caddy; add a foreign program with check and AI review | a family app and a foreign program installed against the fakes |
| 6 | Updates: registry check with notes, "fetch newest", the update window for everything with copy, health check and way back; the core through the machine's core program; waits a night while JulOS is in use (decision 63) | an update and a failed update taken back, against the fakes |
| 7 | Events and messages: Docker events (crash, out of memory, health) into history and as a JulOS push | |
| 8 | AI access: the tools with "only this time" and "auto"; "for this chat" when the base has it | the tool door answers, refusals tested |
| 9 | Terminal: a live exec session as a JulOS tile, recorded; in "auto" an AI may open one itself, recorded and told (decision 64) | |
| 10 | The move: every running stack adopted, five real deploys, Dockhand stopped 14 days, then removed with the owner's yes | on the machine, with the owner |

Parts the base lacks (dense table mode, code editor, difference view, log view, sparkline, state tag): built in `Components/` as stopgaps marked for the base
(CODE-07) and told to the base chief chat.
