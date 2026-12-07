# The install contract (slice 5, decision 73)

Two doors, one job. JulOS's store calls the first; the docker app calls the second (Caddy's). A person can start every install on a page too.

## 1. The store calls the docker app (`/api/install/v1`)

The store is connected through the base's connect (CONTRACT-03) with the scope `install`: the owner opens `/settings/connected-apps` of the docker app, the store asks at `/connect`, the key it receives is sent as `Authorization: Bearer <key>`. There is no key store of this app's own. The door is guarded as every own door (SEC-07): the key, the scope, a 4 KiB body limit.

| Call | Body | Answer |
|---|---|---|
| `GET /apps` | none | `{ apps: [...], state, caddyConnected, databaseConfigured }`; each app of the local catalog with an `install` block: `id`, `label`, `version` the install would take, `installed`, `database`, `reach`, `protected`, `exceptionCount`, `blocked` (a fixed code or null) |
| `POST /installs` | `{ "app", "host"?, "reach"?: "home"\|"internet", "protected"? }` | `{ "id" }`; refusals with a code: `not_found`, `no_version`, `exists`, `protected`, `invalid`, `install_busy`, `db_not_configured`, `catalog_unavailable` |
| `GET /installs/{id}` | none | the job's view: `id`, `kind`, `app`, `steps[{key, state, detail}]`, `outcome` (null while running), `address`, `addressState`, `kept[]`, `warnings[]`, `question` |
| `POST /uninstalls` | `{ "app" }` | `{ "id" }`; read with `GET /installs/{id}` |

Outcomes: `ok` (running, address live), `ok_no_address` (running; Caddy not connected or no address chosen), `ok_address_pending` (running; the certificate is not ready), `address_failed` (running; Caddy refused or did not answer), or a failure code (the app was taken back).
Through this door a catalog exception is never granted: an entry that lists exceptions waits for a person to say yes on the progress page `/installs/{id}/answer`. `host` left out means Caddy's proposal is used after a person confirms it; without a person the install goes on without an address when none is given.

## 2. The docker app calls Caddy (`/api/apps/v1`)

The key is the one of a Caddy connection of the kind "Installation" (made by the owner in Caddy under "Apps"). It is kept sealed in the table `connection_keys`, set on `/settings/caddy` (a fresh proof, AUTH-15), never shown again, never in a log. The base address is the setting `install.caddyUrl` (default `http://caddy-app:8080/api/apps/v1`).

| Call | Meaning |
|---|---|
| `GET /proposal/{appId}` | `{ host, label, domain }`: the name Caddy would give the app (the person may change the label) |
| `PUT /routes/{host}` | `{ upstream: "service:port", reach: "home"\|"internet", protected: bool }`; idempotent by host; answers `{ state, reason? }` |
| `GET /routes/{host}` | `state` is `asked`, `cert_pending`, `active`, `refused` (with a `reason` code) or `removing`; polled until `active` |
| `DELETE /routes/{host}` | drops the route (an uninstall); a host that is gone is fine |

Defaults of `reach` and `protected` come from the catalog entry (missing: `home`, `false`); `protected` is allowed for `internet` only. Failures are fixed codes: `caddy_not_connected`, `caddy_unreachable`, `caddy_unauthorized`, `caddy_rate_limited`, `caddy_bad_answer`, `caddy_failed`, `caddy_refused`.

## 3. The catalog entry

An app is installable when its catalog entry has an `install` block (see `catalog.example.json`): `label`, `image` (name without tag), `compose` (the file with `{{image}}` where the image goes), `service`, `port`, `database` (bool), `reach`, `protected`, `exceptions[]`. The image is run only as `name@<fingerprint>` of the newest version that is not vetoed and may run now. A key the reader does not know refuses the whole catalog. With `database` true the job makes the user and database on the shared server and gives the app `DB_HOST`, `DB_PORT`, `DB_NAME`, `DB_USER`, `DB_PASSWORD`, `DB_CONNECTION` in its sealed settings.
