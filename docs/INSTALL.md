# Running Docker

At the first start the setup asks for the setup code from the log, then creates the first account (password, authenticator app, recovery codes). The settings live in the app; to sign in with the account of your family's centre, open "Connect to another app" in the person menu.

The app reads Docker through its socket, `/var/run/docker.sock`. It runs as root inside its container with one right only (reading and writing files), so it can also take over stacks whose files only root may read.

The guard never starts or stops the stack it belongs to. To protect more (the reverse proxy, a database that everything depends on), list their container names or Compose projects, separated by commas, in its `DOCKER_PROTECTED` setting (their logs are then only for people who may write).

To use a shared database server, set it up once with `deploy/shared-db/bootstrap.sql` and put the installer's connection string into the file `shared-db.conf` of the app's data volume (see [SHARED-DATABASE.md](SHARED-DATABASE.md)).

To compare with a catalog, put a file `catalog.json` in the app's data volume (the format is in `docs/catalog.example.json`).

For anything but this machine, put a reverse proxy with HTTPS in front and set its address in the app (Settings, Installation, trusted proxies).

**On a server, from released images:** `deploy/server-compose.example.yml` is the shape of a stack that pulls the image (`ghcr.io/OWNER/REPO`, for linux/amd64 and linux/arm64) by version instead of building them. The database password sits in a secret file, the port is bound to the host's loopback only.

**Backup:** everything worth keeping is in two volumes, `db` (the database) and `data` (the server's key file). Back up both.
