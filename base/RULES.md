# The rulebook of the app family

One line per rule; its number (`AUTH-03`) is cited by code and never reused. **MUST** is security with *Why* and *Test*, **GUIDE** the normal way, **withdrawn** a dropped rule.
Long texts: `docs/history/RULES-2.0.1-dev.46.md` (older: `RULES-2.0.1-dev.6.md`); how-to: `docs/GUIDE.md`.

## CODE: how an app is built

- **CODE-01 (GUIDE)** An app works without any other app or hub.
- **CODE-02 (GUIDE)** .NET and ASP.NET Core, own code by default.
- **CODE-03 (MUST)** Cryptography, password hashing, WebAuthn and TLS are never written by us: only .NET primitives and the CODE-02 libraries; Web Push and RFC 8188 are proven by the standards' vectors. *Why:* a mistake is invisible until exploited. *Test:* `WebPushTests.Encryption_matches_the_test_vector_of_RFC_8291` and 3 more (in the history)
- **CODE-04 (GUIDE)** An expected failure is a `Result` with a stable error code; exceptions are for bugs.
- **CODE-05 (GUIDE)** Time comes from a `TimeProvider`, never `DateTime.Now`.
- **CODE-06 (GUIDE)** No build step in the browser: no npm, bundler or framework, nothing loaded from another server.
- **CODE-07 (GUIDE)** The base reaches an app as a copy in `base/`; nothing is built twice: a missing shared part is built in the base, never copied into an app.
- **CODE-08 (GUIDE)** A builder adds only what the task names (no unasked menu entry, setting, page, dashboard, shortcut, animation or export); ideas go in the report.

## DATA: PostgreSQL

- **DATA-01 (MUST)** Plain SQL through the `Base.Data` helpers; values always travel as parameters, never inside the text; what belongs together is one transaction. *Why:* injection has no place to happen. *Test:* `MigratorTests.A_failing_script_leaves_nothing_behind` and 1 more (in the history)
- **DATA-02 (GUIDE)** The schema changes only through numbered scripts (`NNN_name.sql`), applied at start, each once in its own transaction.
- **DATA-03 (MUST)** A row of a person is read and changed only with its owner: every statement names the signed-in person's `user_id`. *Why:* guessing an id must never show another's data. *Test:* `StartAppPageTests.An_entry_of_another_person_is_404_for_a_read_and_for_every_write_and_stays_as_it_was`
- **DATA-04 (GUIDE)** The table of applied scripts is `schema_migrations`.
- **DATA-05 (GUIDE)** Every stored table has `created_at`, `updated_at`, `created_by`, `updated_by`; an id is never a secret: an access key (link, invitation, token) is its own random hashed `token` column. New tables follow it; old ones only where cheap.

## SVC: the backend

- **SVC-01 (GUIDE)** Three layers: Data (`Validator`), Logic (everything that writes), Service (the one door: one operation, naming area and permission).
- **SVC-02 (MUST)** A service names its danger: none (a read), routine (a write), dangerous or critical (a step-up implies critical). *Why:* "how careful" has one answer. *Test:* `ToolMarksTests.A_danger_follows_from_the_service_unless_it_declares_more` and 1 more (in the history)

## TOOL: services for the owner's AI

- **TOOL-01 (MUST)** A User or Admin service is a tool only with `[Tool]` (an allow-list), checked like a page. *Why:* nothing reaches the AI by accident. *Test:* `ToolTransientTests.A_transient_service_is_marked_in_the_list_and_in_its_result` and 3 more (in the history)
- **TOOL-02 (MUST)** A tool-door call runs as exactly one person: the account of the granted token, or the one the hub statement names. *Why:* an AI never gets more than its person. *Test:* `AccessTokenTests.A_new_token_is_shown_once_and_only_its_hash_is_stored` and 17 more (in the history)
- **TOOL-03 (MUST)** A tool-door write runs only when the hub says this person approved this call with these values, freed that tool, or said yes for this chat; a dangerous tool and one that goes out (`GoesOut`) run on that approval alone, never by a freed tool, a chat's yes or a card. *Why:* read text can steer a model. *Test:* `ToolGateTests.The_gate_decides_every_cell_of_its_table`, `ToolGoesOutTests.A_tool_that_goes_out_runs_only_on_the_approval_of_exactly_these_values` and 35 more (in the history)
- **TOOL-04 (MUST)** Never a tool: services of the areas Public, Door or System, with a step-up, of the accounts, marked secret, or of danger critical. *Why:* what opens the app is out of a model's reach. *Test:* `ToolMarksTests.A_never_tool_marked_Tool_stops_the_start` and 1 more (in the history)
- **TOOL-05 (MUST)** Every tool-door call writes one history line: the person, the way in, the client, the tool, the result code. *Why:* an AI's acts stay traceable. *Test:* `ToolDoorTests.The_61st_request_in_a_minute_is_refused_for_that_token_only_and_the_next_minute_is_free` and 10 more (in the history)
- **TOOL-06 (MUST)** An AI may change what the person's rights allow; every change is recorded, visible to the person and can be taken back. *Why:* an AI without a trace cannot be trusted. *Test:* `AiChangesTests.A_tool_delete_archives_the_row_and_nothing_is_lost_and_restore_puts_it_back_once_for_the_person_only` and 13 more (in the history)

## AUTH: accounts and sessions

- **AUTH-01 (MUST)** A password is stored only as an Argon2id hash (64 MiB, 3 passes, a salt each), at least 12 characters, never logged; an imported ASP.NET Identity hash (`aspnet-identity-v3$`) is replaced at the first sign-in. *Why:* a stolen table gives no passwords. *Test:* `AccountLogicTests.The_password_is_hashed_with_argon2id_and_a_salt` and 4 more (in the history)
- **AUTH-02 (MUST)** The session cookie is `HttpOnly`, `SameSite=Strict`, over HTTPS `Secure` with prefix `__Host-`; the desk-frame cookie `<app>_fsid` (`SameSite=None`, `Partitioned`) comes only from a one-time code (256 random bits, SHA-256 stored, 60 seconds) and is read only on same-origin or iframe requests. *Why:* no other site can read it. *Test:* `FramedSessionTests.Signing_out_clears_both_cookies_and_ends_the_session_of_the_frame` and 4 more (in the history)
- **AUTH-03 (MUST)** A session is a random 256-bit value in the cookie; PostgreSQL stores only its SHA-256. *Why:* a leak cannot sign in. *Test:* `SessionTests.Only_the_hash_of_the_token_is_stored`
- **AUTH-04 (MUST)** Nothing of a session lives in memory or depends on a key made at start. *Why:* a restart signs nobody out. *Test:* `PageGuardTests.A_restart_of_the_server_signs_nobody_out` and 4 more (in the history)
- **AUTH-05 (MUST)** Failed attempts count per account and per address and lock with a doubling wait (30 seconds up to 15 minutes); expensive checks are limited in number. *Why:* guessing must be slow. *Test:* `AccountLogicTests.Failed_attempts_lock_with_a_growing_wait` and 2 more (in the history)
- **AUTH-06 (MUST)** The second factor is the person's choice unless the app sets `BaseAppOptions.SecondFactor` to `Required` (default `Optional`); the code is a second step (a pending step of 256 random bits, HttpOnly). `Optional` lets a person without an authenticator in by password; `Required` lets nobody without one in and ends their sessions and tokens at start; a passkey needs neither; an administrator with only a password sees a notice to add a second factor. *Why:* a person without a phone at hand is never locked out, and an app that needs more says so. *Test:* `AccountServiceTests.Nothing_in_the_database_can_be_used_to_sign_in` and 29 more (in the history)
- **AUTH-07 (MUST)** Recovery codes are shown once, stored as hashes, each works once; a person without a password signs in with one, any other answer fails like a wrong sign-in and counts toward the lockout. *Why:* the way back is no way in. *Test:* `AccountServiceTests.A_recovery_code_signs_in_once` and 4 more (in the history)
- **AUTH-08 (MUST)** A failed sign-in never tells whether name, password or code was wrong; an unknown name takes as long as a known one. *Why:* answers must not help guessing. *Test:* `AccountServiceTests.Sign_in_needs_password_and_second_factor_and_fails_the_same_way_for_every_reason` and 2 more (in the history)
- **AUTH-09 (MUST)** A fresh installation has no account and no default password. *Why:* only somebody with server access may take it. *Test:* `AccountServiceTests.The_first_account_needs_the_setup_code_from_the_log` and 9 more (in the history)
- **AUTH-10 (MUST)** Changing the password or authenticator needs the current password, signs out other devices and forgets remembered ones (AUTH-18); the account's history records sign-ins, failures and changes, never a password, code or key. *Why:* a stolen session must not keep it. *Test:* `AccountServiceTests.A_new_authenticator_replaces_the_old_one_and_the_recovery_codes` and 3 more (in the history)
- **AUTH-11 (MUST)** An invitation is a link with 256 random bits (`/invite/<token>`), stored only as SHA-256, valid 24 hours and once; a new link replaces the old; a passkey registration is bound to it, and link, person, passkey and recovery codes are written in ONE step. *Why:* a leaked link is dead. *Test:* `PeopleTests.The_link_is_stored_only_as_a_hash_and_guessing_links_locks` and 14 more (in the history)
- **AUTH-12 (MUST)** The last active administrator can neither lose the role nor be blocked or deleted, even when two ask at once; nobody blocks or deletes themselves. *Why:* else nobody can administer. *Test:* `PeopleTests.Two_admins_stepping_down_at_the_same_moment_leave_one` and 6 more (in the history)
- **AUTH-13 (MUST)** Hub sign-in is the plain flow: authorization code with PKCE `S256`, cookie-bound random `state`, a `nonce`; only an ES256 signature from the hub's keys counts. A person of the hub is joined to an existing account only with a proof of that account in this browser and a hub sign-in finished there, by one press; never by name or mail. *Why:* a foreign token never becomes a session. *Test:* `HubPageTests.The_same_name_never_joins_and_no_address_names_an_account` and `PeoplePageTests.The_role_of_a_person_of_the_hub_is_not_changed_here_and_the_list_says_where_they_come_from` and 10 more (in the history)
- **AUTH-14 (MUST)** The hub's back-channel logout ends the sessions of its `sid` (and `sub`) only if the token has a valid signature, issuer, audience, lifetime, `iat` (at most five minutes old), the logout event, a `jti` and no `nonce`; each `jti` works once. *Why:* a forged token reaches nobody. *Test:* `HubPageTests.Signing_out_goes_on_to_the_sign_out_of_the_hub_for_its_people_only` and 2 more (in the history)
- **AUTH-15 (MUST)** A critical step (`ServiceInfo.StepUp`) runs only after "Really?" on the same page: the post carries `_confirms` and the form token, else the page asks and changes nothing; a token, hub statement or the JSON door never press. `WidenConnect` is one tap, never an AI tool. *Why:* a left-open or stolen session must not do the worst with one click. *Test:* `ToolMarksTests.A_never_tool_marked_Tool_stops_the_start` and 8 more (in the history)
- **AUTH-16 (MUST)** Every app has an emergency access: somebody WITH ACCESS TO THE SERVER can make a new local administrator when nobody can administer it. *Why:* it needs neither hub nor insider. *Test:* `EmergencyTests.Without_the_file_the_page_is_not_there_for_a_visit_and_for_a_post` and 6 more (in the history)
- **AUTH-17 (MUST)** A passkey (WebAuthn) signs in and confirms no step; a person without a password cannot remove the last passkey, and adds a password only within ten minutes after a passkey sign-in. *Why:* a passkey is phishing-resistant. *Test:* `PasskeyTests.Register_then_sign_in_without_a_user_name_gives_a_passkey_session` and 38 more (in the history)
- **AUTH-18 (MUST)** A device is remembered 30 days only on request: it skips only the code, never the password; only a hash is kept (secure cookie, sign-in pages only) and it ends when the password or authenticator changes. *Why:* the risk is a stolen device. *Test:* `DoorPageTests.Over_https_the_cookie_of_the_device_is_secure_and_limited_to_the_sign_in_pages` and 8 more (in the history)
- **AUTH-19 (MUST)** Sign-in through a standard OpenID Connect provider (`OIDC_AUTHORITY`, `OIDC_INTERNAL_URL`, `OIDC_CLIENT_ID`, `OIDC_CLIENT_SECRET`, `OIDC_NAME`, `OIDC_ROLE_CLAIM`, or `MATIDENTITY_*`; all empty means off) is the plain flow: PKCE `S256`, random single-use `state` and `nonce` (at most 10 minutes), never `offline_access`; the ID token counts only with a signature from the provider's keys (RS256 or ES256), its issuer, `aud` this client, `exp`, `iat` and the `nonce`; discovery addresses need the authority's origin. A person is found by (issuer, `sub`), NEVER by name or e-mail; a claimed role (`role`, `roles`, `groups`) counts only if the app knows it, else the least powerful, never admin; a provider's person is never deleted here. `POST /signout-backchannel` ends sessions only for a valid logout token (signature, issuer, audience, lifetime, `typ`, `iat` at most five minutes old, event, `sub` or `sid`, no `nonce`, a new `jti`); else 400. *Why:* a foreign token, forged logout or shared name never becomes a session. *Test:* `OidcSignInTests.An_unknown_key_id_reads_the_keys_once_more_and_not_again_inside_a_minute` and 14 more (in the history)

## SEC: the web side

- **SEC-01 (MUST)** Every answer carries the base's security headers: no sniffing, no referrer, no framing except by the connected hub and the https origins of `MAT_FRAME_ANCESTORS`; JSON-door answers are never cached except `/api/about`. *Why:* one page without them is the gap. *Test:* `HubPageTests.An_app_that_does_not_allow_it_is_never_framed_even_with_a_hub` and 5 more (in the history)
- **SEC-02 (MUST)** The content policy allows only what the app itself serves: no inline script or style, no event handler attributes, no other origin. *Why:* injected markup cannot run or phone home. *Test:* `VendorTests.Only_the_listed_pages_declare_the_style_nonce` and 25 more (in the history)
- **SEC-03 (MUST)** Every page and service names its permission (`[Page(route, permission)]`, `ServiceInfo(op, permission)`); an open one says `Public`. *Why:* nothing is public by forgetting. *Test:* `PageGuardTests.A_viewer_may_read_but_a_post_is_403_and_writes_nothing` and 11 more (in the history)
- **SEC-04 (MUST)** A change (not GET or HEAD) needs an `Origin` matching the host (and `Sec-Fetch-Site: same-origin` when sent) AND the session's form token or `X-Base: 1`. *Why:* another site cannot act for the person. *Test:* `PageGuardTests.A_post_without_the_token_or_with_a_wrong_one_or_with_another_sessions_token_is_refused` and 9 more (in the history)
- **SEC-05 (MUST)** Text from a person or server enters a page through the writer, which encodes it (`h.Text`, `h.T`), never as markup. *Why:* a name must never become code. *Test:* `RuleFileTests.Markup_is_parsed_in_one_place_only` and 1 more (in the history)
- **SEC-06 (MUST)** Nothing private in a repository or its history: no domains, real addresses (use documentation ranges), host names, keys, tokens, passwords, `.env` files or personal paths. *Why:* what was pushed stays. *Test:* `RuleFileTests.Nothing_private_is_in_the_repository`
- **SEC-07 (MUST)** An own door (`BaseAppOptions.Doors`) under `/api` answers 401 for every method without a passing check of its own and never falls back to the session. *Why:* session and device key never mix. *Test:* `DoorTests.A_door_answers_401_without_a_passing_check_for_every_method` and 27 more (in the history)
- **SEC-08 (MUST)** The service worker keeps only `/offline.html` and the files under `/a/<build id>/...` that page needs, never a page or an answer that needs a session. *Why:* nothing signed-in shows after sign-out. *Test:* `ContractPwaTests.The_page_without_a_network_is_static_in_both_languages_with_the_look_under_the_build_id` and 2 more (in the history)
- **SEC-09 (MUST)** Every connection to an address a person or hub names goes through `Base.Web.Net.Outbound` (`CheckAddress`), never an own check; `BlockOwn` also refuses the server itself and its networks. *Why:* typed addresses reach the private network. *Test:* `OutboundTests.Some_addresses_are_refused_by_every_set_of_rules` and 7 more (in the history)

## PAGE: pages

- **PAGE-01 (GUIDE)** Every page works without script: readable, links lead somewhere, forms can be sent; other script needs a reason in the app's `docs/DECISIONS.md`.
- **PAGE-02 (GUIDE)** `Load` fetches all data before the first byte; `Define` builds the frame and touches no data.

## PERF: speed by construction

- **PERF-01 (GUIDE)** A warm page answers within 30 ms on the server, a later part (`[Part]`) within 100 ms.
- **PERF-02 (GUIDE)** One read connection per request; the session, the shell and the gate facts are read once.
- **PERF-03 (GUIDE)** Files of the look are served from memory, compressed once, under `/a/<build id>/...`.
- **PERF-04 (GUIDE)** A page's HTML is at most 100 kB uncompressed unless its `[Budget]` says more; rows are streamed.

## OPS: running an app

- **OPS-01 (GUIDE)** One container plus one PostgreSQL, two volumes: `data` (app folder, key file) and `db`.
- **OPS-02 (GUIDE)** Compose is minimal: `image` or `build`, `restart`, `ports`, `environment`, `volumes`, `networks`, `depends_on` only; no variables, `.env` or init container.
- **OPS-03 (GUIDE)** Configuration is a setting in the app, stored in the database and checked by a server rule. The environment sets only `BASE_DB`, `BASE_DB_PASSWORD_FILE`, `BASE_DATA`, `BASE_SECRET_KEY`, `BASE_SETUP_CODE`, `BASE_OUTSIDE_STANDIN`, `BASE_PROXY_TRUSTED` (the name or address of the reverse proxy, comma-separated, beside the setting `proxy.trusted`) and the platform ones (CONTRACT-05).
- **OPS-04 (GUIDE)** `GET /api/health` answers without a session: app id, versions, time and status `ok`, `degraded` (200) or `down` (503).
- **OPS-05 (GUIDE)** SemVer in one place (base: `VERSION`; app: `Directory.Build.props`); every release has a `CHANGELOG.md` entry.
- **OPS-06 (MUST)** Workflows use actions pinned by commit hash and ask for the fewest permissions. *Why:* a moved tag must not change what builds our code. *Test:* `RuleFileTests.Actions_are_pinned_by_commit`
- **OPS-07 (GUIDE)** One LTS .NET line (today .NET 10), packages, actions and images kept current.

## CONTRACT: what an app says about itself

- **CONTRACT-01 (GUIDE)** Health is `{ok, db, app, version, base, status, contract, time, checks}` as OPS-04; `degraded` comes from named signals, never from calling another service.
- **CONTRACT-02 (GUIDE)** `GET /api/about` answers without a session with fixed fields only (contract, id, name, versions, icon, accent hue, start path, roles, `embed.hub`).
- **CONTRACT-03 (MUST)** An app that lets other apps connect (`BaseAppOptions.Connect`; without it `/connect` and `/api/connect/...` are not mapped) follows the connect protocol exactly. *Why:* a key never passes through a browser, address or log. *Test:* `ConnectTests.ExtraForAsync_is_used_before_the_other_hooks_and_a_failure_of_it_still_gives_the_key` and 130 more (in the history)
- **CONTRACT-04 (GUIDE)** Hub messages go through the base's outbox (`messages.QueueAsync`), never an own client.
- **CONTRACT-05 (MUST)** A platform app answers `/api/health`, `/api/state`, `/api/connections`, `/api/configure` and `POST /api/actions/{id}` only with `X-Api-Key` equal to `MAT_API_KEY` (at least 32 characters, constant-time compare; else 401; wrong keys limited to 30 a minute per address); `GET /api` holds no value or secret. Actions never run a Critical or StepUp service; `configure` changes only the app's own settings, never a `fixed` key, and shows secrets only as `isSet`. Optional: `MAT_FRAME_ANCESTORS`, `MATOS_NOTIFY_URL`, `MATOS_NOTIFY_TOKEN`, `MATAI_URL`, `MATAI_KEY`, `MATAI_MODEL`. *Why:* no key or secret may reach a log. *Test:* `PlatformEnvTests.Without_any_variable_the_answers_are_as_they_were` and 19 more (in the history)
- **CONTRACT-06 (GUIDE)** A hub-linked app sends its crashes, 5xx answers and worker exceptions to the hub (`BaseAppOptions.ErrorReports`, on by default) as scrubbed reports: type, fingerprint, at most 20 own frames `Namespace.Type.Method:line`, route template, status, versions; never the message, a value, header, cookie, person, path or query; grouped in memory, sent every 60 s (at most 50 groups, 3 tries), never written to disk; without a link, the right `report` or the switch, nothing is kept. *Why:* the message of an error is where personal data leaks.

## AI: the AI through the hub

- **AI-01 (GUIDE)** An app asks the AI only through `HubAi` (`ai.AskAsync`), via the hub or the system app `ai`.

## SHELL: the frame of an app

- **SHELL-01 (GUIDE)** Every app uses the base `Shell`: on a phone a head and ONE floating pill (fixed, round, frosted) that holds every place.
- **SHELL-02 (GUIDE)** A page shows finished and does not change by itself: nothing appears, goes, moves or arrives after the load; live regions and running media are the exceptions (decision 878).
- **SHELL-03 (GUIDE)** A page with `Workspace.Desktop` gets the `DeskFrame` instead of the SHELL-01 frame; a phone shows a launcher.
- **SHELL-04 (GUIDE)** A widget tile has a fixed size (1x1, 2x1, 2x2 cells; 172 px a cell on a desk, 160 on a phone).
- **SHELL-05 (GUIDE)** An app notifies only through `Notifier.SendAsync(person, NotificationDraft)`, stored in the person's own rows (`notifications`).

## FILE: files

- **FILE-01 (GUIDE)** Files lie under `BASE_DATA/files/<2 hex>/<2 hex>/<id>`, named by the random id alone.
- **FILE-02 (MUST)** The type of a file is what its first bytes say (png, jpeg, gif, webp, pdf, zip, UTF-8 text, else `application/octet-stream`), never SVG or HTML. *Why:* an uploader's type makes a stored page. *Test:* `FileTests.A_name_is_cleaned_to_a_plain_name_never_a_path` and 2 more (in the history)
- **FILE-03 (MUST)** A file is read by its owner only (`GET /files/<id>`, DATA-03); another person's file and a missing one are the same 404; answers carry nosniff and a sandbox. *Why:* files run with the app's cookies. *Test:* `FileTests.A_download_answers_a_range_and_has_the_hash_as_its_tag` and 4 more (in the history)
- **FILE-04 (MUST)** A file link (`FilesOptions.Share`) holds a 256-bit token shown ONCE and stored only as SHA-256, with an expiry (default 7 days, at most 90), made with "Really?"; a wrong token tells nothing. *Why:* in the clear a link is a public folder. *Test:* `FileTests.The_public_door_gives_the_one_file_of_the_link_to_anybody_as_a_download` and 6 more (in the history)
- **FILE-05 (GUIDE)** A deleted file is gone at once for every reader and link; the upkeep removes bytes a day later.
- **FILE-06 (GUIDE)** A stored picture gets a WebP thumbnail of at most 256 px (`<id>.thumb`, quality 80, no metadata).

## OCR: reading text from pictures and PDFs

- **OCR-01 (GUIDE)** The optional `Base.Ocr` reads text of a picture or PDF (`IOcr.ReadAsync`, or one page per call with `ReadPageAsync`); one render at a time, cancelled after 20 seconds.

## FORM: forms

- **FORM-01 (GUIDE)** Every control has a label (`FormControl`) above it; a placeholder is never the label.
- **FORM-02 (GUIDE)** The server checks every input (`Validator`) and answers with all wrong fields at once, each error in words at its field, values kept.

## LIST: lists

- **LIST-01 (GUIDE)** A long list goes on by itself as it is scrolled (`Pager`, script; without it a link with a cursor or page number), with "Page x of y" and a jump where the total is known; search and filter stay.
- **LIST-02 (GUIDE)** An empty list says what belongs here and offers the first step (`EmptyState`).

## DIALOG: dialogs

- **DIALOG-01 (GUIDE)** A dialog is a page of its own address first (`DialogCard`): centred up to 940 px on a wide screen, a sheet from below on a phone.

## COLOR: colours

- **COLOR-01 (GUIDE)** Colours come from the tokens of the base only.

## MOBILE: phones

- **MOBILE-01 (GUIDE)** Everything a finger presses is at least 44 px high and wide.
- **MOBILE-02 (GUIDE)** Phone first: nothing scrolls sideways; a narrow table turns into two-line rows.

## A11Y: accessibility

- **A11Y-02 (withdrawn)** The family has no rule of its own for accessibility. *Why:* the apps are for a small known circle.

## I18N: languages

- **I18N-01 (GUIDE)** Every text comes from `Texts` (`h.T("key")`, `Texts/de.txt`, `Texts/en.txt`) with the same keys and `{placeholders}` in both languages; German is the default.
- **I18N-02 (GUIDE)** A failure is a stable code plus an English message; a page shows the code in the person's language.

## KIT: the parts of the look

- **KIT-01 (GUIDE)** Icons come from the base's icon files (`Icon`: `icons.svg`, and `icons-16.svg` for 18 px and less), one motif per name; no icon font or pasted SVG.
- **KIT-02 (GUIDE)** Every part of the look has an entry in the catalogue `/base/catalog` (example and C# code).
- **KIT-03 (GUIDE)** Text buttons in an action row (`.form-actions`), a sheet foot and a split button start with an icon (Cancel a cross, Save a tick).
- **KIT-04 (GUIDE)** An app's icon on the desk, in the dock, the launcher, the window title, the store tiles and `AppLead` is the app's own 3D picture (decision 843, the owner, 21 Dec: "Ja, 3D-Icons überall"): an `img` of THIS server (`AppEntry.ImageHref`, else, for an entry without a known symbol, `AppEntry.IconHref`; a local path: no `//`, scheme, backslash or `..`) that is the tile itself, with no plate or border behind it; never a picture of another origin (SEC-02; a connected app's picture is only the host's re-encoded `IconImage`, a square WebP of at most 128 px, served with `nosniff`). An app without a picture keeps the themed kit symbol (`AppEntry.Symbol`) or the first letter. In dark mode a picture shows its built-in dark form.
- **KIT-05 (GUIDE)** A list entry's state (active, attention, blocked, hidden, waiting) is a `StateTag`: soft tag with icon, never colour alone.
- **KIT-06 (GUIDE)** Tags, chips, badges and pills keep a gap of at least 3 px to text and other parts (`h.Gap()`).
- **KIT-07 (MUST)** No selector of the kit is redefined in the same context (the count in `tests/Base.Tests/css-overrides.txt` only goes down: change the one rule at its place); an app's CSS sets only its tokens on `:root` (colours and logo); an app uses no free class beyond the layout helpers (`stack`, `cluster`, `line`, `between`, `end`, `center`, `grow`, `page`, `narrow`, `columns`, `section-title`); today's hits stand on `scripts/ui-allow.txt`, a list that only shrinks; a missing part or variant is built in base on its own branch (CODE-07). *Why:* overrides kept breaking pages (the owner's decision of 16 December). *Test:* `CssOverrideTests.The_kit_gains_no_redefined_selector_and_the_count_only_falls` and the `check.sh` steps "ui guard" (`tools/ui-guard.sh`, `scripts/test-ui-guard.sh`) and "test count" (`tools/test-count.sh`: fewer tests than the target branch fail)

## TEST: tests and checking

- **TEST-01 (GUIDE)** Tests cover what protects (sign-in, sessions, guard, migrations) and pure logic, never looks.
- **TEST-02 (GUIDE)** Work is checked by running it, phone width and wide, light and dark; say plainly what was not checked.
- **TEST-03 (GUIDE)** Before every push `tools/check.sh` (in an app `base/tools/check.sh`) runs build, file rules, budgets, tests, walkthrough; only build, tests, migration and guards block.
- **TEST-04 (GUIDE)** The walkthrough (`tools/walkthrough.sh`) opens every menu place at 375 px and wide and reports overflow, jumps, console errors and budgets.

## UI: the owner's rules for every screen

- **UI-01 (GUIDE)** One look: graphite, black and white; colour only for states (green, yellow, red).
- **UI-02 (GUIDE)** Dense like a desktop program on a computer, as today on a phone; both are checked.
- **UI-03 (GUIDE)** Airy but never empty: air between groups, not inside; no half-empty card; cards in one row have the same height.
- **UI-04 (GUIDE)** Spacing uses the steps 4, 8, 12, 16, 24 and 32 px only (or a token).
- **UI-05 (GUIDE)** One edge: heading, label, field, hint and rows share the left and right edge.
- **UI-06 (GUIDE)** Nothing sticks out of its box or the screen.
- **UI-07 (GUIDE)** No dividing lines; a zebra tint instead.
- **UI-08 (GUIDE)** A status tag is icon and word, all the same width, alike everywhere.
- **UI-09 (GUIDE)** A page has its title and at most three text sizes; monospace only for addresses and technical values.
- **UI-10 (GUIDE)** The menu is a text side menu on a computer, the pill on a phone.
- **UI-11 (GUIDE)** Sub-parts are tabs at the top, not menu entries.
- **UI-12 (GUIDE)** Settings and administration are each a list page of areas (phone) and, on a wide screen, swap the side menu to "‹ Back" and their areas, each with icon, name, one line and an arrow (decision 859); "Administration" and "Settings" stand at the foot of the side menu; the list page itself goes to its first area from 900 px.
- **UI-13 (GUIDE)** One way back at one fixed place (menu top, or top bar left on a phone).
- **UI-14 (GUIDE)** The foot of the side menu holds only Settings and the person (Account, Look, Sign out); the bell is top right.
- **UI-15 (GUIDE)** Settings areas: the app's own, System (people, connections, installation), Me (account, appearance, AI).
- **UI-16 (withdrawn)** *Why:* merged into UI-14.
- **UI-17 (GUIDE)** A table looks like a file explorer: rows 32-36 px, sortable, resizable columns, multi-select, right-click menu.
- **UI-18 (GUIDE)** Every important fact is a text column; never only a dot or an icon.
- **UI-19 (GUIDE)** Row actions are icons in fixed columns; a missing one leaves its place empty, so nothing shifts.
- **UI-20 (GUIDE)** One toolbar above a table: search, filters, selection and actions in one row.
- **UI-21 (GUIDE)** At most one level of indent; no boxes in boxes.
- **UI-22 (GUIDE)** A click on a row opens the item's own page: facts on top, actions in one row.
- **UI-23 (GUIDE)** On a phone an entry has two lines (name, key fact) and the rest in a panel.
- **UI-24 (withdrawn)** *Why:* merged into UI-03.
- **UI-25 (GUIDE)** Page actions stand in the bottom dock, a floating pill, on a wide screen (`BaseAppOptions.ActionsDock`, on by default; off: at the top of the page) and in the top bar on a phone (UI-30); the bottom pill of a phone holds only places.
- **UI-26 (GUIDE)** One save per area, in the top bar.
- **UI-27 (GUIDE)** Settings are one column of at most about 720 px.
- **UI-28 (GUIDE)** The page keeps room at the bottom as high as the pill.
- **UI-29 (GUIDE)** No chart without data: a short sentence instead.
- **UI-30 (GUIDE)** On a phone the top bar holds the title, at most ONE main action, "⋮" for the others, then the profile; chosen rows turn it into the selection bar (`new ActionBar(...)`), or, with `BaseAppOptions.ActionsDock`, in the bottom dock on a wide screen (from 900 px; the same dock becomes the selection bar; a phone keeps the top bar).
- **UI-31 (GUIDE)** Every item kind has a list page and ONE page that creates, edits and deletes it (UI-22): actions in one row from positive to negative with icons, Delete apart at the far end, areas as tabs, fields that do not fit the chosen type hidden; a small item (about five fields) is a dialog.

## DOC: the README

- **DOC-01 (GUIDE)** The README is the product page, not a work log.
- **DOC-02 (GUIDE)** README: name and one sentence; one large screenshot; **What it does** (three to seven benefits); phone, wide, light and dark screenshots.
- **DOC-03 (GUIDE)** Not in the README: work state, plans, decisions, folder structure, class names, agent rules, dates.
- **DOC-04 (GUIDE)** Screenshots show the real program with made-up data (SEC-06: `example.com`, documentation addresses, invented names).
- **DOC-05 (GUIDE)** Every release renews the README and is a GitHub Release.
- **DOC-06 (GUIDE)** Mishaps are written in `docs/LESSONS.md` (the base's copied into apps as `base/LESSONS.md`).
