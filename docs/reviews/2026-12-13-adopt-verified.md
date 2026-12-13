# Verification: take-over (adopt) review of 2026-12-13

I checked every finding in `2026-12-13-adopt.md` against the working tree on `dev`. I only read the code. Nothing was built, run or started, so no timing and no Compose behaviour was measured.

Counts: confirmed 8 (ADOPT-1, 2, 3, 4, 5, 6, 10, 11), refuted 3 (ADOPT-7, 8, 9), unsure 0.

## ADOPT-1: CONFIRMED (high)

- `AdoptDesk.cs:92-109`: `TakeOverAsync` checks only `Seen` (skipped when `automatic`), `Blockers` and `Check`. It never looks at the `env_unreadable` note (set at `:203`) or at `NeedValues` (`:160`, `:176`). A rebuilt look always has `Env ""` (`:176`), with `NAME: ${NAME}` for every variable (`Rebuild.cs:38`).
- `VersionServices.cs:131-140`: a not-kept stack is taken over by `TakeOverForEditAsync`, and then `DeployDesk.Edit.cs:78` takes `basisEnv` from v1 (which is `""`) and rolls out at `:91`. Nothing on that path checks for missing values. The edit page lets you edit a rebuilt stack that is not kept; it only shows a note (`EditPages.cs:154`, `edit.unkept_rebuilt`).
- The store path (`InstallDesk.TakeOver.cs:88-105,160`) is partly guarded: `env_missing` compares the catalog block against `look.Env`. But a v1 with empty values can still be the way back when the block itself needs no variable.
- Fix: in `AdoptDesk.TakeOverAsync`, right after the blocker check, add: `if (automatic && (look.Notes.Any(n => n.Code == "env_unreadable") || look.NeedValues.Count > 0)) return Error.Conflict("values_missing", ...)`. Add the code to the error texts. Test in `tests/DockerApp.Tests/AdoptTests.cs` (next to the `TakeOverForEditAsync` test at `:479`): a rebuilt project with env names, and a file project with an unreadable `.env`, are both refused with `values_missing` and leave no row.

## ADOPT-2: CONFIRMED (medium; high on a machine without import roots)

- `AdoptServices.cs:60-66` (the finding gave the right range): only `Reason: "unreadable"` is left out. Every other rebuilt reason (`no_roots` from `ImportFiles.cs:45`, `outside`, `too_large`, `not_a_file`, `missing`, `multiple_files`, `no_label`) is taken over with `Env ""` and no command where `command_differs` is set (`Rebuild.cs:106`, `AdoptDesk.cs:175`). The confirm page (`AdoptPages.cs:207-213`) shows only the grant words, not the notes or the missing names.
- Nothing breaks at the moment of the take-over. It breaks at the next redeploy (edit, restore, update), through the same path as ADOPT-1. Decision 81 lists only `unreadable`, so the code matches the decision, but it does not match the decision's own reason ("never taken over without its settings").
- Fix: in `ReadAdoptAll`, add `a.Source.Rebuilt || a.NeedValues.Count > 0 ? "needs_values"` before `blocked`. Also add the reason text and the sentence in decision 81. Test: a plan with a rebuilt `no_roots` project lists it under `Left` with `needs_values`.

## ADOPT-3: CONFIRMED (medium)

- `AdoptDesk.cs:218-222`: a found file is rendered from `StackFiles.Scratch` (`StackFiles.cs:51-59`, `<BASE_DATA>/stacks/<name>/scratch-<guid>/`). `ComposeCheck.cs:279-289` turns any bind source into a grantable `bind_mount` need. Nothing in `ComposeCheck`, `HostPath` or `AdoptDesk` detects a relative source (grep for relative or scratch finds nothing).
- So `./data` comes out as `.../scratch-<guid1>/data`. The re-look at `:105` gets a new guid, `Covers` (`ComposeCheck.cs:359-363`) does not match it, and the result is `unsafe_compose`. The one-click grants roll back with the transaction, but the per-finding allow button (`AdoptPages.cs:51`, `GrantException`) stores a useless grant that stays. Relative binds are common, so many real stacks cannot be taken over at all.
- Fix: in `AdoptDesk.CheckFileAsync` (and the deploy desk's check of a scratch render), refuse with a non-grantable code `relative_path` when a bind source of the rendered file lies under the scratch folder. Or render with `--project-directory` set to the real folder when the reach is `in_place`. Test: a found file with `./data:/data` gives the blocker `relative_path` and no grantable finding.

## ADOPT-4: CONFIRMED (medium; needs write access to a host stack folder)

- `ImportFiles.cs:47-55`: `RealPath` resolves the links by hand and checks the result (`:49`). Then `new FileInfo(real)` and `new FileStream(real, ...)` open the path by name again, and that open follows links. A host-side swap between the check and the open is a real time-of-check race. The read-only mount does not stop changes made from the host. Decision 140 (root with `DAC_OVERRIDE`) makes any file of the container readable. The text then reaches the adopt page (`AdoptOnePage`) and v1.
- Fix: after opening, read the link `/proc/self/fd/<handle>` of `stream.SafeFileHandle` and refuse with `outside` unless it lies under the real root. Do the same before trusting `info.Length`. Test: a unit test on a temp folder whose file is a link out of the root gives `outside`. The race itself can only be argued, not tested reliably.

## ADOPT-5: CONFIRMED (low; narrower than stated)

- `AdoptDesk.cs:94-104`: the grants come from the refusals of the fresh look, and `Seen` covers only file and `.env` (`AdoptRecords.cs:44-47`). So when one of the stack's own exceptions is revoked between page and post, and the old page offered the one-click button for some other refusal, the post grants the revoked one again without showing it. The same holds for the bulk page (`AdoptPages.cs:186`, always `WithExceptions: true`).
- Refuted part: "stacks taken over earlier in the loop change the context of later ones". `ComposeContext.For` (`ComposeCheck.cs:46-47`) uses only the protected list, the core names, the stack's own grants and own networks. Reserved ports are static (`:177`). Kept stacks do not enter the context.
- Fix: post the shown grant `Short` words in a hidden field (one per stack on `/adopt/all`). In `TakeOverAsync`, refuse with `changed` when the fresh set of needed grants differs. Test: grant, revoke, then post with the old list gives `changed`.

## ADOPT-6: CONFIRMED (low)

- The code is at `Rebuild.cs:61-64` (volumes) and `:79-82` (networks), not at 139-145 and 157-163. An own `app_data` and an external `data` both get the key `data`, and `??=` keeps the first definition, so both mounts point at one volume. Networks have the same flaw.
- Fix: when `volumes[key]` (or `networks[key]`) already holds a different `name`, use a distinct key such as `ext_<name>` and set the source to it. Test in `AdoptTests`: `Rebuild.Build` with both volumes yields two keys with the right names.

## ADOPT-7: REFUTED

- The regex gap is real: `EnvText.cs:9` does not match `${NAME:?…}`, `${NAME?…}` or `${NAME-x}`. But the harm described does not happen.
- `ComposeCli.cs:31` uses `--no-env-resolution`, which turns off only env files, not interpolation. The scratch folder holds an empty `.env` (`InstallDesk.TakeOver.cs:90`, `ConfigJsonAsync(app, rendered!, "", ct)`). So `compose config` fails on a required variable, and the plan ends in `compose_unreadable` before anything is stopped.
- In the adopt look, the same failure becomes the `compose_unreadable` blocker (`AdoptDesk.cs:221`). The result is no downtime, only a wrong code.
- Side note, not checked by running: the same reason means a catalog block that uses `${X:?}` can never be taken into the store, even when the settings exist, because the plan renders with an empty `.env`.

## ADOPT-8: REFUTED

- The fingerprint reaches the page only inside the decide form, which is drawn only for `docker.write` (`AdoptPages.cs:139-157`, the `_canWrite` condition). `/adopt/all` needs `docker.write`. `ReadAdoptable` and `ReadAdoptAll` are `[NoTool]`, and `ListAdoptable` carries no fingerprint. So a `docker.read` user never sees `Seen`.
- The hash also covers the whole `.env` text, not one value. That needs the exact bytes of every line, so it cannot be guessed offline unless the `.env` is a single trivial line.
- Hardening with an HMAC remains optional.

## ADOPT-9: REFUTED

- `GrantException` and `RemoveException` call `adopt.Forget(stack)` (`ExceptionServices.cs:41,61`), and `AdoptDesk.Forget` drops the kept look (`AdoptDesk.cs:69`). `OneAsync` also refreshes the kept entry each time the detail page is shown (`:62`). So the next list or bulk look recomputes with the new grants.
- The only gap: `Forget` runs before the transaction commits, so a list running at the same moment could cache the old look again for 20 s. That is negligible.

## ADOPT-10: CONFIRMED (low; duration not measured)

- `AdoptPages.cs:178-191`: after a full `ReadAdoptAll`, each item runs `AdoptStack`, which means `machine.RefreshAsync`, `OneAsync` and `docker compose config` (`AdoptDesk.cs:87-89,211-219`), all serialised by `_one`. The loop runs on the request token, so a cancel stops it half-way and no result list is shown. Each stack has its own transaction, so the stacks done so far stay taken over.
- Decision 81's line "an adopt is a few statements and a file write" understates this. The real duration was not measured.
- Fix: refresh the machine once before the loop (a flag on `TakeOverAsync`), or run it as a job with a result page. At least, fix the sentence in decision 81.

## ADOPT-11: CONFIRMED (low)

- `AdoptAllInput` (`AdoptRecords.cs:92`) and `AdoptAllDone` (`:98`) have no use in `src` or `tests` (checked with grep).
- Fix: remove both records. The build proves it.
