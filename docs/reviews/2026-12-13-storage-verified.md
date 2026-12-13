# Verified: review 2026-12-13 storage

Read-only check of `docs/reviews/2026-12-13-storage.md` against the working tree on `dev`. Nothing was built, run or started. Paths are under `src/DockerApp/`.

Result: 12 confirmed, 0 refuted, 0 unsure. Two findings have the wrong line or a smaller scope than the review says (STORAGE-5 and STORAGE-7, see below).

## STORAGE-1: CONFIRMED (medium)
`Integrations/VolumeCopies.cs:59`. The backup command is `set -e; tar czf ...; sha256sum ... > ...`, with no `umask`. The helper is root with Docker's default umask 022, so the archive and the `.sha256` are written as root-owned 0644. No doc or stack file sets the mode of the backup folder. `PutFileAsync` writes 0600 on purpose; the backup does not.
Fix: in `BackupAsync`, start the shell line with `umask 077;`. Test: the unit test that checks the `HelperSpec` command contains `umask 077`. Then check by hand on a probe machine that a copy is 0600.

## STORAGE-2: CONFIRMED (low to medium; this is a design choice)
`Integrations/ActionRunner.cs:111` returns `busy` while any job runs. Copy, delete-with-copy and restore are runner jobs (`Service/Copies/CopyServices.cs:29`, `ActionRunner.RunStorageAsync`). The helper wait has the limit `HelperLimit = 6 h` (`DockerEngine.cs:345`). The only cancel is `ApplicationStopping`. Schedules wait ten minutes for a busy runner and then fail (decision 91). Decision 70 accepts "one at a time" but does not cover jobs that run for hours.
Fix: the owner decides. One way: a cancel for copy jobs on the job page that cancels a per-job token, and `RunHelperAsync` then force-removes the helper (its `finally` already does). The other way: run a plain copy (`volume/copy`) outside the single slot. Test: a runner test that cancels a copy job and gets back a free slot.

## STORAGE-3: CONFIRMED (medium)
`Integrations/VolumeCopies.cs:91`: `CreateVolumeAsync(copy.Target, ct)` passes no labels. `CopyRow` has no stack or labels. A volume's stack comes only from `com.docker.compose.project` (`EngineParse.cs:367`, `DockerAccess.cs:40`), so a protected stack's restored volume loses its protection through the stack (`Protection.Covers(..., stack)`). Compose then warns that the volume was "not created by Docker Compose".
Fix: save the project and volume key with the copy (a new migration with two nullable columns), and pass them as labels in `RestoreAsync`, the same way `PutFileAsync` does (line 108). Test: restore a copy of a volume labelled `shop`/`data`, and check that the new volume has both labels.

## STORAGE-4: CONFIRMED (low)
`Integrations/VolumeCopies.cs:93` runs `sha256sum -c "$0.sha256"`, and that side file names both the hash and the file. `CopyRow.Sha256` is written (`CopyStore.cs:28`) and never read; a grep finds no reader. A person who can write to the backup folder can swap both files. The archive is then unpacked as root.
Fix: pass `copy.Sha256` as `$1` and run `echo "$1  /backup/$0" | sha256sum -c -`. Refuse when `Sha256` is null. Test: a spec test for the restore command and the null case.

## STORAGE-5: CONFIRMED (low; the cited line is wrong)
`Logic/Cleanup/CleanupPlan.cs` has only 43 lines. The rule is at line 32: an image no container uses is offered, and nothing excludes `VolumeCopies.ImageRef` (a grep finds no other use of it). After each run the helper is removed, so busybox counts as unused. `DockerAccess.Storage.cs:80` pulls it again when it is missing, and that fails without internet or under Docker Hub's rate limit.
Fix: pass the helper image's id (or match its repo digest) as used in `CleanupPlan.Preview` and in the "unused" rule of the Images page. Test: `Preview` with a df image that carries the busybox digest offers nothing.

## STORAGE-6: CONFIRMED (low)
`Integrations/Docker/DockerEngine.cs:468-478`: `HostConfig` has `ReadonlyRootfs`, `NetworkMode none` and `no-new-privileges`, but no `CapDrop` or `CapAdd`. The helper therefore runs as root with Docker's default capabilities. A device node made with MKNOD stays unusable while the devices cgroup is in force, so the practical risk is small.
Fix: `CapDrop = ["ALL"]` and `CapAdd = ["CHOWN","DAC_OVERRIDE","FOWNER","FSETID"]`. `PutFileAsync`'s `chown` needs CHOWN. Test: a test of the create body. Then check on a probe machine that backup, restore and put still work.

## STORAGE-7: CONFIRMED (low; narrower than written)
`DockerAccess.Storage.cs:94-99`: the `finally` removes the helper with `CancellationToken.None`, so a normal stop or redeploy (`ApplicationStopping`) still cleans up. Only a hard kill (SIGKILL, or the stop grace running out, or a host crash) leaves `dockerapp-helper-*` behind. A second case: the row insert fails after a good backup (`Workers/Copies/StorageDesk.cs:72`, an exception from `InTxAsync`). The file then has no row, and `CopyExpiry` never removes it. A grep finds no sweep for either case.
Fix: a sweep at startup (for example in `CopyExpiry`'s first run). It removes `dockerapp-helper-*` containers that have ended, and `vol-*.tar.gz` files (with their `.sha256`) older than a day that have no row. Test: the sweep on a temporary folder with one file that has a row and one that has none.

## STORAGE-8: CONFIRMED (low)
`Data/Copies/CopyRecords.cs:10`: `Usable` means only `RemovedAt is null`. `StorageDesk.RestoreAsync` (line 135) checks only that. Decision 69 says that a restore refuses an expired copy. `RemoveExpiredAsync` (StorageDesk.cs:144) does not go through the runner, so it can delete the file while a restore runs.
Fix: in `RestoreAsync`, refuse `expired` when `row.ExpiresAt <= time.GetUtcNow()` (and in the service that offers restores). Optionally, skip a copy whose id is the `CopyId` of the running job. Test: with a fake clock, restoring a copy past `ExpiresAt` returns `expired`.

## STORAGE-9: CONFIRMED (low)
`Pages/Cleanup/CleanupPages.cs:46`: `.Set(Attr.AriaLabel, titleKey)` writes the raw key, while the visible text uses `new T(titleKey)`. The input sits inside its `<label>`, so the `aria-label` is not needed.
Fix: remove the `Set(Attr.AriaLabel, ...)`, or use the translated attribute helper. Test: a page render test that finds no `aria-label="cleanup.` in the HTML.

## STORAGE-10: CONFIRMED (low)
`Workers/Cleanup/CleanupDesk.cs:86`: the container step always ends with `containers.Count / containers.Count`. The image step (line 72) subtracts `skipped`, which is one counter for both groups. `Skippable` (line 42) does not include `busy`, and the access layer returns `busy` from `_write.WaitAsync(0)` (`DockerAccess.Images.cs:24`, `DockerAccess.Storage.cs:53`). One `busy` therefore stops the whole clean-up partway through.
Fix: keep a separate skip count for each group and use it in the done text. In the clean-up, retry once after a short delay when the answer is `busy`. Test: a CleanupDesk test with a fake access layer that answers `busy` once and `in_use` for one container.

## STORAGE-11: CONFIRMED (low)
`Logic/Databases/DatabaseAdmin.cs:38` and `RunAsync` at 269-277: the password is first a bind parameter of `select format(...)` and then a literal in the `create role` statement that is run. With `log_statement = ddl/all` it is logged. It is also logged by default when `create role` fails, because `log_min_error_statement = error` logs the failing statement, with its password. `docs/SHARED-DATABASE.md:32` says "kept nowhere".
Fix: build a SCRAM verifier. That is crypto, so per C-13 it must come from base or the owner, not from this repository. Until then, state the limit in SHARED-DATABASE.md, or set the password in a second step that cannot fail (`alter role ... password`) inside `set local log_statement = 'none'`. That needs superuser, so it is unsure whether it works here.

## STORAGE-12: CONFIRMED (low)
`Data/Images/ImageRecords.cs:20` has `Refusal`. `Service/Images/ImageServices.cs:61` always passes `null`, and a grep finds no reader in `Pages/Images`.
Fix: remove the field and its argument. The existing tests cover the rest.
