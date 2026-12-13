# Verification of review 2026-12-13 DEPLOY

Read-only check of the working tree on `dev` against `docs/reviews/2026-12-13-deploy.md`. Nothing was built, run or tested. Paths are under `src/DockerApp/` unless named otherwise.

Count: confirmed 12, refuted 0, unsure 0 (DEPLOY-5 part c and part of DEPLOY-12 do not hold; see there).

## DEPLOY-1: CONFIRMED (high)

`RunAsync` refuses a plain run for a stack with a health row (`Workers/Deploy/DeployDesk.cs:195`, `use_guarded`). Every guarded or rollback run first needs `running.Rows.Count > 0 && All(GuardWatch.Fine)` (`:221`, `not_healthy`). `RollOutAsync` (`:119-121`) picks guarded for every stack with a health row, so edit, env change (`DeployDesk.Env.cs:53`) and restore (`DeployDesk.Edit.cs:107`) all end on `not_healthy` when a container crashes or restarts (`GuardWatch.Fine`, `Logic/Stacks/GuardWatch.cs:15`). The version is saved but never rolled out. The health row comes from a file outside the app (`Integrations/HealthFile.cs:19`), so there is no way out inside the app.
Fix: in `RunAsync`, when `mode != Plain`, `byClick` is true and the stack is not fine, roll out without the "healthy first" rule. Either skip the guard (plain run plus `Keep`, history `stack.update` with the note `unhealthy_before`) or let the guard run with no way back, because there is no good old state to return to. Test in `tests/DockerApp.Tests/DeployTests.cs`: a stack with a health row and a crashed container, then a person's `SaveAsync` rolls out and `current_version` moves. A tool call keeps `not_healthy`.

## DEPLOY-2: CONFIRMED (medium)

`StackCallAsync` (`Workers/Deploy/DeployDesk.Reach.cs:104-124`) takes `_one` but never looks at `_guard`. `RunAsync` (`DeployDesk.cs:201`), `UpdateUnkeptAsync` (`Reach.cs:217`) and `ForgetAsync` (`:297`) do look. After a down, `WatchAsync` (`DeployDesk.cs:313-332`) sees 0 rows: `IsGood` is false and `BrokenForGood` is false on an empty list. It waits until `FirstGood`, returns false, and `GuardAsync` (`:352-356`) writes the old files and runs `up`, so the stack comes back with `rolled_back`. A Pull in the same window writes the current (old) version's files at `Reach.cs:143`. This is harmless for the running version, because every deploy writes its files again. I rate it medium, not high: it needs a Down within the 7-minute window, and what comes back is the old version that was healthy.
Fix: in `StackCallAsync`, inside the `_one` block, add the same check as `Reach.cs:217`: refuse `deploy_busy` when `_guard` watches the same stack. A better fix for Down is to cancel the guard: mark the job `stopped` without a way back. Test: start a guarded update, call `DownAsync` for the same stack and expect `deploy_busy` (or the job state `stopped` and no `up` in `rig.Compose.Commands()`).

## DEPLOY-3: CONFIRMED (medium)

`DeployDesk.cs:236-243`: when `up` fails (`!up.Ok`), the code goes straight to `Failed(...)` before any job or guard exists, and nothing calls `WayBackUpAsync`. A partial `up` leaves mixed services, and `current_version` stays the old one. The files on disk are the target's (`:236`); every later call writes its files again, so that part is minor.
Fix: for `Mode.Guarded` (and `Rollback`), when `up` fails, write `current` back with `files.Write`, call `WayBackUpAsync(stack, back, target, current, ct)` and record `rolled_back` or `rollback_failed` on the history line. Test: `rig.Compose` fails `up` once for a guarded update. Expect a second `up` with the old file and the result `rolled_back`.

## DEPLOY-4: CONFIRMED (medium)

`LoadAsync` (`DeployDesk.cs:139`) uses `PreviousVersionAsync`, which is `max(version) where version < current` (`Logic/Stacks/StackStore.cs:65-66`). Saved versions that never ran (a guard that rolled back, a refused roll-out after `SaveAsync` at `DeployDesk.Edit.cs:84-92`) still count as versions, so `rollback_stack` can pick the very version the guard rejected.
Fix: choose the newest version below current that really ran. `Keep` already sets digests on the version that was left (`DeployDesk.cs:290`, `SetDigestsAsync`), so query `... and digests <> '{}'::jsonb`, or add a `ran_at` column set in `Keep`. Test in `StackTests.cs`/`DeployTests.cs`: v1 ran, v2 saved and never current, v3 current. Rollback targets v1.

## DEPLOY-5: CONFIRMED in parts a and b, part c does not hold (low)

a) `SaveAsync` compares the base only with `row.CurrentVersion` (`DeployDesk.Edit.cs:76-77`). While a guard watches v5, current is still v4. A second edit from v4 is saved as v6 (`:84-88`), its roll-out gets `deploy_busy` (`DeployDesk.cs:201`), and v6 stays saved without v5's change.
b) The base check (`Edit.cs:71-79`) and `AddVersionAsync` (`:84-88`) are separate transactions with a Compose run between them, so two parallel saves can both pass.
c) Does not hold as a lost update. `SaveEnvAsync` applies the one operation (add, set or remove one name) to the current version's env when it saves (`DeployDesk.Env.cs:25-53`). A missing or re-read base (`Pages/Versions/EnvPages.cs:115,149,178`) cannot drop someone else's change. At most the person overwrites a value they did not see. The line numbers in the review for `EnvPages.cs` are stale: the file has 184 lines.
Severity: low. It only hurts when a saved but not-run version is rolled out later.
Fix: in `SaveAsync`, compare the base with `max(version)` of the stack, not with `current`, and do it inside the transaction of `AddVersionAsync` with `select ... for update` on the `stacks` row (a check that fails there returns `stale_base`). Test: save v5 while a guard watches, then a save with base v4 returns `stale_base`.

## DEPLOY-6: CONFIRMED (medium)

`RunAsync` takes from the "deploy" bucket at `DeployDesk.cs:196`. That comes before the `_nextGuarded` check (`:197`), `_one` (`:198`), the `_guard` check (`:201`) and every refusal in `LoadAsync` and at `:215-229`. So refused calls use up the hourly budget. During a guard, a guarded update of the same stack takes from the bucket and then fails on `:197`, and one of another stack fails on `:201`. Clicks are not exempt in `RunAsync` or in `UpdateUnkeptAsync` (`Reach.cs:213`). Only `StackCallAsync` exempts persons (`Reach.cs:109`).
Fix: move the `TryTake` to just before the history line (`DeployDesk.cs:231`, after `HasNoRoom`) and do the same in `UpdateUnkeptAsync` (before `:233`). Use `if (!byClick && ...)` to keep the limit for tools only, if the owner wants persons exempt; that is a decision for him (C-03). Test: 10 tool calls refused with `deploy_busy` during a guard, then an 11th real update still starts.

## DEPLOY-7: CONFIRMED (medium)

`DockerAppHost.cs:105` defines the role `viewer` with only `docker.read`. `ReadStackVersion` and `ReadStackFile` are `docker.read` (`Service/Versions/VersionServices.cs:59,78`). The page `/stacks/{name}/versions/{n}` is `docker.read` (`Pages/Versions/VersionPages.cs:15`) and shows the whole file in a `CodeBox` (`:44`), with no masking. The form on the edit page masks secret-named values (`Pages/Versions/EditPages.cs:20,134`), but that page is `docker.write`.
Fix: make `ReadStackVersion`, `ReadStackFile` and `StackVersionPage` `docker.write`. Or, for callers without `docker.write`, replace the values of secret-named `environment` keys (`ComposeModel.IsSecretName`) with the mask before they return. Test: a viewer gets 403 on `/stacks/demo/versions/1`, or sees `••••` for a `POSTGRES_PASSWORD` line.

## DEPLOY-8: CONFIRMED (low)

`SaveStackVersion.Run` commits `TakeOverForEditAsync` (`Service/Versions/VersionServices.cs:136-139`, which also writes the files: `Integrations/AdoptDesk.cs:120`) before `desk.SaveAsync` (`:143`). `SaveAsync` can still refuse. One concrete path: a core stack that is not kept and has no health row. `PreviewAsync` calls `Refuse(stack, byClick)` with `guarded` defaulting to true, so it shows no refusal (`DeployDesk.Edit.cs:29,38`). `SaveAsync` then calls `Refuse(..., guarded: false)` and gets `use_guarded` (`:66-67`). The stack stays taken over.
Fix: before the take-over, run the same `desk.Refuse(stack, true, rollOut || HasHealthRow, kind)` and the text check. Or pass the transaction into `SaveAsync` so take-over and save commit together. Test: a core stack that is not kept and has no health row, save returns `use_guarded`, and `stacks.FindAsync` is still null.

## DEPLOY-9: CONFIRMED (low)

`Job.Log` is a plain `List<string>` (`DeployDesk.cs:41`). The guard task adds to it (`:346,352,355-357,364`) while `Status` enumerates it with `Take(20)` on a request thread (`:386`). An add during the enumeration throws `InvalidOperationException`. The window is tiny (at most about 3 adds per job).
Fix: `lock (state.Log)` around each `Add` and around the copy in `Status`, or make it an `ImmutableList<string>` swapped with `Interlocked`. No useful test; this is a code change only.

## DEPLOY-10: CONFIRMED (low)

`Pages/Versions/VersionBodies.cs:101` writes `"–"` alone when `c.Old` is empty, so `New` is never shown for a new service (`Differences` sets `Old` to `""` when the service does not run: `DeployDesk.cs:176`).
Fix: `c.Old.Length == 0 ? "– → " + c.New : c.Old + " → " + c.New`. Check it on the edit preview with a new service.

## DEPLOY-11: CONFIRMED (low)

`NewVersion.Check` only limits the note's length (`Data/Stacks/StackRecords.cs:48`). The note comes free from the form and from the tool (`VersionServices.cs:143`). `VersionBodies.Note`/`NoteText` (`:23,28-31,52-53`) read the prefixes `rollback:` and `env:` as the app's own notes.
Fix: in `SaveStackVersion.Run`, refuse a note that starts with `rollback:` or `env:` (`invalid`), or keep the app's notes in their own column. Test: `save_stack_version` with the note `rollback:2` returns `invalid`.

## DEPLOY-12: CONFIRMED in part (low)

The question pages are already the base's `ConfirmDialog` (`Pages/Versions/VersionPages.cs:89`, `EnvPages.cs:156,183`). What holds: the links that open them are not marked as dialogs. These are the restore button (`VersionPages.cs:50`), the menu item (`VersionBodies.cs:74`, `MenuItem.Link` without `dialog: true`) and the env remove links (`EnvPages.cs:37-40`). Other pages mark theirs (for example `NetworkPages.cs:158`, `SchedulePages.cs:89`). The titles are fixed keys that do not name the thing (decision 134; compare `NamedConfirm.Ask` in `NetworkPages.cs:223`). Making an empty `.env` still asks (`EnvPages.cs:27,183`), which goes against the spirit of decision 113.
Fix: set `Dialog = true` and `dialog: true` on those links, and use `NamedConfirm.Ask` with the stack name or variable name. Let the empty state's "make" button post straight to `/env/create`. Check it by eye at 375 px and wide, light and dark.
