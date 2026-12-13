# Verification 2026-12-13: the guard review

Read-only check of `docs/reviews/2026-12-13-guard.md` against the working tree (branch dev). Nothing was run, built or tested; the Docker and Compose behaviour named below is from their known behaviour, not seen on this machine.

Result: 7 confirmed, 1 refuted, 2 unsure.

## The deploy path, traced

- `DeployDesk.RunAsync` -> `RenderAsync` -> `CheckFileAsync` (`src/DockerApp/Workers/Deploy/DeployDesk.cs:149-164`): `files.Scratch(stack, compose, env)` writes `compose.yml` and `.env` into a scratch folder (`StackFiles.cs:51-59`), then `compose.ConfigAsync(stack, scratch.Paths.Compose)`, which is `config --format json --no-env-resolution` with **no** `--env-file` (`ComposeCli.cs:30-31`). `ComposeCheck.Run` reads that JSON.
- Then `files.Write(stack, target.Compose, target.Env)` and `PullAsync`/`UpAsync(..., paths.Env, ...)`, which add `--env-file <stack>/.env` (`DeployDesk.cs:236-242`, `ComposeCli.cs:90`). So `up` interpolates, the check never does.
- The in-place path (`DeployDesk.Reach.cs:258-267`, `ComposeCli.cs:66-75`) is the same: config with `--no-env-resolution`, `up` reads the project folder's `.env` by default.
- Nothing refuses `$` in the Compose text or in a path. `ComposeCheck.cs` has no `$` handling except `InlineSecrets` (line 380). Variables are used on purpose: install writes `${DB_CONNECTION}` (`InstallRules.cs:135`), adopt writes `NAME: ${NAME}` (`Rebuild.cs:38`), and a test says "a variable is how the .env file is used" (`ComposeCheckTests.cs:304`). The repository's "no variables" (OPS-02) is about the app's own Compose file, not the stacks it deploys. The old deployer searched the text for variables (`docs/DEPLOY-TOOLS.md:74`); the C# check does not.

## GUARD-1: a variable under a "below" grant escapes: CONFIRMED (high)

`ComposeCheck.cs:279-289`: `src` is the rendered text `/srv/app/${P}`; `HostPath.Normalise` (`HostPath.cs:22-42`) keeps `${P}` as a normal component, so `Covers` (`ComposeCheck.cs:362`) sees it inside `/srv/app`. The suffix test at 284 does not match. With `.env` `P=../../var/run/docker.sock`, `up` hands `/srv/app/../../var/run/docker.sock` to the daemon; the kernel resolves `..`, so the socket (root on the host) is mounted. `P=../..` mounts `/`. The same holds for `user` (GUARD-6) and any value the check compares as text.
Fix: in `ComposeCheck.Run`, refuse (hard) any `$` in a bind `source`, a device source, `user`, `network_mode`, `container_name`, and in network/volume `name`. Better: in `CheckFileAsync` render a second time with `--env-file` (without `--no-env-resolution`) and run the path, user and name rules on that render; keep the first render only for `env_file`. Test: `ComposeCheckTests` case with source `/srv/app/${P}` under a below grant of `/srv/app` must refuse; `ComposeCliTests` asserts the second config call carries `--env-file`.

## GUARD-2: a service name takes over another app's upstream on `proxy`: CONFIRMED (high)

No rule looks at service names (`ComposeCheck.cs:202-296`; `ReservedName` is used only for `container_name`, volumes, networks). `proxy` is in `DefaultExternal` (`ComposeCheck.cs:43`), and only explicit `aliases`/addresses are refused (257). Caddy's upstream is `<app>-<service>-1:<port>` (`InstallRules.cs:132`, used at `InstallDesk.cs:455`). Compose gives each service its service name as an alias on every network it joins, and Docker's DNS on a user network answers a name with every endpoint that has it, so a service named `school-notes-web-1` on `proxy` shares the name with the real container and gets part of its traffic. The app's own stack joins `proxy` too (`deploy/stack/docker-compose.yml`), so its name can be shadowed the same way.
Fix: in `ComposeCheck.Run`, for a service that joins an external network (or the implicit `proxy`), refuse (hard) a service name that is `ReservedName(...)` or does not start with `<ctx.Stack>-`; simplest is: on an external network the service name must start with the stack name. Test: a service `school-notes-web-1` on `proxy` in stack `x` is refused; `x-web` passes.

## GUARD-3: a non-external network with `name: proxy`: CONFIRMED (medium)

App side is clear: `externalNets` holds only networks with `external` (`ComposeCheck.cs:200`), so `aliases` on `networks: { proxy: { name: proxy } }` pass at 257; `proxy` is not reserved (325) and not external, so 326 does not fire. Compose side (not run): when a network of that name exists, Compose v2 reuses it and only warns when its project label differs (it errors only when the network label differs, which the key `proxy` avoids). So the stack joins the shared network with any alias, as in GUARD-2.
Fix: in `ComposeCheck.Run`, treat a network whose rendered `name` is in `external` (or reserved) as external for every rule, or refuse (hard) a non-external network whose name is in the external list. Test: the YAML of the finding is refused.

## GUARD-4: a link planted inside a "below" grant: CONFIRMED (medium)

`ComposeContext.For` passes `HostPath.Local` (`ComposeCheck.cs:47`), which asks the app container's own file system (`HostPath.cs:13-17`). The app mounts only `data`, the socket, `/opt/stacks` (ro) and `/backup` (`deploy/stack/docker-compose.yml`), so a link under e.g. `/srv/app` is invisible and not followed. A container with a read-write below grant can create `/data/root -> /`; the next version mounting `/srv/app/root` is covered (362), and the daemon follows the link. It needs a read-write grant held by the same stack, no further owner mistake.
Fix: `Covers` in `ComposeCheck.cs:362`: allow "below" only for read-only grants, or only for paths the app can resolve (refuse "below" use when the granted root is not visible to `HostPath.Local`). Test: a below rw grant no longer covers a sub-path unless the root is resolvable; a fake `link` that maps `/srv/app/root` to `/` refuses.

## GUARD-5: a folder holding the socket is a plain bind: CONFIRMED (medium)

`ComposeCheck.cs:284` tests only the suffix `docker.sock`; `/run`, `/var/run`, `/var` are `bind_mount`. `NewException.Check` (`ExceptionRecords.cs:45-47`) refuses only `/` as a grant, so `/run` or "/var and below" can be granted, and then `/var/run:/x` passes. It does need an owner grant, which the grant page does not warn about.
Fix: in `ComposeCheck.Run`, when the normalised source is an ancestor of `/var/run/docker.sock` or `/run/docker.sock`, send it to `docker_socket`; and refuse such paths in `NewException.Check` for `bind_mount`. Test: `/run:/x` with a `bind_mount /run` grant is refused as `docker_socket`.

## GUARD-6: `root_with_bind` is easy to get around: CONFIRMED (medium)

`ComposeCheck.cs:291` matches only the exact words `0` and `root`. `user: "00"` is uid 0 to Docker; `user: "${U}"` resolves at `up` only (see GUARD-1); a missing `user` runs as the image's user, usually root. Only `0:0` is tested (`ComposeCheckTests.cs:79`).
Fix: parse the part before `:` as an integer (`00` -> 0), refuse a `$` in `user` (or check the second render of GUARD-1), and treat a missing `user` with a bind as a refusal or a warning. Test: `00`, `${U}` and no user with a bind are all refused.

## GUARD-7: `oom_score_adj` from a variable: UNSURE

`ComposeCheck.cs:245` checks only a JSON number, unlike `pids_limit` at 246. Whether `config --no-env-resolution` renders `oom_score_adj: ${A}` as a string or fails to read the file (an integer field) was not verified; if it fails, the file is refused as `compose_unreadable`. Hardening either way: refuse any non-number, as at 246. Low.

## GUARD-8: the self stack accepts any path ending in `docker.sock`: CONFIRMED (low)

`ComposeCheck.cs:284-286`: in `docker-app` any source ending `docker.sock` sets `hasBind` without a grant. A host link named `x-docker.sock` pointing anywhere would be mounted. The self stack is a core stack (changed only by a click, guarded), so reach is small.
Fix: in the self stack accept only the exact normalised `/var/run/docker.sock` and `/run/docker.sock`; everything else goes to `docker_socket` with the grant. Test: `/srv/x/evil-docker.sock` in `docker-app` is refused.

## GUARD-9: a short-syntax volume with a variable source: UNSURE

`ComposeCheck.cs:276-278` skips `type: volume`. Whether Compose renders `${SRC}:/data` as a named volume and then fails on an undefined volume (likely) was not verified. The GUARD-1 fix (refuse `$` in any volume source, or check the resolved render) closes it either way.

## GUARD-10: services behind an inactive profile: REFUTED

Every deploy path checks the exact `.env` it deploys: `RenderAsync(stack, target)` uses `target.Env` (`DeployDesk.cs:167-171`), then `files.Write(stack, target.Compose, target.Env)` (236); an `.env` edit is a new version through `RollOutAsync` -> `RunAsync` (`DeployDesk.cs:119-121`). The scratch `.env` sits next to the scratch `compose.yml`, so Compose reads `COMPOSE_PROFILES` from it for `config` as `up` does with `--env-file`. No path changes `.env` and deploys without a new check, and `up` takes no `--profile`. Adding `--profile "*"` to the config call stays a cheap hardening.
