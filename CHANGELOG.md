# Changelog

Versions follow SemVer. The version stands in `Directory.Build.props`.

## Unreleased

- Version 0.1.0-dev.1 (first dev pre-release). A workflow builds the app image and the filter image (amd64 and arm64) on a tag; a pre-release tag gets no `latest`. `deploy/server-compose.example.yml` is the shape of a server stack that pulls them.
- The page "What runs on this machine": each stack and container with its state, health and image fingerprint, and (when the machine has a catalog file) what the catalog knows that is newer.
- The filter in front of the Docker socket, in its own small container: reads only, its own fixed commands, its own label filter, the caller named by the kernel.
- The page "Databases": the apps' databases on the shared PostgreSQL server with size, connections and limits; make a database and its user (the password is shown once) and remove one (typed confirmation, refused while the app runs), both with a fresh proof. Needs the installer's connection string in `shared-db.conf` in the data folder (or `DOCKER_SHARED_DB`); see `docs/SHARED-DATABASE.md`. A removal clears what another app could do against it or refuses before dropping anything; the installer has no statistics right; `bootstrap.sql` asks for passwords with `\password`.
- Roles owner and admin; sign-in through the centre as in every app of the family.
- The airy look of the base 1.3.0 (the Kit): the pages follow their screens from the UI Designer. A stack opens its own page (`/stacks/{name}`) with its containers and the details of one of them; the databases are rows, a removal and the password result are sheets. Parts the base lacks are in `docs/MISSING-PARTS.md`.

## 0.1.0

- Made from base 1.2.0 with `new-app.sh`.
