# Docker

Docker shows you, on one page, what runs on your machine: every stack and container, whether it is healthy, and exactly which image it was made from.

![What runs on this machine: stacks and containers with state, health, image fingerprint and the catalog's hint](docs/screenshots/machine-wide-light.png)

## What it does

- **One honest page of what runs.** Every Docker Compose stack and every container of the family, with its state, its health and how long it has been up.
- **The exact image, not just a name.** Each container shows the fingerprint of its image, so you can tell "the same tag" from "the same image".
- **What is newer.** When the machine has a catalog of the versions that exist, each container says whether it is the newest, whether a newer one is known and from when it may run, or that it is not in the catalog at all.
- **One shared database server for the apps.** Make an app's own user and database on it with sensible limits (connections, how long a statement may run), see their size and use, and remove them again. Making and removing ask you to confirm it is you, and removing is refused while the app runs.
- **Nothing here can start or stop a container.** The page of what runs only reads. It never sees a container's environment, its passwords or its mounts, and it has no button that starts, stops or removes.
- **A small guard in front of Docker.** The app never touches Docker's socket itself: a tiny program with a handful of fixed read commands stands in between, and it answers only this app.
- **Sign in once for the whole family.** Use the same account as in the other apps of the family; it works on your phone and in any browser, in light or dark, in English and German.

<p>
  <img src="docs/screenshots/machine-phone-light.png" alt="The same page on a phone, light" width="280">
  <img src="docs/screenshots/machine-phone-dark.png" alt="The same page on a phone, dark" width="280">
</p>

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

The guard reads Docker through its socket, `/var/run/docker.sock`, and needs the number of the group that owns it. The Compose file says `999`, the usual one;
if `getent group docker` on your machine shows another number, change it in `docker-compose.yml` before you start.

To use a shared database server, set it up once with `deploy/shared-db/bootstrap.sql` and put the installer's connection string into the file `shared-db.conf` of the app's data volume (see [docs/SHARED-DATABASE.md](docs/SHARED-DATABASE.md)).

To compare with a catalog, put a file `catalog.json` in the app's data volume (the format is in `docs/catalog.example.json`).

For anything but this machine, put a reverse proxy with HTTPS in front and set its address in the app (Settings, Installation, trusted proxies).

**On a server, from released images:** `deploy/server-compose.example.yml` is the shape of a stack that pulls the two images (`ghcr.io/OWNER/REPO` and `ghcr.io/OWNER/REPO-filter`, for linux/amd64 and linux/arm64) by version instead of building them. The database password sits in a secret file, the port is bound to the host's loopback only, and the filter's group number must be the host's docker group id.

**Update:** get the new version of the repository and run `docker compose up -d --build` again.

**Backup:** everything worth keeping is in two volumes, `db` (the database) and `data` (the server's key file). Back up both.

## More

- How the app and its guard are designed: [docs/DESIGN.md](docs/DESIGN.md); the shared database server: [docs/SHARED-DATABASE.md](docs/SHARED-DATABASE.md)
- Working on Docker: [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md)
- What changed in each version: [CHANGELOG.md](CHANGELOG.md)
- The rules of the app family: [base/RULES.md](base/RULES.md)
