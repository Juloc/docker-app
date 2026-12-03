# Plan: JulOS's Postgres becomes the shared PostgreSQL of the home server

> **Draft, 2026-12-02.** Waits for the owner's decision. Rehearsed once on a throwaway server (see the next section); nothing has been run on the real server.

## Result on the server (2026-12-03)

Phases 0.5 to 5 ran on the server on 2026-12-03, done by the agent alone, with about 2 minutes of downtime. All checks passed: the first user renamed (OID 10 `postgres`), 39 tables with the same row counts in `julos` and `julos_old`, every object owned by `julos`, the sequences at the highest ids, 8 `pg_hba.conf` rules without error, the old superuser password removed, and a TCP sign-in as `postgres` refused afterwards. JulOS started with `Passfile=` and reported its database ready.

How it differed from the steps below (the owner's choice that evening):
- **Nobody typed a password.** The owner could not watch during the downtime (he reaches the agent only through JulOS). So a one-off container made the four passwords from `/dev/urandom` and wrote them into `move-secrets/` at the root of the volume `julos_pgdata` (owner postgres, mode 0700/0600) and JulOS's `/data/pgpass`. `psql` set them from those files (`\set pw `cat ...``), so no password was on a command line, in a log or in front of anyone. To get one, or to set a new one: the DB shell, `gosu postgres psql -U postgres`, `\password <name>`, then update the file that uses it.
- **One-off containers instead of the DB shell.** Every step ran in a short-lived `postgres:18.6` container through Dockhand's API, sharing the network of `julos-db-1` (`networkMode: container:julos-db-1`) and signing in over TCP with the old password from Git, until phase 4 removed it. The `pg_hba.conf` check, the reload and `alter role postgres password null` ran in one session, so a broken file would have been put back before the reload.
- **Phase 1.1 (JulOS's own backup) was skipped.** The `pg_dump` and roles copy of 1.2 and the cold volume copy of 2.2 (`julos_pgdata_pre_shared`) are the way back.
- Subnets and fixed addresses (0.2): chosen in the stack repository (its pull request for this move), not repeated here.

Phase 6 ran the same evening: a one-off container wrote `db-password` and `shared-db.conf` into `docker-app_data` from `move-secrets/` (owner 10020, mode 0600), the stack `docker-app` (0.1.0, public images, the host's docker group id) was deployed from the stack repo, the app applied its 16 migrations on the shared server and is healthy. Not yet checked: 6.4 (a probe database on the page; needs the owner's first account). Still open: phase 7 (after 14 days: drop `julos_old`, delete the `pre-shared-*` files, `/tmp` dumps and the volume `julos_pgdata_pre_shared`).

## Rehearsal result (2026-12-02)

Run on the dev machine only, in throwaway containers (`postgres:18.6`, `ghcr.io/juloc/julos:0.37.0`, throwaway passwords, two private test subnets; everything removed afterwards). Test data: one user, 25 `security_audit` rows. Phases 0.5 to 5.3 were run as written, with the corrections below.

| Point | Result |
|---|---|
| (a) The bootstrap role can be renamed | **Passed.** `alter role julos rename to postgres` through `tmp_rename` works on 18.6; OID 10 stays a superuser. Q1's fallback is not needed. |
| (b) `pg_restore --role=julos` gives everything to `julos` | **Passed.** All 79 indexes, 39 tables and 7 sequences and the one function are owned by `julos`; 0 objects owned by `postgres`. The restore ran with `--exit-on-error --single-transaction` without error. |
| (c) Npgsql reads `Passfile=` | **Passed.** JulOS 0.37.0 started with `Passfile=/data/pgpass` (mode 0600, uid 1654, line `*:*:julos:julos:<pw>`), no `Password=` anywhere, and connected as `julos` from the fixed address. A wrong password in the file gave `28P01 password authentication failed`, so the file is really the source. `backup create` also works as the ordinary `julos`. |
| (d) `pg_hba.conf` | **Passed.** 8 rules, `error` empty everywhere, reload clean. Allowed and refused connections tested from containers on the right and wrong networks and addresses (list below). |
| (e) `peer` and the health check | **Passed.** `gosu postgres psql -U postgres` works through the socket; as root, as another OS user, or as `installer`/`julos` over the socket it is refused. The new health check `gosu postgres pg_isready -U postgres -d postgres` turns the container healthy after the recreate; the old one still reports "accepting" while the log gets a refusal line per call (4.5 confirmed). |

Also checked:
- Row counts of all 39 tables before (step 0.6) and after (3.6) are identical.
- Sequences after the move: `security_audit_id_seq` is 25 (`is_called` true); the first insert as `julos` got id 26. The six other sequences belong to empty tables.
- `bootstrap.sql` (sha256 matched `5bed19e6...`) ran in a real TTY, and all four `\password` prompts (twice each) took the typed values. All four roles have a SCRAM password afterwards.
- A fresh JulOS 0.37.0 on an empty database owned by an ordinary role (no superuser) applied all 39 migrations. The claim in section 4 holds.

Connection tests (all as in 2.3; `x` means the refusal comes before any password):

| From | As, to | Result |
|---|---|---|
| `<DOCKER_APP_IP>` on `db-admin` | `installer` to `postgres` / `docker` to `docker` | allowed |
| `<DOCKER_APP_IP>` | `installer` to `julos` or `docker`; `docker` to `julos`; `julos`, `proxy`, `postgres` anywhere | refused |
| another address on `db-admin` | `installer`, `docker` | refused |
| `db-apps`, automatic address | `installer`, `postgres`, `julos`, `docker`, `proxy` | refused |
| `<JULOS_DB_IP>` | `julos` to `julos` | allowed; wrong password refused by the password check |
| `<JULOS_DB_IP>` | `julos` to `postgres`, `docker`, `julos_old`; `installer` to `postgres` | refused |
| `db-apps` | `app_t1` to `app_t1_g1` | allowed |
| `db-apps` | `app_t1` to `julos`, `docker`, `postgres`, `template1` | refused by `pg_hba.conf` |
| `db-apps` | `app_t1` to `app_t2_g1` | refused by the database (`revoke connect`, "permission denied for database") |
| `db-admin` | `app_t1` to its own database | refused |
| container only on the old `default` network | anything | host `shared-db` does not resolve |

The installer made `app_t1` and `app_t2` as in SHARED-DATABASE.md (`create role`, `grant ... with inherit false, set true`, `create database`, `set role`, `revoke`) without a problem.

Corrections to the plan (made in the text above and below):
1. 3.6 check 3: the single-sequence spot check is replaced by a `pg_sequences` listing and an insert test.
2. 5.3 and the "JulOS cannot sign in" box: the refusal text is `pg_hba.conf rejects connection`, not "no pg_hba.conf entry" (line 8 matches everything).
3. 5.2: the recreated `db` has an empty `/tmp`.

Things that differ from the real run, and were not checked:
- No Dockhand: its terminal and TTY behaviour (Q9) are untested. Here `script -qec "docker exec -it ..."` gave a working TTY for `\password`; with `docker exec -i` without a TTY `\password` was not tried.
- Commands ran as `docker exec` and `docker run`, not through a Git-synced Compose file; the recreate of `db` and `julos` used the same settings by hand. `db` got the networks one by one, not from Compose. The Compose file itself (5.1) was not run.
- JulOS's sign-in, desktop and stored passwords were not exercised (no signed-in user); only start-up, the schema, `backup create` and the SQL path as `julos`. `secret.key` was kept in the same volume, so it is untouched by construction.
- Phases 6 and 7 and the ways back R1 to R4 were not run (R4's sequence bug was not reproduced either).
- The real server's disk, size, the Dockhand deploy and Docker's "Pool overlaps" check against the real networks are unknown.

Time (machine time on 9.6 MB of data; the owner's typing and clicking in Dockhand come on top):

| Phase | Time |
|---|---|
| 0.5, 0.6, 1 (read, row counts, two dumps) | 1 s |
| 2 (stop, cold copy of a 50 MB volume, start) | 5 s |
| 3 (rename, move aside, `bootstrap.sql` with 8 passwords, dump and restore, checks) | about 30 s |
| 4 (new `pg_hba.conf`, check, reload) | 2 s |
| 5 (networks, recreate `db`, JulOS start with `Passfile`, `Migration(en) angewendet`) | about 25 s, of which about 12 s is JulOS's start |

So the machine part of the window is about 1 to 2 minutes; the estimate of 20 to 30 minutes for the real window stays, because the typing, the Dockhand terminal and the checks dominate. The cold copy of the real volume grows with its size.

---

Read-only draft. Nothing was changed. Host names, IPs, subnets and domains are placeholders.

Sources read:
- `julos/docs/SYSTEM-PLAN.md` (5.15, OPS-01's second shape, F8)
- `docker-app/docs/DESIGN.md` (5.1 to 5.4, 7.2, 10, 12)
- `docker-app/docs/SHARED-DATABASE.md`
- `docker-app/docs/DECISIONS.md` (19 to 31)
- `docker-app/deploy/shared-db/bootstrap.sql`
- The stack clone's `JulOS/docker-compose.yml`
- JulOS's own backup code: `src/JulOS.Backend/Data/DbDump.cs` and `src/JulOS.Frontend/Cli/BackupCli.cs`

---

## 0. Four findings that shape the plan

1. **bootstrap.sql cannot run as it is on this server.** It does `create role julos` and `create database julos`. On this server `julos` already exists, and it is the server's first user: `POSTGRES_USER: julos` makes it the bootstrap superuser, OID 10. The database `julos` also exists already. The script stops at its first `create`. So before the script runs, the first user is renamed and the old database is moved aside.
2. **PostgreSQL 16 and later do not let the bootstrap superuser lose its superuser right.** DESIGN 5.4 says so from memory. So "demote julos" will not work. The plan renames the bootstrap role from `julos` to `postgres`. Then the script makes a new, ordinary `julos`, and JulOS's data is copied into a new `julos` database owned by that role.
3. **JulOS's own restore probably leaves sequences behind (a bug to confirm).** `DbDump.RestoreAsync` copies the rows with `COPY` but never calls `setval`. Seven tables have `bigserial` or `generated always as identity` ids (013, 018, 019, 021, 022, 024, 029). After a restore with `dotnet JulOS.dll backup restore`, the next insert into one of them would likely fail with "duplicate key". So this plan moves the data with `pg_dump` and `pg_restore` from the server's own image, which handle sequences. JulOS's own backup is the second safety net. Its restore needs the sequence fix in step R4.
4. **JulOS has no setting for a password file.** It reads only `JULOS_DB`. Npgsql understands `Passfile=` inside the connection string. That keeps the new password out of the Compose file and out of `docker inspect`, with no JulOS code change. This must be proven in the rehearsal (step 0.1).

---

## 1. Today's state (from the files)

| What | Today |
|---|---|
| Image | `postgres:18.6` (service `db` in the stack `JulOS`) |
| Volume | `julos_pgdata`, mounted at `/var/lib/postgresql`. PostgreSQL 18's data folder is inside it (`/var/lib/postgresql/18/docker`; confirm with `show data_directory;`). |
| Users | Only `julos`. It is the bootstrap superuser, made by `POSTGRES_USER`. Its password stands in plain text in the Compose file (in Git). There is no `postgres` role (confirm in step 0.5). |
| Database | `julos`, owned by `julos`, made by `POSTGRES_DB`. |
| Sign-in file (`pg_hba.conf`) | The image's default, in the data folder. Local socket: `trust` for everyone. Any network: `host all all all scram-sha-256`. |
| Network | `db` is only on the stack's `default` network. That network has a subnet Docker picked, not a fixed one. No published port. |
| How JulOS connects | `JULOS_DB: Host=db;Database=julos;Username=julos;Password=<fixed password>`, over `default`, as the superuser. |
| Health check | `pg_isready -U julos -d julos` |
| JulOS's own backup | Daily data-only dump into the volume `julos_backup` (`/backup`). Made by hand with `dotnet JulOS.dll backup create`. |
| docker-app | Not deployed from the stack repo. It has no release tag yet, its packages are private, and its examples run their own `postgres:18`. |
| Deploys | Git change in the stack repo, then Dockhand's Git sync recreates the stack. |

---

## 2. Target state

### 2.1 Networks (both owned by the JulOS stack, because it owns the server)

| Docker network | Kind | Members | Purpose |
|---|---|---|---|
| `db-apps` | `internal: true` (no way out), fixed `<DB_APPS_NET>` (/24), automatic addresses only from an `ip_range` in its upper half | `db` (alias `shared-db`), `julos` at a fixed `<JULOS_DB_IP>`, later every app the installer installs | Ordinary users reach their own database |
| `db-admin` | `internal: true`, fixed `<DB_ADMIN_NET>` (/28) | `db` (alias `shared-db`) and the docker app at a fixed `<DOCKER_APP_IP>`, nothing else | The installer, and the docker app's own database |

- `db` leaves the stack's `default` network.
- No published port anywhere.
- Both subnets must not overlap the home network, `julos-edge`, `dev-lan-safe` or the fixed `/24`s of other stacks.

### 2.2 Roles

| Role | Kind | Database | Password | Reached from |
|---|---|---|---|---|
| `postgres` (the first user; today's `julos` renamed) | superuser, bootstrap role | all | **none** (set to NULL) | only the socket inside the `db` container, as OS user `postgres` (`peer`) |
| `installer` | `createrole createdb noinherit`, connection limit 5 | connects only to `postgres` | owner's, kept in `/data/shared-db.conf` of the docker app | `<DOCKER_APP_IP>` |
| `julos` | ordinary, owns database `julos` | `julos` | owner's, kept in `/data/pgpass` of JulOS | `<JULOS_DB_IP>` |
| `docker` | ordinary, owns database `docker` | `docker` | owner's, kept in `/data/db-password` of the docker app | `<DOCKER_APP_IP>` |
| `proxy` | ordinary, owns database `proxy` | `proxy` | owner's, kept in his password manager | nowhere yet (no line), until Caddy moves |
| `app_<id>` | ordinary, made by the installer, connection limit, time limits | `app_<id>_g<n>` | made by the docker app, shown once | `<DB_APPS_NET>` |

`julos_old` (today's database, renamed) stays for two weeks as the way back. Then it is dropped.

### 2.3 `pg_hba.conf`, line by line

The first matching line wins.

```
# TYPE  DATABASE                    USER                 ADDRESS               METHOD
local   all                         postgres                                   peer
host    postgres                    installer            <DOCKER_APP_IP>/32    scram-sha-256
host    docker                      docker               <DOCKER_APP_IP>/32    scram-sha-256
host    julos                       julos                <JULOS_DB_IP>/32      scram-sha-256
host    /^app_[a-z0-9_]+_g[0-9]+$   /^app_[a-z0-9_]+$    <DB_APPS_NET>         scram-sha-256
local   all                         all                                        reject
host    all                         all                  0.0.0.0/0             reject
host    all                         all                  ::/0                  reject
```

1. The first user only through the socket in its own container, and only as OS user `postgres`. No password exists for it.
2. The installer only to the database `postgres` (the docker app never opens another one; checked in its code), only from the docker app's fixed address on `db-admin`.
3. The docker app's own database, from the same address.
4. JulOS only to `julos`, only from its fixed address on `db-apps`.
5. App users only to app databases, only from `db-apps`. Which database each app may open is then decided by `revoke connect ... from public` (bootstrap and installer). Regular expressions in this file need PostgreSQL 16 or later; 18.6 has them.
6. to 8. Everything else is refused, before any password is asked.

There are no replication lines.

### 2.4 How the docker app reaches it

- The docker app is on `db-admin` only, with a fixed `<DOCKER_APP_IP>`, and connects to `shared-db:5432`.
- As `installer`, it uses the one line in `/data/shared-db.conf`:
  `Host=shared-db;Database=postgres;Username=installer;Password=<…>`
- For its own data, as `docker`, it uses `BASE_DB=Host=shared-db;Database=docker;Username=docker;Maximum Pool Size=10` and `BASE_DB_PASSWORD_FILE=/data/db-password`.
- It is not put on `db-apps`. That keeps its port away from app containers (see question Q6).

---

## 3. Steps in order

Conventions:
- "DB shell" means Dockhand's terminal into the container `db` of the stack JulOS. It must be a real terminal (TTY), because `\password` asks at the terminal.
- `gosu postgres` runs a command as the OS user `postgres`. It is in the image.
- `<DATE>` is today's date, for example `20261205`.

### Phase 0: Preparation (no downtime)

**0.1 Rehearsal on the dev machine (an agent may do this; nothing touches the server).**
- Start a throwaway `postgres:18.6` with `POSTGRES_USER=julos`, `POSTGRES_DB=julos`.
- Point a throwaway `ghcr.io/juloc/julos:0.37.0` at it, so the migrations build the schema. Sign up one user.
- Run phases 3 and 4 exactly as written below, including the `pg_hba.conf`, with test passwords.
- Then start JulOS with `Passfile=`.

Proves:
- (a) the bootstrap role can be renamed;
- (b) `pg_restore --role=julos` gives all objects to `julos`;
- (c) Npgsql reads `Passfile`;
- (d) the `pg_hba.conf` has no error (`select * from pg_hba_file_rules where error is not null;` is empty);
- (e) `peer` and the health check work.

What can go wrong: the rehearsal fails. Then stop and fix the plan. Nothing on the server has changed.

**0.2 Choose the subnets and addresses.**
- Pick `<DB_APPS_NET>`, `<DB_ADMIN_NET>`, `<JULOS_DB_IP>` (outside `db-apps`' `ip_range`) and `<DOCKER_APP_IP>`.
- Compare them with the home network and every fixed subnet in the stack repo.

**0.3 The owner makes four passwords** in his password manager: `installer`, `julos`, `docker`, `proxy`.
- Long and random, without `:` or `\` (`:` would break the pgpass line).

**0.4 The owner writes JulOS's password file while JulOS still runs.**
- In Dockhand, open the terminal of the container `julos`.
- Run `umask 077; cat > /data/pgpass`.
- Type `*:*:julos:julos:<julos password>`, press Enter, then Ctrl-D.
- Check with `ls -l /data/pgpass`: mode `-rw-------`, owner uid 1654.
- Nothing uses the file yet.
- Way back: `rm /data/pgpass`.

**0.5 Read today's state (DB shell, read-only).**

```
psql -U julos -d postgres -c "select oid, rolname, rolsuper from pg_roles order by 1;" \
  -c "show data_directory;" -c "show hba_file;" \
  -c "select pg_size_pretty(pg_database_size('julos'));"
df -h /var/lib/postgresql
```

- Expected: `julos` has OID 10 and is a superuser. There is no `postgres` role. There is free disk for at least three times the database's size.
- If a `postgres` role already exists, use another name for the first user (for example `pgowner`) everywhere below.

**0.6 Save the row counts for the later check (DB shell).**

```
psql -U julos -d julos -At -c "select table_name, (xpath('/row/c/text()', query_to_xml(format('select count(*) as c from public.%I', table_name), false, true, '')))[1]::text from information_schema.tables where table_schema='public' and table_type='BASE TABLE' order by 1;"
```

Copy the output into a note.

**0.7 Prepare the stack-repo change.** An agent prepares it on a branch, as a pull request; the owner merges it only in phase 5. The change:
- `JulOS/docker-compose.yml` as in 3.5;
- `JulOS/README.md` updated (it still names a fixed password and `guacd`);
- the new `docker-app/docker-compose.yml` as in 3.6.

### Phase 1: Backups (JulOS still running, no downtime)

**1.1 JulOS's own backup.** In the `julos` terminal run `dotnet JulOS.dll backup create`. Note the file name in `/backup`.

**1.2 A full logical copy of the server, with the server's own tools (DB shell).**

```
gosu postgres pg_dump -U julos -d julos -Fc -f /var/lib/postgresql/pre-shared-<DATE>.dump
gosu postgres pg_dumpall -U julos --roles-only -f /var/lib/postgresql/pre-shared-roles-<DATE>.sql
gosu postgres pg_restore -l /var/lib/postgresql/pre-shared-<DATE>.dump | head
```

Check: the list shows TABLE DATA lines and no error.

What can go wrong: the disk is full. Free space, or write to `/backup` instead.

**How to restore these backups:** see "The ways back" at the end of phase 7.

### Phase 2: Start of the window (JulOS's downtime starts)

**2.1** In Dockhand, stop the service `julos` only. Tell the family JulOS is down. The owner must reach Dockhand directly in a browser, not through a JulOS window.

**2.2 Cold copy of the whole volume (recommended; about 1 to 3 minutes for a small database).**
- Stop `db`.
- In Dockhand, run a one-off container:
  - image `postgres:18.6`;
  - command `sh -c "cp -a /from/. /to/"`;
  - volumes `julos_pgdata:/from:ro` and a new volume `julos_pgdata_pre_shared:/to`.
- Check with `du -s` on both sides: about the same size.
- Start `db` again.

This copy holds everything: roles, the old `pg_hba.conf`, the database.

Way back: nothing changed. If the copy fails, delete the new volume and try again.

### Phase 3: Roles and data (db running, JulOS stopped; in the DB shell)

**3.1 Make a short-lived helper superuser** (the socket still allows `trust`).

```
psql -U julos -d postgres -c "create role tmp_rename superuser login;"
```

**3.2 Rename the first user.**

```
psql -U tmp_rename -d postgres -c "alter role julos rename to postgres;"
```

- Check: `psql -U postgres -d postgres -c "select oid, rolname, rolsuper from pg_roles where oid = 10;"` shows `10 | postgres | t`.
- What can go wrong: the server refuses to rename the bootstrap role (the rehearsal says first). Then use the fallback in Q1.
- Way back: `psql -U tmp_rename -d postgres -c "alter role postgres rename to julos;"`

**3.3 Remove the helper.**

```
psql -U postgres -d postgres -c "drop role tmp_rename;"
```

**3.4 Move the old database aside.**

```
psql -U postgres -d postgres -c "alter database julos rename to julos_old;" -c "revoke all on database julos_old from public;"
```

- What can go wrong: "database is being accessed by other users". Some session is still connected. Find it with `select pid, usename, application_name from pg_stat_activity where datname='julos';`. Stop what holds it, normally a forgotten `julos` container.
- Way back: `alter database julos_old rename to julos;`

**3.5 Run bootstrap.sql.**
- Paste the file into the container:
  - `gosu postgres sh -c 'cat > /tmp/bootstrap.sql'`;
  - paste the file from docker-app commit `bf51d89`;
  - press Ctrl-D.
- Check the file before running it:
  - `sha256sum /tmp/bootstrap.sql` must be `5bed19e62bb979cec73c4d7e9810dd61496497fd8e16c1e81d960634500f1336`;
  - a different number usually means a changed line ending from the paste. Paste again.
- Run it as the first user:

```
gosu postgres psql -U postgres -d postgres -f /tmp/bootstrap.sql
```

- It asks four times, twice each: `installer`, `julos`, `docker`, `proxy`. **The owner types these himself** (from 0.3; `julos` must equal the pgpass line of 0.4).
- Do not paste the script straight into an open psql prompt. The pasted lines after `\password` would be read as the password.
- What can go wrong:
  - it stops at the first error, for example a role that already exists. Read the message.
  - A typo at a password prompt leaves everything made except the passwords. Do not run the script again. Run `gosu postgres psql -U postgres -d postgres` and `\password <name>` for the missing ones (SHARED-DATABASE.md).
- Check:

```
gosu postgres psql -U postgres -d postgres -c "\du" -c "\l"
```

  `installer`, `julos`, `docker`, `proxy` are there, none is a superuser. The databases `julos`, `docker`, `proxy` are owned by their users. `julos_old` is owned by `postgres`.
- Way back (before 3.6):

```
drop database julos; drop database docker; drop database proxy;
drop role julos; drop role docker; drop role proxy; drop role installer;
grant connect on database postgres to public; grant connect on database template1 to public;
alter database julos_old rename to julos;
alter role postgres rename to julos;   -- through a helper superuser as in 3.1 to 3.3
```

**3.6 Copy JulOS's data into the new database as `julos`** (a fresh dump, because JulOS is stopped now).

```
gosu postgres pg_dump -U postgres -d julos_old -Fc --no-owner --no-acl -f /tmp/julos-move.dump
gosu postgres pg_restore -U postgres -d julos --role=julos --no-owner --no-acl --exit-on-error --single-transaction /tmp/julos-move.dump
```

- What can go wrong: the restore stops. With `--single-transaction`, nothing is left half-done. Read the error, fix it, run it again. `julos_old` is untouched.
- Check 1, owners. Both must show 0:

```
gosu postgres psql -U postgres -d julos -At -c "select count(*) from pg_class where relnamespace='public'::regnamespace and pg_get_userbyid(relowner) <> 'julos';" -c "select count(*) from pg_proc where pronamespace='public'::regnamespace and pg_get_userbyid(proowner) <> 'julos';"
```

- Check 2, rows: run the query of 0.6 against `-d julos`. Every number must match the note.
- Check 3, sequences: `pg_dump` writes `setval`. List them all and compare with the tables' highest ids (an empty table's sequence shows `last_value` empty, which is right):
  `gosu postgres psql -U postgres -d julos -c "select sequencename, last_value from pg_sequences where schemaname='public' order by 1;"`
  For example `security_audit_id_seq` must be at least `select max(id) from security_audit;`. A test insert as `julos` (`set role julos; insert ... returning id;`) must give max + 1; delete the test row afterwards.
- Way back: `drop database julos;` then repeat 3.5's `create database julos owner julos; revoke all on database julos from public;`, or the full way back of 3.5.

**3.7 Remove the old superuser password.** It is in Git and survived the rename.

```
gosu postgres psql -U postgres -d postgres -c "alter role postgres password null;"
```

- Way back: `\password postgres` (the owner types).

### Phase 4: The sign-in file and the reload (DB shell)

**4.1 Keep the old file:** `gosu postgres cp -p <hba_file> <hba_file>.orig`. `<hba_file>` is the path from 0.5.

**4.2 Write the new file.**
- Run `gosu postgres sh -c 'cat > <hba_file>.new'`.
- Paste the 8 lines of 2.3 with the real addresses. Press Ctrl-D.
- Run `gosu postgres mv <hba_file>.new <hba_file>`.

**4.3 Check it before it takes effect.** This view reads the file on disk:

```
gosu postgres psql -U postgres -d postgres -c "select line_number, type, database, user_name, address, auth_method, error from pg_hba_file_rules;"
```

- Expected: 8 rules, the `error` column empty everywhere.
- If an error shows: fix the file, or `cp -p <hba_file>.orig <hba_file>`. Do not reload.

**4.4 Reload.**

```
gosu postgres psql -U postgres -d postgres -c "select pg_reload_conf();"
```

Then open a new session with `gosu postgres psql -U postgres -d postgres -c "select 1;"`. It works through `peer`.

What can go wrong:
- The reload logs an error and keeps the old rules. Check with `docker logs` in Dockhand.
- Or the socket refuses you. Then you forgot `gosu postgres`. If even that fails, open the DB shell as root and run:

```
cp -p <hba_file>.orig <hba_file>
kill -HUP 1
```

PID 1 in the container is the postgres server; SIGHUP is a reload.

**4.5 Expected side effect.** Until phase 5, the old health check (`pg_isready -U julos` over the socket) is refused and writes a log line every 5 s. `pg_isready` still reports the server as up, so the container stays healthy.

### Phase 5: Compose change of the JulOS stack (Dockhand deploy)

**5.1 What changes in `JulOS/docker-compose.yml`.** The shape:

```yaml
services:
  julos:
    environment:
      JULOS_DB: Host=shared-db;Database=julos;Username=julos;Passfile=/data/pgpass;Maximum Pool Size=20
    networks:
      default:
      dev:
      edge:
        aliases: [julos]
        ipv4_address: <JULOS_EDGE_IP>
      db-apps:
        ipv4_address: <JULOS_DB_IP>

  db:
    image: postgres:18.6
    restart: unless-stopped
    # POSTGRES_DB, POSTGRES_USER and POSTGRES_PASSWORD removed: they act only on an empty volume,
    # and an empty volume must fail loudly, not start a new server
    volumes:
      - pgdata:/var/lib/postgresql
    healthcheck:
      test: ["CMD", "gosu", "postgres", "pg_isready", "-U", "postgres", "-d", "postgres"]
      interval: 5s
      timeout: 3s
      retries: 20
    networks:
      db-apps:
        aliases: [shared-db]
      db-admin:
        aliases: [shared-db]

networks:
  # dev and edge unchanged
  db-apps:
    name: db-apps
    internal: true
    ipam:
      config:
        - subnet: <DB_APPS_NET>
          ip_range: <DB_APPS_AUTO_RANGE>     # excludes <JULOS_DB_IP>
  db-admin:
    name: db-admin
    internal: true
    ipam:
      config:
        - subnet: <DB_ADMIN_NET>
          ip_range: <DB_ADMIN_AUTO_RANGE>    # excludes <DOCKER_APP_IP>
```

**5.2 Deploy.** The owner merges the pull request. Dockhand's Git sync creates both networks and recreates `db` and `julos`. The restart of `db` takes seconds. The recreated container starts with an empty `/tmp` (the move dump and `bootstrap.sql` are gone, which is wanted); the `pre-shared-*` files in the volume stay.

**5.3 Checks.**
- `db` is healthy, and the log has no new "pg_hba.conf rejects" lines.
- `julos` is healthy. Sign in to JulOS. The desktop, the connections and a stored password work (decryption uses the unchanged `secret.key`).
- DB shell:

```
gosu postgres psql -U postgres -d postgres -c "select usename, datname, client_addr from pg_stat_activity where usename is not null;"
```

  Expected: `julos | julos | <JULOS_DB_IP>`.
- Negative test, no password needed. A one-off `postgres:18.6` container on `db-apps` runs `psql -h shared-db -U installer -d postgres` and `psql -h shared-db -U postgres -d postgres`. Both must say `pg_hba.conf rejects connection for host ...` (the rehearsal showed this wording; "no pg_hba.conf entry" appears only when no line matches, and line 8 matches everything). No password is needed, the refusal comes before the password is asked.
- `docker network inspect db-apps` shows `"Internal": true`. `docker port` on `db` shows nothing.
- In the `julos` terminal, `dotnet JulOS.dll backup create` writes a new dump. The backup works under the new user.

What can go wrong:
- **JulOS cannot sign in.** Reasons: pgpass wrong, Passfile not read, or wrong IP. The log says "password authentication failed" or "pg_hba.conf rejects connection".
  - Fix the file, the address or the hba line.
  - Short-term way back: put `Password=` directly in `JULOS_DB` through Dockhand's stack environment (not Git), never in the repo.
- **Networks overlap.** Dockhand reports "Pool overlaps". Pick other subnets (0.2) and deploy again.
- **Full way back of phase 5:** revert the commit and sync. `db` is back on `default`. JulOS then needs the old login, so this way back belongs with the full ways back at the end of phase 7.

**Downtime ends here.**

### Phase 6: The docker-app stack (only when a docker-app release exists)

**6.1 Prerequisites (owner).**
- His yes for a docker-app release (it has no tag yet).
- The image location `ghcr.io/<OWNER>/docker-app:<VERSION>` and the filter image.
- A read token for GHCR in Dockhand, as long as the packages are private.
- The host's docker group id `<DOCKER_GID>`.

**6.2 Make the data volume and its two files before the first start.**
- In Dockhand, create the volume `docker-app_data`.
- Run a one-off container:
  - the docker-app image;
  - entrypoint `bash`;
  - the image's user 10020;
  - volume `docker-app_data:/data`;
  - interactive.
- The owner types:
  - `umask 077; cat > /data/db-password`, then the `docker` password, Enter, Ctrl-D;
  - `cat > /data/shared-db.conf`, then `Host=shared-db;Database=postgres;Username=installer;Password=<installer password>`, Enter, Ctrl-D.
- Remove the one-off container.

**6.3 `docker-app/docker-compose.yml` in the stack repo.** The shape follows `deploy/server-compose.example.yml`, without its own `db`:

```yaml
name: docker-app
services:
  app:
    image: ghcr.io/<OWNER>/docker-app:<VERSION>
    restart: unless-stopped
    environment:
      BASE_DB: "Host=shared-db;Database=docker;Username=docker;Maximum Pool Size=10"
      BASE_DB_PASSWORD_FILE: /data/db-password
    volumes:
      - data:/data
      - filter_sock:/run/filter
    networks:
      db-admin:
        ipv4_address: <DOCKER_APP_IP>
      proxy:                     # for Caddy, as the other apps
    depends_on: [filter]
  filter:                        # unchanged from the example (network_mode: none, group_add: ["<DOCKER_GID>"], docker.sock)
networks:
  db-admin: { external: true }
  proxy: { external: true }
volumes:
  data: { name: docker-app_data, external: true }
  filter_sock:
```

**6.4 Checks.**
- The app is healthy. Its log shows the `docker` database's migrations ran.
- The page "Databases" shows the server, not "no shared server" or "cannot be read".
- Make the database `probe` on the page; the password is shown once. Then in the DB shell:

```
gosu postgres psql -U postgres -d postgres -c "\du app_probe" -c "\l app_probe_g1"
```

- Remove `probe` on the page. It is gone in `\l`.
- Negative test: a one-off `postgres:18.6` on `db-apps` cannot reach the installer (as in 5.3).

What can go wrong:
- **"unreachable":** wrong network or IP; compare `docker network inspect db-admin` with the hba line.
- **"the setting cannot be read":** a typo in the conf file; rewrite it as in 6.2.

Way back: stop and remove the stack. Then in the DB shell:

```
drop database docker; create database docker owner docker; revoke all on database docker from public;
```

The roles stay.

### Phase 7: Clean up and watch

- **After 1 day:** JulOS's 03:00 backup ran (About window). No "too many clients" in the logs.
- **After 14 days:** `drop database julos_old;`. Delete `/var/lib/postgresql/pre-shared-*` and `/tmp/*.dump` in the db container. They hold password hashes and all data. Delete the volume `julos_pgdata_pre_shared`.
- Delete the old `/backup` copies only by JulOS's normal retention.

### The ways back

**R1, the fast one (inside the window, after phase 3 or 4).**

```
cp -p <hba_file>.orig <hba_file>; select pg_reload_conf();
alter database julos rename to julos_new;
alter database julos_old rename to julos;
```

- Rename the first user back to `julos` through a helper superuser.
- `\password julos`, typed by the owner, back to the old value.
- Revert the Compose commit and sync.

**R2, from the `pg_dump` file of 1.2 (the server works, the database is lost).**
- Stop `julos`. Then:

```
create database julos owner julos;
pg_restore -U postgres -d julos --role=julos --no-owner --no-acl --exit-on-error --single-transaction /var/lib/postgresql/pre-shared-<DATE>.dump
```

- Before phase 3, use `-U julos` and leave out `--role`, `--no-owner` and `--no-acl`.
- Start `julos`.

**R3, the cold copy of 2.2 (everything back as it was).**
- Stop the stack.
- Run a one-off `postgres:18.6` with `julos_pgdata:/to` and `julos_pgdata_pre_shared:/from:ro`, command `sh -c "rm -rf /to/* && cp -a /from/. /to/"`.
- Revert the Compose commit and sync.

**R4, JulOS's own dump.**
- `docker compose run --rm -it julos backup restore /backup/<file> --force`, as in JulOS's BACKUP.md.
- Then the sequence fix (finding 3), as the owner of the tables:

```sql
do $$ declare r record; begin
  for r in select c.relname t, a.attname col, pg_get_serial_sequence(format('%I', c.relname), a.attname) s
           from pg_class c join pg_attribute a on a.attrelid = c.oid
           where c.relnamespace = 'public'::regnamespace and c.relkind = 'r' and a.attnum > 0 and not a.attisdropped
             and pg_get_serial_sequence(format('%I', c.relname), a.attname) is not null loop
    execute format('select setval(%L, coalesce((select max(%I) from %I), 0) + 1, false)', r.s, r.col, r.t);
  end loop; end $$;
```

---

## 4. What changes for JulOS, the downtime, and the owner's part

**JulOS's data:**
- The same rows, copied once into a new database `julos` owned by the ordinary `julos`. The old copy stays for 14 days as `julos_old`.
- `secret.key` and `julos_data` are not touched, so stored passwords and authenticators keep working.
- JulOS loses its superuser rights. Its migrations need none: no extensions; a plpgsql function and a trigger are fine for an owner.
- From then on JulOS connects with a password from `/data/pgpass`, at most 20 connections.

**Downtime:**
- JulOS: about 20 to 30 minutes (phase 2 to 5.3). That includes about 2 to 3 minutes of cold copy and about 1 minute of restarts. Without the cold copy, about 15 to 20 minutes.
- No other stack is affected. The docker app is new, so it has no downtime.
- During the window, JulOS's phone messages, agents and desktop are away. The agents reconnect by themselves.

**What the owner does himself:**
- Every password: makes them (0.3), types them at the four `\password` prompts (3.5), and writes the three files (0.4, 6.2). An agent never sees or types one.
- All clicks in Dockhand: stop, start, terminals, one-off containers, Git sync.
- Merges the stack-repo pull request.
- Gives his yes for a docker-app release, and the GHCR token in Dockhand.
- Decides the questions of section 5.

**What an agent may do:** the rehearsal on the dev machine (0.1), the stack-repo branch and pull request (0.7), and reading logs that the owner pastes.

---

## 5. Risks and open questions for the owner

| # | Point | Recommendation |
|---|---|---|
| Q1 | **The bootstrap role may not be renamable.** Not checked on a server, only in the rehearsal. | Do the rehearsal first. If it fails: leave the bootstrap role named `julos`, give JulOS a new ordinary role `julos_app` and adapt a copy of bootstrap.sql for this one server. That breaks the "core user is `julos`" naming, so it needs a line in DESIGN 5.4. |
| Q2 | **bootstrap.sql only fits a fresh server.** DESIGN 5.4 calls this existing-install move "work of track K". | Use this plan once, by hand. Ask the docker-app chief to add an "existing server" section to `SHARED-DATABASE.md` that points to it. |
| Q3 | **JulOS's restore likely does not reset sequences** (finding 3). | Open a JulOS issue: `setval` after restore plus a test that inserts after a restore. Until it is fixed, a JulOS restore needs the SQL of R4. |
| Q4 | **JulOS has no `JULOS_DB_PASSWORD_FILE`.** `Passfile=` is a driver feature, proven only by the rehearsal. | Use `Passfile` now. Later give JulOS the same `*_PASSWORD_FILE` setting the base has. |
| Q5 | **`pg_hba.conf` sits in the data volume, writable by the server's own user.** DESIGN 5.1 wants a root-owned, read-only file. | Do the switch this way: it can be checked before it takes effect, and reloaded. Later, move it into the Compose file (`configs:` with `content:`, mounted read-only, `-c hba_file=…`), once Dockhand's Compose version is known to support it. A change then means a few seconds of restart instead of a reload. |
| Q6 | **The docker app's own database `docker` is reached over `db-admin`.** DESIGN 5.1's table lets ordinary users in only from `db`. | Keep the docker app off `db-apps`. It is the most powerful app, and on `db-apps` every app container could reach its port. Change DESIGN 5.1 by one line. |
| Q7 | **Connection pools.** Npgsql's default is up to 100 per pool, the base has two pools, and the server allows 100 connections in total. The docker app's default app limit is 6 (DECISIONS 23), F8 speaks of about twelve. | Set `Maximum Pool Size` now (JulOS 20, docker 10). Before the first app goes on the shared server, F8 must land in the base. Settle 6 or 12 with the base chief. |
| Q8 | **JulOS joins `db-apps`,** so later apps can reach JulOS's port 8080 there. | Accept it: JulOS asks for a sign-in, and port 8104 is published on the host anyway. Keep its fixed address, so only it can be `julos`. Per-app networks later (DESIGN A2). |
| Q9 | **Dockhand's terminal must give a TTY** for `\password`, and one-off containers must be possible. Not checked. | Try a harmless `psql` and `\password` in the rehearsal's style on the dev machine's Dockhand first. If it lacks this, the owner uses ssh on the host once, himself. |
| Q10 | **The docker app is not releasable yet** (no tag, private packages; the filter needs the Docker socket and the host's docker group id). | Do phases 0 to 5 now, phase 6 only after its release with the owner's yes. The roles `installer` and `docker` can wait unused. |
| Q11 | **One server is one point of failure,** and JulOS's daily backup covers only `julos`, not `docker` or later apps. | Until the docker app's bundles exist (5.16), accept it: `docker` holds little. Add a memory limit for `db` after measuring it for a week. |
| Q12 | **The old superuser password stays in Git history.** | Rewriting history is not needed: step 3.7 removes that password from the server, and no network line lets the first user in. |
| Q13 | **The `proxy` role and database are made unused.** | Keep them. With no `pg_hba.conf` line, nobody can sign in as `proxy`. Add its line when Caddy moves. |
| Q14 | **`pg_hba.conf` regular expressions and `peer` were not tried** on this server's image. | They are covered by the rehearsal (0.1 d and e). Do not skip it. |

---

### Critical files for implementation

- `<stack repo>/JulOS/docker-compose.yml`
- `docker-app/deploy/shared-db/bootstrap.sql`
- `docker-app/docs/SHARED-DATABASE.md`
- `docker-app/deploy/server-compose.example.yml`
- `julos/src/JulOS.Backend/Data/DbDump.cs`