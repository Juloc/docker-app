# Verification: store review of 13 Dec 2026

Source: `docs/reviews/2026-12-13-store.md`. Read-only check of the working tree of `dev` (HEAD 008e3a4; `scripts/catalog-build` as of 49357b7). Nothing was built, tested or run.

Result: confirmed 11, refuted 0, unsure 1 (STORE-12 is confirmed as behaviour, whether it is intended is open). STORE-6 is confirmed only in part: its second half (an API token) is refuted.

## STORE-1: CONFIRMED (high)

`InstallDesk.cs:388` sets `job.Host = job.Request.Host ?? row.Address`. `job.Reach` and `job.Protected` come only from the request (`New`, `:165`). `ReinstallPage.Post` (`InstallPages.cs:226`) sends `null, null, null` for them. `AddressStepAsync` (`:453-455`) then falls back to `entry.Reach` and `entry.Protected` (`InstallRules.cs:44,47`) and sends `PUT /routes/{host}`. Caddy's client says that PUT is "idempotent by host" (`CaddyClient` `:112`), so it replaces the route. Nothing in `stacks` stores reach or protection. Only `SetAddressAsync` runs (`:475`).
Fix: add `reach` and `protected` to the stack row (a migration plus `SetAddressAsync(host, reach, protected)` at `:475`). In `RunReinstallAsync`, use `job.Reach ??= row.Reach; job.Protected ??= row.Protected` before the address step. Test: an `InstallTests` case where the install uses `internet` and protected while the entry says `home` and not protected. After a reinstall, the fake Caddy must receive `internet` and `true`.

## STORE-2: CONFIRMED (medium)

`ForeignRules.StripValues` (`ForeignRules.cs:15-37`) is the only filter before `ai.AskAsync` (`ForeignServices.cs:38`).
- (a) A block-scalar continuation line such as `MIIEv...` has no `:`, so `Hide` (`:43`) returns it as it is.
- (b) The opening line `environment: [` has a non-empty rest. It is rewritten and `envIndent = -1` (`:32`), so the next lines go out unchanged.
- (c) `x-env: &env` with `DB_PASSWORD: x` is never under `environment:`, so it is not touched.

Fix: as the review proposes. Under `environment:`, every deeper line that is not `KEY:`/`- KEY=` becomes `<hidden>`, including block-scalar lines. An unclosed `[`/`{` opens a hidden block that runs until the indent drops back. Values in a mapping that carries an anchor `&` are hidden too. Tests: three `StripValues` cases in `InstallTests`, each asserting that the secret text is absent.

## STORE-3: CONFIRMED (medium)

I checked the current `check_block` (`scripts/catalog-build:86-106`). It checks the `images` map, part of `owns_networks` and the compose words. It does not check unknown keys, `label`, `service`, `port`, `reach`/`protected`, `exceptions`, `data_volume` or `data_user`. For `owns_networks` it also misses duplicates, `NetworkGrantable` and `DefaultExternal`. `ParseInstall` refuses all of these (`CatalogFile.cs:150-191`), and `Parse` turns one refused block into `CatalogData.Refused` for the whole file (`:98`). `catalog-publish.sh` only compares version sets before it swaps the file. It never runs the real parser.
Small correction: the "image with `@`" point does not hold. The main image must equal the source's `ghcr.io/...` (`:132`), and `image_ok` already refuses `@` in further images.
Fix: in the short term, mirror the missing `ParseInstall` rules in `check_block` and add selftest blocks for each (for example `protected: true` with `reach: home`, an unknown key, `port: 0`). A sturdier fix: `catalog-publish.sh` validates `new.json` with the app's own parser before the swap, for example through a `--check-catalog` entry of the app or a test helper.

## STORE-4: CONFIRMED (medium)

This is still true after 49357b7. `catalog-build:133-137` sets `bad = True; break` on the first refused tag, oldest first, and `:162-163` then skips the whole app. Tags never change, so one bad old tag stops every later version for good. The skip is per app now, not per run, but it is still permanent.
Fix: change `bad = True; break` to `continue`, so only that tag is skipped. `install` then stays the last good block, and the refused tag's version is never added. Selftest: a fake app whose `0.1.0` block is bad and whose `0.2.0` block is good. The result must contain `0.2.0` with the `0.2.0` block.

## STORE-5: CONFIRMED (medium)

The answer form starts at `"home"` with `guard` unticked (`InstallPages.cs:188-189`). `InstallQuestion` holds no reach or protection (`InstallRecords.cs:36`). The post always sends `Protected = guard == "1"`, which is never null, and the segmented field's value as the reach (`:165`). `Answer` overwrites both (`InstallDesk.cs:208`), so `IsProtected(asked ?? entry.Protected)` never reaches the entry's value. The question appears whenever a start has no host (`:272`). That covers every door start without `host`, where the store's own `reach`/`protected` are overwritten too.
Fix: add `Reach` and `Protected` to `InstallQuestion`, filled from `job.Reach ?? entry.Reach` and `job.Protected ?? entry.Protected` at `:272`, and start the form from them (`FormSegmented(..., q.Reach)`, `FormCheck(..., q.Protected)`). Test: a page or desk test where an entry has `internet` and protected and the answer gives only the host. The route must get `internet` and `true`.

## STORE-6: CONFIRMED in part (medium for the door; the token half REFUTED)

Door: `DoorUninstall` (`DoorServices.cs:73-85`) leads to `UninstallAsync` (`InstallDesk.cs:149-158`). That refuses only `deploy.Refuse`, system apps and `Kind == "core"`. A `foreign` row (a pasted program, or a stack adopted by hand) passes, so the store key can bring it down and delete its row. The reinstall's `Kind != "family"` guard (`:134`) has no counterpart here.
Token: refuted. `UninstallApp` has no `[ServiceEndpoint]` and is `[NoTool]`, so it can be reached only from `UninstallPage`, a browser session. A `Via.Browser` check would only be defence in depth.
Fix: in `DoorUninstall.Run`, or in `UninstallAsync` with a `fromDoor` flag, refuse `row.Kind != "family"` with `Conflict("protected")`. Leave the person's page free to remove a foreign stack. Optionally add `Via.Browser` to `UninstallApp`. Test: a door uninstall of a `foreign` row answers `protected` and starts no job.

## STORE-7: CONFIRMED (low)

On a reinstall, `job.Host = Request.Host ?? row.Address` (`:388`). A different host gets a new route, and `SetAddressAsync` overwrites the address (`:475`). Nothing deletes the old route, and the uninstall deletes only `row.Address` (`:540-542`). The contract says "renewed with the same host" (`INSTALL-CONTRACT.md:21`).
Fix: in `StartAsync`, when `Replace` is set and `Host` differs from `present.Address`, refuse with `Invalid("host_differs")`. Test: a door reinstall with another host is refused.

## STORE-8: CONFIRMED (low)

- `Net.install` calls `json.loads(body)` (`:78`) without a `try`. A `JSONDecodeError` is not `Refused`, so `main` (`:282`) ends with a traceback.
- When the block is a list, `block.get("image")` (`:132`) raises `AttributeError` before `check_block`'s `isinstance` check.
- An image mismatch raises `Refused` for the whole run (`:133`).

Nothing is written in any of these cases.
Fix: catch `ValueError` in `install` and return a marker. At `:132`, test `isinstance(block, dict)` first. Treat all three like a refused block (skip the tag, or the app). Selftest cases for each.

## STORE-9: CONFIRMED (low)

Reinstall: `entry.Exceptions.Where(x => !granted.Contains(x))` uses record equality (`InstallDesk.cs:365`). The take-over uses `ComposeCheck.Covers` (`TakeIntoStoreRules.cs:44`; `ComposeCheck.cs:354-363`, "below" covers subfolders, and a read-write grant covers a read-only use). A covering grant counts as missing, so the person is asked again and a duplicate row is added.
Fix: `!granted.Any(g => ComposeCheck.Covers(g, x))`. Test: a reinstall with a "below" grant of a parent folder asks nothing.

## STORE-10: CONFIRMED (low)

`InstallBodies.cs:36-37` shows "Reinstall" whenever `a.Installed && a.Version is not null`. `Installed` also counts live unkept projects (`InstallDesk.cs:81-82`) and system apps. `StartAsync` refuses both: `system_app`, and `not_installed`/`protected` (`:131-134`).
Fix: show the button only when `!a.System` and the stack row is `family`. That needs a flag in `CatalogApp`, because `Installed` alone cannot tell. For a live unkept project, link to the take-over. Check the 375 px and wide views after the change.

## STORE-11: CONFIRMED (low, with a more common trigger)

`AddressStepAsync` (`InstallDesk.cs:447-449`): when Caddy is connected, `Host` is null and there is no question, the step ends `address_failed`/`caddy_unreachable`. The review's two triggers hold. There is a more frequent one it missed. A reinstall of an app without an address sets `Host = null; Reach = "none"` (`:388-389`), but the `Host is null` branch runs before the `Reach == "none"` check (`:452`). So every reinstall of an app without an address, with Caddy connected, ends `address_failed`.
Fix: move the `job.Reach == "none"` check above the `Host is null` branch. When no question exists, end with `ok_no_address`, and keep the proposal's own warning code. Test: a reinstall of a row without an address, with Caddy connected, has the outcome `ok`/`ok_no_address`.

## STORE-12: UNSURE (behaviour confirmed, intent open)

The keep step grants `plan.Grant` (`InstallDesk.TakeOver.cs:156-157`). `FailTakeOverAsync` (`:241-275`) puts back only the own networks and the kind, in both branches. Grants stay after `failed_way_back` and after an early refusal. The comment at `:244` ("must not leave the stack with a right it does not have") argues for taking them back. Decision 117 is silent, and decision 80 does take grants back on a failed adopt. The grants are a person's explicit click, logged and removable, so this is low at most.
Fix, if the owner wants it: keep `grantedNow`'s ids in `TakeUndo` (`AddAsync` would have to return the id) and remove them, with a `stack.exception_remove` history line, in both branches. Test: a take-over that fails at `stack` leaves no new exception rows.
