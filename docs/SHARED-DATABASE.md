# The shared database server (step D2)

What the docker app does with the shared PostgreSQL server, and what the machine must set up first. Design: [DESIGN.md](DESIGN.md) section 5. Nothing here is deployed by the app: the first set-up is a script run by a person (later the first line of the machine).

## The three kinds of user

| User | May | Made by |
|---|---|---|
| The first user (the server's superuser) | everything; used by no program in normal running | the server |
| `installer` | make users and databases, nothing else; no statistics right (it sees the database name of every session, never the text of a query); it can act (SET ROLE) only as users it made, and reads a size by acting as that user, so the core's databases stay out of its reach | `deploy/shared-db/bootstrap.sql` |
| `julos`, `docker`, `proxy` (the core) | their own database | the same script |
| `app_<id>` | open its own database `app_<id>_g1` and no other, not even `postgres` or `template1`; make no database, no user | the installer, when the page "Databases" makes the app's database |

## Set-up on the server (once)

Run `psql -U <first user> -f deploy/shared-db/bootstrap.sql` as the first user, on PostgreSQL 16 or newer (an older server is refused, and the script stops at the first error). At its end it asks for a password four times (the installer and the three core users) with psql's `\password`: typed at the terminal and hashed by psql, so no password stands on a command line, in the shell history or in the process list. If a typo stops it there, everything is already made and only passwords are missing: do not run the script again (it would stop at the first `create role`); start `psql -U <first user>` and run `\password installer`, `\password julos`, `\password docker`, `\password proxy` for the ones not yet set. Keep them in your password manager, not in a file of a repository. Then give the docker app the installer's connection string as the one line of the file `shared-db.conf` in the app's data folder (`/data` in the container; the Compose file may hold no variable, base rule OPS-02, and the file is read without a restart). For a start with `dotnet run`, the variable `DOCKER_SHARED_DB` works too and wins:

```
Host=<server>;Database=postgres;Username=installer;Password=<installer password>
```

A file the app cannot read (an unknown keyword, a URL form, the old `DOCKER_SHARED_DB=...` line, a file over 4 KiB) shows "the setting cannot be read" on the page and in make and remove; the string is never repeated. A changed file takes effect at the next look: the data source is made again and the old one closed after a minute. Without the file (and without the variable) the page says there is no shared server and nothing else of the app is affected. The server's sign-in file (`pg_hba.conf`, DESIGN 5.1) is part of the machine's first line, not of this script.

## What "make" does (one statement per step, as the installer)

1. `create role app_<id> login ... connection limit <n> password <random>` (no superuser, no create-database, no create-role).
2. `comment on role` with the app's id comes first of all (so a leftover can always be named), then `grant app_<id> to installer with inherit false, set true`: PostgreSQL 16 and later give the maker of a role no way to act as it, and a database can be owned by another user only by a user that can SET ROLE to it.
3. `create database app_<id>_g1 owner app_<id>`.
4. As the app's user: `revoke all on database ... from public`, so nobody else may connect.
5. `alter role ... in database ... set statement_timeout / idle_in_transaction_session_timeout / lock_timeout`: defaults (the user could lift them itself, DESIGN A6).

Every name goes through the server's `format()` with `%I`, every value with `%L`; an id must match `[a-z][a-z0-9-]{0,31}` and not be a reserved word first. The password is made with the system's random generator, shown once on the page and kept nowhere. The role's comment holds the app's id (`app:<id>`; set right after the user is made, so even a leftover can be named; a user without it is named back by turning its underscores into dashes), so the page can name it and remove it by that id.

## What "make" guarantees on a cancel or a failure

From `create role` on, the request's cancel token is let go: the steps and a rollback run to their end, so the result is a whole database or nothing. Any failure (a timeout too, not only the server's refusal) takes back what was made, on a connection of its own. If even that fails, the user stays; the list shows it with an empty database and "remove" cleans it up. The password is shown once on the page (DECISIONS 29; with installs it will go to `task.secret`); a failure of the note in the security history or of the new look after a success is logged and never hides it.

## What "remove" does

Refused, before anything is dropped, when:

- the id is reserved or not valid, or the user does not exist;
- the installer did not make the user (it holds no membership in it: the core's users and anything made by hand are out);
- a container of the app still runs (the family's app label, a Compose project named like the app, or a name exactly `app-<id>-g<n>` with Compose's suffix; the look at the machine is refreshed first, and if it failed, is missing or is older than 60 s, the removal is refused);
- someone is connected to any of its databases (no FORCE);
- the user holds a right the installer cannot take away: on a core database, or inside another app's database (for example a table grant). Remove the app that granted it first.

Before the drops the installer clears what an app owner can do on purpose: it revokes a grant of connect on another app's database (as that database's owner, by its SET right) and resets the template flag of the user's own database. Then, as the app's user, `drop database`, then `drop role`. If a step still fails halfway, the message says what may be left and the list shows it for a new try. The person types the app's id again; both steps ask for a fresh proof.

## Proven by tests (a throwaway PostgreSQL 18)

`tests/DockerApp.Tests/DatabaseTests.cs` runs the bootstrap script on the throwaway server with unique names and shows: an app user cannot open another app's database, a core database, `postgres` or `template1`; cannot make a database or a user, change another user or act as the installer; the installer cannot reach the core's databases, cannot make a superuser; the connection limit, the statement limit, the idle-in-transaction limit and the lock-wait limit hold; a quote in a password or a bad id cannot change a statement; removal refuses a user the installer did not make, a database in use, and a right it cannot take away (before anything is dropped), and clears a grant of connect from another app and a template flag; a cancelled make ends whole and a failed one is taken back; the installer sees no query text and holds no statistics right.
