# Changelog

Versions follow SemVer. The version stands in `Directory.Build.props`.

## Unreleased

- The page "What runs on this machine": each stack and container with its state, health and image fingerprint, and (when the machine has a catalog file) what the catalog knows that is newer.
- The filter in front of the Docker socket, in its own small container: reads only, its own fixed commands, its own label filter, the caller named by the kernel.
- The page "Databases": the apps' databases on the shared PostgreSQL server with size, connections and limits; make a database and its user (the password is shown once) and remove one (typed confirmation, refused while the app runs), both with a fresh proof. Needs `DOCKER_SHARED_DB`; see `docs/SHARED-DATABASE.md`.
- Roles owner and admin; sign-in through the centre as in every app of the family.

## 0.1.0

- Made from base 1.2.0 with `new-app.sh`.
