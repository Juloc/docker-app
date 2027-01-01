# Docker: rules of this repository

Runs and watches every Docker Compose stack on the person's machine from one calm page: what runs, how it does, and each thing to do with it.

Built on the shared framework, base version: **2.0.1-dev.197**. `base/` is a copy and is never edited here; a fault or a missing part is mended in the base repository. How an app is built: [base/START.md](base/START.md). What runs and what is open: [docs/STATE.md](docs/STATE.md).

## Special here

- The app runs as root with the Docker socket: every action is a security matter. `Logic/Machine/Guard.cs` decides who may act on the app itself, the core and other stacks.
- Secrets (settings, logs, database passwords) never reach a model. An answer to a tool is hidden as a whole (`Logic/Stacks/AnswerMask.cs`), never field by field.
- The Compose check sees exactly what can later run, profiles included; a test of the check renders with real `docker compose config`. A new text with a forbidden word is never rendered.
- Exceptions to the Compose rules stay the owner's; images need a fixed version; the app cannot replace itself while it runs.
- Never start a stack from a stale stored record: take what runs before using the stored version; back up and keep a way back around updates and restores.
- Data in volumes and databases is precious: nothing deletes it without the person's own step.
- Tests never reach a real Docker socket: set `DOCKER_SOCKET` to the stand-in.
- Other apps rely on [docs/INSTALL-CONTRACT.md](docs/INSTALL-CONTRACT.md) and [docs/UPDATES-CONTRACT.md](docs/UPDATES-CONTRACT.md).
- Nothing private in the repository, also not in tests and pictures.

## Where things are

| Path | What |
|---|---|
| `src/DockerApp/` | `DockerAppHost.cs` (what the app is), `Data/`, `Logic/`, `Service/`, `Pages/`, `Components/`, `Workers/`, `Integrations/`, `Texts/`, `Migrations/` (only added) |
| `src/DockerApp/Integrations/Docker` | the app's own door to the Docker Engine API and to `docker compose` |
| `src/DockerApp/Logic/Install`, `Logic/Updates`, `Logic/Backup` | catalog installs, updates, backup and restore |
| `catalog`, `scripts/catalog-publish.sh` | catalog sources and publishing |
| `deploy/stack` | the production stack; pins the version (`scripts/check-stack.sh`) |

Look up when needed: [DECISIONS](docs/DECISIONS.md) (why), [DESIGN](docs/DESIGN.md) (read by section), [BACKUP](docs/BACKUP.md), [CATALOG](docs/CATALOG.md), [SHARED-DATABASE](docs/SHARED-DATABASE.md), [DEVELOPMENT](docs/DEVELOPMENT.md), [LESSONS](docs/LESSONS.md) (before touching installs or restarts).

## Run and check

- Run: see [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md).
- Test what you changed: `devq nice -n 10 dotnet test --project tests/DockerApp.Tests/DockerApp.Tests.csproj -- --filter-class "*<Name>*"` with `BASE_TEST_DB` set. All checks run on GitHub on every push; the tests that need a real Docker run only there.
- Keep `scripts/walkthrough-seed.sql` and `scripts/walkthrough-pages.txt` in step, so every list is walked with rows in it.
- Rolling out: what touches data, sign-in, rights or the deploy and backup code goes live only after its tests are green on GitHub; looks and words at once.
