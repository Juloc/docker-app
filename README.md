# Docker

Docker runs and watches every Docker Compose stack on your machine from one calm page: what runs, how it is doing, and one place for each thing you do with it, on a computer and on a phone.

![Every stack on this machine: its state, health, load and ports, with the actions in the page head](docs/screenshots/stacks-wide-light.png)

## What it does

- **Every stack, one list.** Each Compose stack on the machine, also the ones started by hand, with its state, health, uptime, load and ports. A row folds open to its containers; a click on the name opens the stack's own page.
- **One place for each action.** Start, stop, restart, update, pull or take down a stack or a container from its "..." menu or from its page, the same entries in the same order. The button is the confirmation; only steps that cannot be undone, or that touch the core of the machine, ask once in a small dialog that names what they affect.
- **Install from the family's store.** Apps of the family install with one click: database, address and health check included. A stack that was installed by hand can be taken into the store with its data: every volume is copied first, and if anything fails the old version starts again by itself.
- **Updates you can trust.** See which stacks have a newer version, update one or all, inside a time window you choose. A guarded update watches the new version's health and brings the old one back if it is not good; every saved version of a stack's file stays one click away.
- **Logs and a terminal.** One live log view for one or several containers, with pause, search and download; a terminal inside a container for the people who may change things.
- **Guarded by design.** The app never touches Docker's socket itself: a small guard with fixed commands stands in between. The core stacks and the app itself are protected, and every action leaves a line in the history.
- **One account for the whole family.** Sign in with the same account as in the other apps; light or dark, English or German.

<p>
  <img src="docs/screenshots/stacks-phone-light.png" alt="The stacks on a phone, light" width="220">
  <img src="docs/screenshots/stack-phone-light.png" alt="One stack on a phone: its actions, its containers and its load" width="220">
  <img src="docs/screenshots/menu-phone-dark.png" alt="The menu of a stack on a phone, dark" width="220">
</p>

![A question as a small dialog over the list, naming the stack it affects](docs/screenshots/dialog-wide-dark.png)

## Install

You need Docker with Compose. In the folder of this repository:

```bash
docker compose up -d --build
```

```bash
docker compose logs app
```

Open `http://localhost:8080`. At the first start the setup asks for the setup code from the log, then creates the first account
(password, authenticator app, recovery codes). The settings live in the app; to sign in with the account of your family's centre,
open "Connect to another app" in the person menu.

The guard reads Docker through its socket, `/var/run/docker.sock`, and needs the number of the group that owns it. The Compose file puts the app's user into a group numbered `999`, the usual one;
if `getent group docker` on your machine shows another number, add `group_add: ["<that number>"]` to the `app` service in an override file of your own (`docker-compose.override.yml`, not committed) before you start.

The guard never starts or stops the stack it belongs to. To protect more (the reverse proxy, a database that everything depends on), list their container names or Compose projects, separated by commas, in its `DOCKER_PROTECTED` setting (their logs are then only for people who may write).

To use a shared database server, set it up once with `deploy/shared-db/bootstrap.sql` and put the installer's connection string into the file `shared-db.conf` of the app's data volume (see [docs/SHARED-DATABASE.md](docs/SHARED-DATABASE.md)).

To compare with a catalog, put a file `catalog.json` in the app's data volume (the format is in `docs/catalog.example.json`).

For anything but this machine, put a reverse proxy with HTTPS in front and set its address in the app (Settings, Installation, trusted proxies).

**On a server, from released images:** `deploy/server-compose.example.yml` is the shape of a stack that pulls the image (`ghcr.io/OWNER/REPO`, for linux/amd64 and linux/arm64) by version instead of building them. The database password sits in a secret file, the port is bound to the host's loopback only, and the app's group number must be the host's docker group id.

**Update:** get the new version of the repository and run `docker compose up -d --build` again; on a server, change the image's version in the stack file and run `docker compose up -d`.

**Backup:** everything worth keeping is in two volumes, `db` (the database) and `data` (the server's key file). Back up both.

## More

- How the app and its guard are designed: [docs/DESIGN.md](docs/DESIGN.md); the shared database server: [docs/SHARED-DATABASE.md](docs/SHARED-DATABASE.md)
- Working on Docker: [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md)
- What changed in each version: [CHANGELOG.md](CHANGELOG.md)
- The rules of the app family: [base/RULES.md](base/RULES.md)
