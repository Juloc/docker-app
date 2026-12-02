# The shared database server (step D2)

What the docker app does with the shared PostgreSQL server, and what the machine must set up first. Design: [DESIGN.md](DESIGN.md) section 5. Nothing here is deployed by the app: the first set-up is a script run by a person (later the first line of the machine).

## The three kinds of user

| User | May | Made by |
|---|---|---|
| The first user (the server's superuser) | everything; used by no program in normal running | the server |
| `installer` | make users and databases, read sizes and connection counts, nothing else; it can act (SET ROLE) only as users it made, so the core's databases stay out of its reach | `deploy/shared-db/bootstrap.sql` |
| `julos`, `docker`, `proxy` (the core) | their own database | the same script |
| `app_<id>` | open its own database `app_<id>_g1` and no other, not even `postgres` or `template1`; make no database, no user | the installer, when the page "Databases" makes the app's database |

## Set-up on the server (once)

Run `deploy/shared-db/bootstrap.sql` as the first user with psql (`-v installer_password=...` and one password per core user; values nobody keeps in a repository). Then give the docker app the installer's connection string:

```
DOCKER_SHARED_DB=Host=<server>;Database=postgres;Username=installer;Password=<installer password>
```

Without `DOCKER_SHARED_DB` the page says there is no shared server and nothing else of the app is affected. The server's sign-in file (`pg_hba.conf`, DESIGN 5.1) is part of the machine's first line, not of this script.

## What "make" does (one statement per step, as the installer)

1. `create role app_<id> login ... connection limit <n> password <random>` (no superuser, no create-database, no create-role).
2. `grant app_<id> to installer with inherit false, set true`: PostgreSQL 16 and later give the maker of a role no way to act as it, and a database can be owned by another user only by a user that can SET ROLE to it.
3. `create database app_<id>_g1 owner app_<id>`.
4. As the app's user: `revoke all on database ... from public`, so nobody else may connect.
5. `alter role ... in database ... set statement_timeout / idle_in_transaction_session_timeout / lock_timeout`: defaults (the user could lift them itself, DESIGN A6).

Every name goes through the server's `format()` with `%I`, every value with `%L`; an id must match `[a-z][a-z0-9-]{0,31}` and not be a reserved word first. The password is made with the system's random generator, shown once on the page and kept nowhere. The role's comment holds the app's id (`app:<id>`), so the page can name it and remove it by that id.

## What "remove" does

Refused when the id is reserved or not valid, when the user does not exist, when the installer cannot act as it (so the core's users and anything made by hand are out), when a container of the app still runs (as the filter shows it: the family's app label, a name like `app-<id>-g1`, or a Compose project named like the app; if the machine is not known, it refuses too), and when someone is connected to the database (no FORCE). Otherwise: `drop database` as the app's user, then `drop role`. The person types the app's id again; both steps ask for a fresh proof.

## Proven by tests (a throwaway PostgreSQL 18)

`tests/DockerApp.Tests/DatabaseTests.cs` runs the bootstrap script on the throwaway server with unique names and shows: an app user cannot open another app's database, a core database, `postgres` or `template1`; cannot make a database or a user, change another user or act as the installer; the installer cannot reach the core's databases, cannot make a superuser; the connection limit, the statement limit, the idle-in-transaction limit and the lock-wait limit hold; a quote in a password or a bad id cannot change a statement; removal refuses a user the installer did not make and a database in use.
