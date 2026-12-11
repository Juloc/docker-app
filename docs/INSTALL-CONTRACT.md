# The install contract (slice 5, decision 73)

Two doors, one job. JulOS's store calls the first; the docker app calls the second (Caddy's). A person can start every install on a page too.

## 1. The store calls the docker app (`/api/install/v1`)

The store is connected through the base's connect (CONTRACT-03) with the scope `install`: the owner opens `/settings/connected-apps` of the docker app, the store asks at `/connect`, the key it receives is sent as `Authorization: Bearer <key>`. There is no key store of this app's own. The door is guarded as every own door (SEC-07): the key, the scope, a 4 KiB body limit.

| Call | Body | Answer |
|---|---|---|
| `GET /apps` | none | `{ apps: [...], state, caddyConnected, databaseConfigured }`; each app of the local catalog with an `install` block: `id`, `label`, `version` the install would take, `installed`, `database`, `reach`, `protected`, `exceptionCount`, `blocked` (a fixed code or null) |
| `GET /proposal/{app}` | none | `{ host, label, domain, reach, protected }`: Caddy's proposal for the address plus the entry's defaults. Refusals: `not_found`, `caddy_not_connected` (no key set: never a guess), `caddy_unreachable`, `caddy_unauthorized`, `caddy_bad_answer`, `caddy_failed`, `catalog_unavailable` |
| `POST /installs` | `{ "app", "host"?, "reach"?: "home"\|"internet", "protected"?, "hubLink"?: {"hub", "code", "hubInner"?}, "replace"?: bool }` | `{ "id" }`; refusals with a code: `not_found`, `no_version`, `exists`, `not_installed`, `protected`, `invalid`, `invalid_link`, `no_backup_dir`, `install_busy`, `db_not_configured`, `catalog_unavailable` |
| `GET /installs/{id}` | none | the job's view: `id`, `kind`, `app`, `replace`, `steps[{key, state, detail}]`, `outcome` (null while running), `address`, `addressState`, `kept[]`, `warnings[]`, `question` (null, or `{key: "exceptions"\|"address", exceptions[{kind, value, target, readOnly, below, short}], host, label}`), `answerHref` (relative, `/installs/{id}/answer`, null when nothing is asked) |
| `POST /uninstalls` | `{ "app" }` | `{ "id" }`; read with `GET /installs/{id}` |

**The link to the hub (`hubLink`).** Example body: `{"app":"todo","host":"todo.example.com","hubLink":{"hub":"https://hub.example.com","code":"jos_inst_..."}}`. The link needs a `host` (the app's address; its origin is `https://<host>`, the one the hub made the code for). It is checked the way the base's `install.json` reader checks it (`hub`: a lowercase https origin without path, query or user, not the app's own origin; `code`: `jos_inst_` and 20 to 200 letters, digits, `_` or `-`); `hubInner` (optional): the address under which the app's container reaches the hub when the public one is out of reach (hairpin; decision 406 of the base): lowercase ASCII, an origin only, https to any host or plain http to this machine, a private address or a name without a dot (`http://hub:8080`), and neither `hub` nor the app's own origin; it is written into `install.json` as `hubInner` only when given and is used by the app only for its own server calls. A wrong one is `invalid_link` and nothing is made. After the check of the stack file and before the first start the step `link` writes `{"hub", "origin", "code"}` (and `"hubInner"` when given) as `install.json` (mode 0600, owner the entry's `data_user`) into the Compose volume the entry names with `data_volume` (default `data`, so `<app>_data`), which is the app's `BASE_DATA`; when the step has to make that volume, it also gives the volume's root to `data_user` (mode 0755), because Docker does not copy the image's folder and its owner into a volume that already holds a file (a volume that existed is left as it is); the base reads it at its first start and deletes it. The code is never in a log, a history line, an answer or a setting; if the install fails after the write, the file is taken out of the volume again (`kept` says `link` when that fails). A link needs a backup folder on the machine (`no_backup_dir` otherwise: the file goes through it) and is refused with `replace`.

**Questions.** A job that waits for a person (`question` set) shows what it waits for: for `exceptions` the names and what they allow (`short`, for example `port 8080`), for `address` the proposal. A person answers on `answerHref` of this app; the door never carries a yes, and a job nobody answers ends `not_confirmed` after half an hour.

**Reinstall (`replace: true`).** Only for an app whose stack exists and was installed from the catalog (`not_installed` otherwise; without `replace` an existing app is `exists`). The job (steps `catalog`, `stack`, `start`, `address`) saves the next version of the stack from the catalog's current entry with the settings of the version that runs, checks it and rolls it out (guarded when the stack has a health row); the database and every volume stay, the earlier versions stay in the history, and a failure deletes nothing (the new version stays saved, the outcome says why). Exceptions the entry names that are not granted yet wait for a person like on an install. The address is renewed with the same host when Caddy is connected.

Outcomes: `ok` (running, address live), `ok_no_address` (running; Caddy not connected or no address chosen), `ok_address_pending` (running; the certificate is not ready), `address_failed` (running; Caddy refused or did not answer), or a failure code (the app was taken back).
Through this door a catalog exception is never granted: an entry that lists exceptions waits for a person to say yes on the progress page `/installs/{id}/answer`. `host` left out means Caddy's proposal is used after a person confirms it; without a person the install goes on without an address when none is given.

## 2. The docker app calls Caddy (`/api/apps/v1`)

The key is the one of a Caddy connection of the kind "Installation" (made by the owner in Caddy under "Apps"). It is kept sealed in the table `connection_keys`, set on `/settings/caddy` (a fresh proof, AUTH-15), never shown again, never in a log. The base address is the setting `install.caddyUrl` (default `http://caddy-app:8080/api/apps/v1`).

| Call | Meaning |
|---|---|
| `GET /proposal/{appId}` | `{ host, label, domain }`: the name Caddy would give the app (the person may change the label) |
| `PUT /routes/{host}` | `{ upstream: "<app>-<service>-1:port", reach: "home"\|"internet", protected: bool }`; idempotent by host; answers `{ state, reason? }` |
| `GET /routes/{host}` | `state` is `asked`, `cert_pending`, `active`, `refused` (with a `reason` code) or `removing`; polled until `active` |
| `DELETE /routes/{host}` | drops the route (an uninstall); Caddy answers `202` (state `removing`, the apply follows); `200`, `204` and `404` (a host that is gone) are fine too |

Defaults of `reach` and `protected` come from the catalog entry (missing: `home`, `false`); `protected` is allowed for `internet` only. Failures are fixed codes: `caddy_not_connected`, `caddy_unreachable`, `caddy_unauthorized`, `caddy_rate_limited`, `caddy_bad_answer`, `caddy_failed`, `caddy_refused`.

## 3. The catalog entry

An app is installable when its catalog entry has an `install` block (see `catalog.example.json`): `label`, `image` (name without tag), `compose` (the file with `{{image}}` where the image goes), `service`, `port`, `database` (bool), `reach`, `protected`, `exceptions[]`, and optionally `data_volume` (the Compose volume key that holds the app's data folder, default `data`) and `data_user` (the user id the app runs as, default 10020). The image is run only as `name@<fingerprint>` of the newest version that is not vetoed and may run now. The rendered text puts `pull_policy: missing` after each `image: {{image}}` line (unless the entry sets a `pull_policy` itself), so an image that is already on the machine is not pulled again, which matters for a private one. A key the reader does not know refuses the whole catalog. With `database` true the job makes the user and database on the shared server and gives the app `DB_HOST`, `DB_PORT`, `DB_NAME`, `DB_USER`, `DB_PASSWORD`, `DB_CONNECTION` in its sealed settings.
