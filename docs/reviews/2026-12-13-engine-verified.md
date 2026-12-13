# Verified: engine review (13 Dec 2026)

Read-only check of `docs/reviews/2026-12-13-engine.md` against the `dev` working tree. Nothing was built, run or tested; every verdict comes from reading the code paths. Paths are relative to `src/DockerApp/` unless named otherwise.

Count: confirmed 9, refuted 0, unsure 0.

## ENGINE-1: CONFIRMED (high)

- `StackFiles.Scratch` (`Logic/Stacks/StackFiles.cs:51-59`) makes a new folder `stacks/<name>/scratch-<guid>` on every call. `AdoptDesk.CheckFileAsync` (`Integrations/AdoptDesk.cs:218-219`) runs `compose.ConfigAsync(name, scratch.Paths.Compose)` with no `--project-directory` (`ComposeCli.cs:30`), so Compose resolves `./data` against the scratch folder. `ComposeCheck.Run` (`Logic/Stacks/ComposeCheck.cs:279-289`) then asks for a `bind_mount` exception on that absolute scratch path. Nothing in the source check or in ImportFiles refuses or rewrites relative sources first.
- After the grant, `AdoptDesk.cs:105` calls `OneAsync`, which calls `CheckFileAsync` again with a new guid. The grant no longer matches, so `AdoptDesk.cs:109` returns `unsafe_compose`. The take-over can never succeed, and the useless grant rows stay saved (or are rolled back with the error, depending on the caller's transaction). Even if it passed, `files.Write` (`:120`) puts the file under `stacks/<name>/`, where `./data` is a different, empty folder.
- The same scratch pattern is used in `Workers/Deploy/DeployDesk.cs:152` and `DeployDesk.TakeOver.cs:64`, so a kept stack written with a relative bind would hit the same moving path on every deploy. Decision 101 (`docs/DECISIONS.md`) already names the cause ("Compose resolves relative paths against the folder it is given").
- Fix: in `AdoptDesk.FileAsync`/`CheckFileAsync`, refuse a relative bind source with a blocker `relative_bind` (a note telling the person to write the absolute path). The clean way is to parse the rendered config and treat any bind source under the scratch folder as relative. Also refuse it in `ComposeCheck.Run`, so the deploy path is covered. Tests in `tests/DockerApp.Tests/AdoptTests.cs`: a file with `./data:/data` gets `relative_bind` and no exception request, and the same in a deploy check.

## ENGINE-2: CONFIRMED (medium; it also skips a hard refusal)

- `EngineNames.Pattern()` is `^[A-Za-z0-9][A-Za-z0-9_.-]{0,127}\z` (`Logic/Machine/Protection.cs:90`), and `Text` returns null on a mismatch (`Integrations/Docker/EngineParse.cs:38`). So `container:<id>` becomes null at `EngineParse.cs:211`, and the `container:`/`service:` branch at `:212` is dead. `Logic/Adopt/Rebuild.cs:73` writes no `network_mode`. The details page also gets null (`EngineParse.cs:166`).
- It is worse than the review says: `ComposeCheck.cs:217` refuses `container:`/`service:` as a hard refusal (`network_mode_container`, hard). Because the parser drops the value, the rebuilt file passes the check, and a container that shared a VPN container's network is taken over onto the default network without any refusal.
- Fix: in `EngineParse.cs`, add a pattern of its own for `NetworkMode` (`^(host|none|bridge|default|container:[0-9a-f]{64}|container:[A-Za-z0-9][A-Za-z0-9_.-]{0,127}|[A-Za-z0-9][A-Za-z0-9_.-]{0,127})\z`) and use it at `:166` and `:211`. Keep `container:` in the rebuilt file, so `ComposeCheck` refuses it hard (or add an adopt blocker `network_mode_container`). Test: a parse test with `HostConfig.NetworkMode = "container:<64 hex>"` gives a rebuilt file that the check refuses with `network_mode_container`.

## ENGINE-3: CONFIRMED (medium)

- `Integrations/Docker/HealthProbe.cs:25` calls `tls.AuthenticateAsClientAsync(health.Host)` with no token, and nothing ties `limit` to the socket. A peer that accepts TCP and never answers the ClientHello keeps the await open with no end (async socket reads have no timeout). `DeployDesk.WatchAsync` (`Workers/Deploy/DeployDesk.cs:320`) awaits the probe before its `end` check (`:327`), so the guard hangs. Even `ApplicationStopping` does not end it, because `ct` is not passed in either. The doc comment (`:9`, "five seconds for every step") does not match the 15 s total at `:18`.
- Fix: `await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = health.Host }, limit.Token);` and `await using var tls = ...`. Make the comment say 15 s. Test: a TcpListener that accepts and never writes; `OkAsync` returns false within the limit (with a FakeTimeProvider or a short limit you can set).

## ENGINE-4: CONFIRMED (medium)

- `SendAsync` (`Integrations/Docker/DockerEngine.cs:93-98`) keeps the first `cap` bytes and stops. Docker sends the `tail` lines oldest first, so `found[^lines..]` (`:277`) takes the last lines of the part that was KEPT. Those are the oldest of the requested lines, and the newest are gone. `LogTail.Truncated` only reaches the page as a flag. No page or text says that the newest part is missing (grep for `.Cut`/`Truncated` on the log pages finds nothing).
- Fix: in `ReadLogsAsync`, when `raw.Cut`, ask again once with `tail = max(1, linesDecoded * cap / bytesRead * 0.9)`. Or, in a separate read path, keep reading and hold only the last `maxBytes` (a ring buffer), then decode from the first frame boundary. Show a "the log was shortened" notice. Test: a fake engine answer of N frames over the cap returns the last frames, not the first.

## ENGINE-5: CONFIRMED (low)

- `LogFeed.MergedAsync` (`Integrations/LogFeed.cs:66-69`) keeps only `Ok` answers. A `busy` from the shared limit (`DockerEngine.cs:261-263`: 20 reads per 10 s, shared, the cache only 3 s) is dropped the same way as gone/protected, and `LogsView` has no partial flag. Three reloads of 8 containers 4 s apart give 16 reads in the window, then 4 more allowed and 4 dropped.
- Fix: if any answer is `busy` (or any code other than not_found/protected), return `busy` for the whole view, or add `Partial` to `LogsView` and show a notice. Test in the LogFeed tests: a fake that answers `busy` for one of two names.

## ENGINE-6: CONFIRMED (low; a narrow race)

- `StorageDesk.RemoveImageAsync` (`Workers/Copies/StorageDesk.cs:103-104`) takes `image.Tags` from `machine.Current.Storage` (counted every 5 minutes). `DockerAccess.RemoveImageAsync` (`Integrations/Docker/DockerAccess.Images.cs:51-60`) checks for containers using image X only, then on `conflict` deletes every stale tag by name (`DockerEngine.cs:442-444`, force=0). If a pull outside `_write` (Compose pull in a deploy) has moved `app:latest` to Y, Y loses that tag. If it was Y's last tag and no container uses Y yet, Y is deleted. The cleanup path (`Workers/Cleanup/CleanupDesk.cs:66`) uses a fresh `/system/df`, so its window is smaller but still there.
- Fix: inside the `_write` lock, inspect `imageId` again and use only its current `RepoTags`. Test: a fake engine where the inspect returns fewer tags than the caller passed, and only those are removed.

## ENGINE-7: CONFIRMED (low)

- `VolumeCopies.RestoreAsync` (`Integrations/VolumeCopies.cs:94`) calls `CreateVolumeAsync(copy.Target, ct)` with no labels (the engine then sends an empty label set, `DockerEngine.cs:372`). `CopyRow` (`Data/Copies/CopyRecords.cs:7`) holds no stack or volume key, so the labels cannot be put back today. `VolumeUseAsync` shields by `volume.Value.Stack` (`Integrations/Docker/DockerAccess.Storage.cs:46`), which comes from the label, so the restored volume loses its stack shield.
- Fix: when the copy is made, read the volume's `com.docker.compose.project`/`com.docker.compose.volume` labels and store them in the copy row (a migration with two nullable columns). On restore, pass them to `CreateVolumeAsync`. Test: copy and restore a labelled volume; the fake engine sees the same labels on create.

## ENGINE-8: CONFIRMED (low)

- All seven patterns end with `$` (`Integrations/CatalogFile.cs:57-59`, `:136-140`). In .NET, `$` matches before a final `\n`. For the image, `:153` checks control characters only for `label`, not for `image`, so `"ghcr.io/x/app\n"` passes `ImagePattern`. The same goes for the fingerprint (`:105`, `:126`), the version, the app id, the service and the network names. The impact is small (a root-owned local file; a broken image line would most likely fail at `compose config`).
- Fix: replace `$` with `\z` in the seven patterns. Test: a catalog with `"image": "ghcr.io/x/app\n"` and one with a fingerprint ending in `\n` are both refused.

## ENGINE-9: CONFIRMED (low, dead code only)

- The only caller, `Integrations/Docker/DockerEngine.Exec.cs:70`, passes `[]`. The head is read one byte at a time up to `\r\n\r\n` (`:56-61`), so no byte past the head is ever read early. The branch at `ExecStream.cs:24-30` can never run, and no test builds an `ExecStream`.
- Fix: remove the `lead` parameter, its fields and the branch, and the sentence "Bytes that came behind the answer's head are read first" in the class comment. Existing terminal tests cover the change.
