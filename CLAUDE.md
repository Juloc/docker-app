# Docker: start here

Runs and watches every Docker Compose stack on the person's machine from one calm page: what runs, how it does, and each thing to do with it.

Built on the shared framework. base version: **2.0.1-dev.159** (the copy in `base/`, never edited here).

**Read first:** [base/START.md](base/START.md) (how an app is built; until this copy has it, [base/RULES-INDEX.md](base/RULES-INDEX.md)), then [docs/STATE.md](docs/STATE.md) (what runs, what is open).

## Special here

- The app runs as root with the Docker socket: every action is a security matter. `Logic/Machine/Guard.cs` decides who may act on the app itself, the core and other stacks.
- Secrets (settings, logs, database passwords) never reach a model; exceptions to the Compose rules stay the owner's; images need a fixed version; the app cannot replace itself while it runs.
- Never start a stack from a stale stored record: take what runs before using the stored version; back up and keep a way back around updates and restores.
- Data in volumes and databases is precious: nothing deletes it without the person's own step.
- Tests never reach a real Docker socket: set `DOCKER_SOCKET` to the stand-in.
- Other apps rely on `docs/INSTALL-CONTRACT.md` and `docs/UPDATES-CONTRACT.md`.
- Deploy gate: the deploy script takes only commits a green night tested; a fault fix beyond it has a `Fix: ` subject and its own test.

## Where things are

| Path | What |
|---|---|
| `src/DockerApp/Integrations/Docker` | the app's own door to the Docker Engine API |
| `src/DockerApp/Logic/Install`, `src/DockerApp/Logic/Updates` | catalog installs, updates |
| `src/DockerApp/Logic/Backup` | backup and restore |
| `catalog`, `scripts/catalog-publish.sh` | catalog sources and publishing |
| `deploy/stack` | the production stack; pins the version (`scripts/check-stack.sh`) |

## Look up when needed

- [docs/DESIGN.md](docs/DESIGN.md), [docs/SCOPE.md](docs/SCOPE.md): design and scope, read by section
- [docs/DECISIONS.md](docs/DECISIONS.md): why things are as they are
- [docs/BACKUP.md](docs/BACKUP.md), [docs/CATALOG.md](docs/CATALOG.md), [docs/SHARED-DATABASE.md](docs/SHARED-DATABASE.md): backup, catalog, shared PostgreSQL
- [docs/LESSONS.md](docs/LESSONS.md): mishaps, read before touching installs or restarts
- [docs/DEPLOY-TOOLS.md](docs/DEPLOY-TOOLS.md), [docs/V1-BUILD.md](docs/V1-BUILD.md), [docs/CONCEPT-FULL-CONTROL.md](docs/CONCEPT-FULL-CONTROL.md), [docs/SECURITY-REVIEW-D0.md](docs/SECURITY-REVIEW-D0.md): earlier designs and the security review
