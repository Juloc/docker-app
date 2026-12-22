# Restoring the whole machine from nothing

This page is for a person who has lost the machine and holds the **recovery key** (52 letters and digits in groups of four, made once on `/backup` and kept in a password manager). Everything else comes from a backup set on the NAS or the cloud copy. Why it works: every file of a set is encrypted with the machine's backup key; the set carries `key.wrapped`, that key wrapped by the recovery key; so the recovery key and one set are enough (decision 188).

What a set is: a folder `set-<UTC date>-<UTC time>-<daily|manual>` with `manifest.enc` (the list of files, written last: a set without it is incomplete, do not use it), `key.wrapped`, and one `NNN-<kind>-<stack>-<part>.enc` per file: the dump of each database (the shared server: the roles and one dump per database), the archive of each volume that is no database's data, and the stored stacks with every version.

## 0. Before you start

- A machine with Docker and the Compose plugin, with a few times the size of the set free.
- The recovery key. Nobody can open a set without it, not even the owner of the machine.
- The newest set that has a `manifest.enc`, copied to the new machine, for example to `/srv/restore/set`. If its checks below fail, take the set before it.
- The image of the docker app (any version at or after the one in the manifest; its name is in the stack `docker-app` of `NNN-stacks-stacks.json`, step 2).

## 1. Open the set

The recovery key goes in through standard input, never in a command line (a command line stays in the history and in the process list):

```
mkdir -p /srv/restore/plain
read -rs RK        # type or paste the recovery key, nothing is shown, then Enter
printf '%s\n' "$RK" | docker run --rm -i -v /srv/restore/set:/set:ro -v /srv/restore/plain:/out <docker-app image> backup-open /set /out
unset RK
```

It checks the key, decrypts every file, compares each SHA-256 with the manifest and prints the names of the plain files; exit code 3 means this recovery key does not open this set (a set made before a new recovery key was made needs the old one), 4 means a file is damaged or the set is incomplete. The plain files hold every secret of the machine: work in a folder only you can enter and delete it at the end (step 6).

You will find, with a number in front of each name: `db_globals-db-globals.sql` (the roles of the shared server), `db_shared-db-<database>.dump` (one per database of the shared server), `db_own-<stack>-<service>.dump` or `.sql` (a database that runs in a stack's own container), `volume-<stack>-<volume>.tar.gz`, and `stacks-stacks.json`.

## 2. Read the stacks

`stacks-stacks.json` holds every stack the docker app kept, with every version (`compose`, `env`, `note`) and the number of the one that ran (`currentVersion`). To write a stack's files (needs `jq`):

```
S=db; V=$(jq -r --arg s "$S" '.stacks[] | select(.name==$s) | .currentVersion' stacks-stacks.json)
mkdir -p /srv/stacks/$S
jq -r --arg s "$S" --argjson v "$V" '.stacks[] | select(.name==$s) | .versions[] | select(.version==$v) | .compose' stacks-stacks.json > /srv/stacks/$S/compose.yml
jq -r --arg s "$S" --argjson v "$V" '.stacks[] | select(.name==$s) | .versions[] | select(.version==$v) | .env'     stacks-stacks.json > /srv/stacks/$S/.env
chmod 600 /srv/stacks/$S/.env
```

The env is in clear: the file is as secret as the recovery key.

## 3. The shared database server first

1. Write the files of the stack `db` (step 2) and start it: `docker compose -p db -f /srv/stacks/db/compose.yml --env-file /srv/stacks/db/.env up -d`. It starts empty.
2. Put the roles back (the message that the role `postgres` exists is fine): `docker exec -i <db container> psql -U postgres -d postgres < NNN-db_globals-db-globals.sql`.
3. Put each database back, owners and all: `docker exec -i <db container> pg_restore -U postgres -d postgres --create < NNN-db_shared-db-<database>.dump`. For the database that is called `postgres` itself leave out `--create`.

The docker app keeps its own tables here too (stacks, versions, history), so after this its memory is back.

## 4. The docker app itself

1. Put its data volume back (it holds the key that opens every sealed value, so without it the stored env texts cannot be read): `docker volume create <volume>`, then `docker run --rm -v <volume>:/vol -v /srv/restore/plain:/in:ro busybox tar xzf /in/NNN-volume-docker-app-<volume>.tar.gz -C /vol`. The volume's name is in the file name.
2. Write its stack files (step 2, stack `docker-app`) and start it. Open it, sign in through the hub, and look at `/stacks`: the stacks are there from the restored tables.

## 5. Every other stack

For each stack, in this order:

1. Volumes: as in step 4.1, one `docker volume create` and one `tar xzf` for each `NNN-volume-<stack>-<volume>.tar.gz`.
2. A database in the stack's own container: write the files (step 2), start only that service (`docker compose ... up -d --no-deps <service>`), wait until it answers, then put the dump back: PostgreSQL `docker exec -i <container> pg_restore -U <user> -d template1 --create --clean --if-exists < NNN-db_own-<stack>-<service>.dump` (the user is the container's `POSTGRES_USER`, `postgres` when unset); MariaDB or MySQL `docker exec -i <container> sh -c 'exec mariadb -uroot' < NNN-db_own-<stack>-<service>.sql` (the program is `mysql` in a MySQL image; the root password is in the container's own environment).
3. Start the whole stack, from the docker app (its page of the stack) or with `docker compose up -d`.

Things to know about a set:

- A volume a database shares with other files is archived without the database's folder (the manifest names it under `without`): unpack it into the volume first, then start the database and put its dump back (step 5.2).

- The stack name `no-project` holds what had no Compose project: a database container made by hand (restore it like step 5.2, with the container you make yourself) and named volumes that no project owned (step 4.1).
- A volume marked `changed_while_read` in the manifest was in use while it was copied; its archive is complete up to the file that changed, so check that application's data after you put it back.
- The manifest lists what the set does NOT hold under `skipped` (a bind mount of a container, a database engine the app cannot dump). Those files are on the host or need their own backup; the page `/backup` shows the same list as "Nicht gesichert".

## 6. After it works

- Delete `/srv/restore/plain` and `/srv/restore/set` copies you do not need (`rm -r`; the plain files hold every secret).
- Open `/backup`, make a **new recovery key** and save it (the old one stays valid for the old sets only), and press "Jetzt sichern" once. Add the NAS and the cloud copy again as targets.
- A set on an SFTP target (the NAS) is the same folder of files as on a disk: copy the folder to the new machine (`sftp` or `scp -r`) and use it like a local set. The password of that target lives only in the app's sealed keys, so on a new machine you enter it again; the pinned host key is shown by `ssh-keygen -lf` on the server.

## The key beside the backup

A target whose key lies beside it has a folder `key` next to the sets with one file per install (`backup-<fingerprint>.key`). With it no recovery key is needed: copy that folder along and name it as the third argument, nothing is read from standard input then:

```
docker run --rm -v /srv/restore/set:/set:ro -v /srv/restore/key:/key:ro -v /srv/restore/plain:/out <docker-app image> backup-open /set /out /key
```

Whoever can read that folder can open everything. On the backup page each target's menu ("Encryption") switches it off again; the file is then removed.

## The folders of the machine (import roots)

Each folder the docker app is given (`DOCKER_IMPORT_ROOTS`) is one file `NNN-folders-<path>.tar.gz` in the plain output: the compose and environment files of the stacks kept there, the core stacks among them. Put it back before the stacks are started:

```
mkdir -p /opt/stacks && tar xzf /srv/restore/plain/NNN-folders-_opt_stacks.tar.gz -C /opt/stacks
```

(use the folder's own path; the manifest names it). Files are owned by root afterwards and keep their mode.

## If something does not fit

- `This recovery key does not open this set`: you have another key than the one that wrapped this set, or the set was made before any recovery key existed (it has no `key.wrapped` and cannot be opened on a machine that lost the backup key). Try the next older or newer set.
- `The fingerprint does not fit`: that file changed on the target; use another set. The weekly test restore on `/backup` is there to find this early (it wakes a sleeping NAS when the newest set is only there).
- A dump that will not restore into a server of an older major version: restore it into the major version named in its header (`pg_restore --list <dump>` shows it, the line "Dumped from database version").
- A stack that was stopped when the set was made is not in it (its volumes are listed under `skipped` in the manifest, reason `stack_stopped`): take its volumes from an older set or from the stack's own copies, or start it fresh.

## Restoring one app on the running machine

This is not the recovery of a lost machine (above: that needs the recovery key and a new machine). It puts one app, or every app that is not a core stack, back from a set while the machine runs (decision 203). On `/backup` each set has a "⋮": **Zurückspielen** (choose one app or the whole machine, then one question) and **Inhalt ansehen**. The AI has `read_backup_set` and `restore_from_backup` (Dangerous: the person approves each call).

What happens, for each app: (1) the set is opened with the machine's own key (the recovery key is not asked) and every file of the app is looked for; (2) today's state of the app is kept as a point (the way back, kept 7 days like every point); (3) the app's files are decrypted into a private folder (`.machine-tmp` of the backup folder, mode 0600, removed at the end) and checked: SHA-256 against the manifest, each dump restored in a throw-away helper, each archive listed; the live data is not touched; (4) the app is stopped and its volumes and databases are replaced from those files; (5) it is started and waited for until its containers are good. If 4 or 5 fails, the point is put back and the app started again. The done page offers **Zurück zum alten Stand** in the menu of the page's pill: it puts the point back (one app, or every app of that restore, the last one first).

What it does not do: it never touches the docker app, the shared database server, core or protected stacks (they are listed as "not put back here"), an app this machine does not keep or that does not run, and what had no Compose project. The roles of the shared server and the stored stacks are not restored (use the recovery above). A set that sits only on the NAS needs the NAS woken: a person's click does that by day; a tool call only between 03:00 and 05:00. A set made before decision 203 has no list of apps on the page; make a new backup, or use the tool, which opens the set itself. Remove the NAS as a target with "Entfernen" in its "⋮" (or `remove_nas_backup_target`): the row and the stored password go, the sets on the NAS stay.

## The NAS as a target (through the NAS app)

1. Connect the docker app to the NAS app once: `/settings/connect`, "Connect to another app", the address of the NAS app, rights `nas.backup`, `nas.wake`, `nas.status`. The NAS app needs a rule for the app `docker` (the nightly job: 03:00 to 05:00 in the NAS's time zone, once in 20 hours) and a way to wake the NAS.
2. Press "NAS als Ziel einrichten" on `/backup` (only shown when the connection exists), or call the tool `add_nas_backup_target`. It wakes the NAS, takes the SFTP target from the NAS app, pins the host key and keeps the password sealed. Press it again to renew the password and the pin on purpose (for example after the NAS's key changed).
3. Every night the backup wakes the NAS with a lease, writes the set, and releases the lease. The row shows "NAS" and the last code in words. If the NAS app's key for the NAS changed, the target fails with "host key changed" until you set the NAS up again; the backup never trusts a new key by itself.
