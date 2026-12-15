# State: hand-over (13 Dec 2026, night)

Version **0.2.1-dev.4** in `Directory.Build.props` (0.2.0 released and running on the server since 13 Dec). Base **2.0.1-dev.13**. The long old state page: `docs/history/STATE-until-2026-12-13.md`.

## Branches

- `dev` (origin): everything of 13 Dec, each part checked green on GitHub (full test run, `check-gh.sh`) before it went in:
  - the integration branch: root image with one right (decision 140), the review wave fixes (decisions 142, 145, 146, 148), core pause/update with one click (decision 149), CI `build.yml` from base's template.
  - `job-close-order`: a job shows its outcome only after its closing work (decision 141); install history word; terminal "ended" only when closed.
  - `stopgaps-base-2` and base 2.0.1-dev.7: KitParts on base's ListRow, ValuesBox, ResultBox, HeroCard, Bars, FilterChips; the row menu is base's (top layer, phone sheet, decision 539); confirm dialogs are base's `ConfirmDialog` with `TitleValues` (`NamedConfirm` gone; the refused-step card is `Components/RefusedDialog.cs`); `PageBudgetTests` from base's template (budgets reported, a failing page is red); `/updates/run` without a stack leads back to `/updates`.
  - the copies: archives with umask 077 (STORAGE-1), restore checks the row's fingerprint (STORAGE-4), copies keep the volume's Compose labels and give them back (STORAGE-3, ENGINE-7, decision 150, migration 014, additive).
  - small review leftovers: catalog patterns end with `\z` (ENGINE-8), merged log answers busy when a read was limited (ENGINE-5), import reads check the open handle (ADOPT-4), grants of `/`, `/var`, `/run`, `/var/run` refused (GUARD-5b), batch jobs ask the guard as a tool (EVENTS-3b; a core stack in a batch is now a `protected` job line instead of a question).
- 14 Dec: two store-install faults found on the server, fixed and in `dev` (both green on GitHub): a reinstall of an app without an address asks for one with Caddy's proposal instead of failing as `caddy_unreachable` (decision 151); `install.json` of the hub link goes into the folder where the app's `BASE_DATA` lies (decision 152: `base/` for School Notes, `app/` for Files and Pages, the volume root for the others; read from the image and the mount, the image is pulled before the link step). Both run on the server since 0.2.1-dev.2.
- Merged branches still on origin (can go): `integration-2026-12-13`, `job-close-order`, `stopgaps-base-2`, `review-*`, `leftovers-a`, `leftovers-copies`, `base-201-stopgaps`.

## Next steps

0. Look at the stacks list on the server in a browser (needs the owner's sign-in), then take over paperless and another stack (root reads their `.env`).
1. **Priority 1 (owner, 15 Dec: "everything by MCP", "Docker is always blocked and does one thing").**
   - A, unblock: one lock per stack instead of one for the machine, at most 3 jobs at once; `update_stack` takes the guard itself when the stack has a health check (no `use_guarded`/`use_plain`); no wait after a good guarded update, 10 min (not 60) after a way-back; 30 tool deploys an hour (not 10); a tool may update a stack that is not healthy; the `dump_taken` flag goes (nothing checked it); a tool updates JulOS, Caddy and other core stacks with the guard (down, forget and uninstall of them stay a person's).
   - B, tools: `install_app` (catalog, Caddy route as the store does), `reinstall_app`, `uninstall_app` (keeps volumes and database; deleting data stays the owner's click), `forget_stack`, `set_stack_address` (asks Caddy, retries a route), `publish_catalog`, `set_database_limit`.
   - C, hub link by tool: needs a JulOS call that gives the docker app a one-time link code; then `install_app` links like the store and `link_app` links a running app.
   - Stays for safety: secrets (settings, logs, database passwords) never reach a model; exceptions to the Compose rules stay the owner's; images need a fixed version; the docker app cannot replace itself while it runs.
1. A refused check of an install shows no reason: the job's step says only `unsafe_compose` and the history panel "Refused file". Keep the check's findings (service, rule, the line it names) in the step's detail and the history line, as the deploy page does (seen 14 Dec when Finanzen was refused for `db-apps`, decision 153).
1. Address step, from the Mail install (14 Dec): (1) "Try the address again" on a failed address step; (2) name the reason a name was refused (`name_unavailable`, a reserved label such as `mail`/`www`) on the install page, and in the form before the press; (3) take a hand-made route into the app's grant (Mail and Finanzen have hand routes; an uninstall would not remove them). A reinstall does not do (3): its question only offers Caddy's proposal, and Caddy refuses a name another holder has. Needs the Caddy app's side too.
1. Address after the fact (seen 14 Dec, Finanzen): the address step ended `caddy:name_unavailable` because an older hand-made route held the name; it was removed and the route made by hand, so the stack has no address of its own in the app. Later: (a) the address step offers to take over a route the person names; (b) a way to give an installed app its address afterwards (it would also let the app learn Finanzen's route).
1. Fixed 14 Dec: the GitHub-only install test failures were "too many connections for role installer" (the stand-in installer had the machine's limit of 5 for many test apps); the fixture now gives it 40. build.yml prints failing tests in full on a red run.
1. Small: the databases list foot reads "1 shownPostgreSQL 18.7" (no gap between the two texts, DatabasePages.cs:63).
1. Flaky test (14 Dec): `InstallTests.An_app_without_a_shared_database_is_refused_the_database_network_and_so_is_every_app_when_the_setting_is_empty` was red once on GitHub (two rigs in one test), green on the rerun.
1. Flaky test: `InstallTests.A_link_that_cannot_be_handed_over_...` fails now and then on GitHub (once "the install did not end", once a different outcome than `not_running`); 4 of 4 single runs and 3 of 3 class runs locally were green, no lock wait seen in `pg_stat_activity`. Next: get the actual outcome from a failing run's `tests.log` (upload it as an artifact) and fix the race; until then a red run of only this test is re-run.
2. Phone question page: on a dialog's own address (`/stacks/<name>/confirm/<verb>`) the phone bar shows the page title ("demo"), and base hides the card's title there (base decision 481), so "Take down demo?" is not seen. Needs base `PageBody.Title(key, values)` (the title with the thing named), then the confirm pages set it. Build it in base on a branch (C-14).
3. EVENTS-3b part two (optional): the history row of a batch job still names the person who started the batch (`who_kind`); say "tool" there too if wanted.
4. Leftovers still open (`docs/reviews/2026-12-13-LEFTOVERS.md`): EVENTS-4 (terminal watcher test), STORAGE-5/6/7, ADOPT-1 store view of `values_missing`, ADOPT-3/ENGINE-1 one `relative_bind` rule, GUARD-1 second render with the `.env`, the history texts of UPD.
5. Stopgaps that wait for base parts (each a base branch, C-14): difference view (`DiffBox`), explorer rows with a named id (`ExplorerParts`), dense two-line table and its parts (`DenseParts`), code editor (`CodeBox`), live terminal (`TerminalScreen`), a "working" button (`UpdatesPage.js`), the fold-open grid table with a part-filled sheet (`StacksList`, `app.css`), a check box with a hint in a dialog (`CopyPages`). No release while one is in the app.
6. Not looked at in a browser yet: the row menu sheet opened on a phone, the busy view of the merged logs, the copies pages after the label change.
7. Done 14 Dec: 0.2.1-dev.2 is deployed (see Running). The next pre-release bumps `Directory.Build.props` and `deploy/stack/docker-compose.yml` together and runs `scripts/check-stack.sh`.

## Owner questions open

- Grant "below a folder": read-only only (recommended), or the app sees those folders, or as is (GUARD-4).
- Looks decided 14 Dec (owner): MUI-4 red Forget button (built, dev.6), MUI-3 the same actions everywhere, MUI-6 grey with the reason (built, dev.7, decision 157). Still waiting for a picture: the "log shortened" notice (ENGINE-4). Base is removing the update banner: take the base bump when base tags it.
- STORAGE-2: copies cancelable, or run beside other jobs.

## Rules for this phase

- No release while any stopgap is in the app; dev pre-releases only when the server or another repo needs one.
- Full tests on GitHub (`bash <(git -C ~/projects/base show origin/dev:tools/check-gh.sh)`) before a branch goes into `dev`; locally only the build and the tests of what changes, through devq. `check-gh.sh` reuses an old run for the same commit: re-run with `gh run rerun <id>`.

## Running

- Server: **0.2.1-dev.11** since 15 Dec (way back `.bak-0.2.1-dev.10`); before that 0.2.1-dev.6 (To-Do forgotten and reinstalled from the store); before that 0.2.1-dev.4 (dev.5: Maximum Pool Size in DB_CONNECTION, decision 155; dev.6: Forget for a kept stack with no container, decision 156, MUI-4; dev.7: MUI-3/MUI-6 and base 2.0.1-dev.13; dev.8: change a role's connection limit, decision 158; dev.9: a deploy answers at once and runs as a job, an equal save saves nothing, decision 159; dev.10: summary and symbol in the install block for the store tiles, decision 160; dev.11: hub_scopes in the install block, decision 161; dev.12: a leftover is not installed and a person's install replaces it, decision 162; the store's connect job, decision 163; dev.13: the store's list names a stack's route as address, decision 166) (way back: `.bak-0.2.1-dev.3`, only the image tag); Finanzen 1.0.0 is installed from the store and runs (its address route was made by hand in Caddy). Since 0.2.1-dev.2 (root with DAC_OVERRIDE only, decision 140): healthy, Uid 0, CapBnd 0000000000000002, NoNewPrivs 1, no errors in the log; `group_add` removed from the stack file. Way back: `docker-compose.yml.bak-0.2.0`, after `chown -R 10020` of the data volume (a tgz of the volume is on the server). Not checked yet: the stacks list in a browser with a sign-in.
