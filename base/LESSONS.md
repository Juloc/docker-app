# Lessons

What went wrong in the base or an app of the family, so it happens once (DOC-06). Read this before you start work. After a mishap,
write three lines in the app's `docs/LESSONS.md`: what happened, why, what prevents it now (a rule, a test, a check). A lesson that
matters for other apps also goes here, through the base chief chat. Nothing private: no names, hosts, paths or real data (SEC-06).
A lesson that keeps coming back becomes a rule.

## Releases and versions

- **An app got unreleased code from a sync** (0.4.5). `sync-base.sh` copied the working tree of the base, not a release. Now it takes the newest release tag; `--head` only on purpose. *Prevents it:* decision 90.
- **Two chats released the same repository and did not know of each other** (0.4.10). The chief learned of a release only from `git log`. *Prevents it:* a chat that releases a shared repository tells its chief chat; versions and state are looked up live, never remembered.
- **Versions came from memory and were months old** (0.4.11). Packages and actions were behind, and nobody noticed. *Prevents it:* OPS-07, `scripts/outdated.sh` before every release, Dependabot once a month.
- **An approval was passed on by another chat.** A yes that another chat reports is not the owner's yes. *Prevents it:* ask the owner in your own chat before a push or a release.

## Server

- **An app's own icon was never served** (0.4.0 to 0.4.5). The base mapped endpoints for `/icon.svg` and the PNGs, and routing picks an endpoint before the static files, so the app's file in `wwwroot` never won. *Prevents it:* the base maps no endpoint for a file the app has; a test with an app file.
- **One sign-in kept about 70 MB for minutes** (until 0.4.7). The 64 MiB of a password hash were collected, but the GC kept its regions. *Prevents it:* `Memory.GiveBack()` (an aggressive collection plus `malloc_trim`) after the hash; measure memory after a sign-in.
- **The health check cost more CPU than the idle app** (until 0.4.7). `dotnet App.dll health` every 30 s started a whole runtime (about 0.7 % of a core). *Prevents it:* the health check asks with bash over `/dev/tcp`; measure idle CPU with and without the check.
- **A cookie with `SameSite=Strict` does not work in a frame of another site.** *Prevents it:* the hub shows an app in its window only when both are the same site.

- **Plain http was allowed for a name, not for its address** (0.5.0, found by school-notes). A name without a dot counted as a service of the own stack, but it can resolve through the search domain to a public address. *Prevents it:* the connection checks the resolved address (http only to this machine or a private network, never metadata, wrapped IPv4 unwrapped first), with an end-to-end test that resolves names to chosen addresses.

## The look

- **A control ran out of the phone screen** (0.4.5). Four buttons in a dialog foot were wider than 375 px, and the arrow of a split button was cut off. *Prevents it:* look at every new control at 375 px before calling it done.
- **A hidden column moved the first column to the edge** (until 0.4.5). The padding rule asked for `:first-child`, which a hidden check-box column still is. *Prevents it:* look at a table with its optional parts on and off.
- **A catalogue demo showed `[object Object]` for months** (0.4.0 to 0.4.7). *Prevents it:* after a change to a part, open its catalogue entry.

- **The page was wider than the phone because of a hidden label** (caddy and todo, 0.5.0). An absolutely placed child (the hidden input of a switch, a `.sr-only` label in a table head) is placed against its nearest positioned ancestor; the scroller in between had no position, so the child escaped it and stretched the page (1103 px at 1024). *Prevents it:* every scroller in base.css has a position (a test), `.switch` too, and `html, body { overflow-x: clip }`; the screenshot script reports a page wider than the screen.
- **A fade mask clipped the tiles of a non-scrolling grid** (todo, 0.5.0). `.swipe`, which `numberStrip()` sets, fades the strip's edges with `mask-image`. A mask cuts everything at the element's box (rounded corners, borders, shadows), and `overflow: visible` cannot help. *Prevents it:* set no mask on a strip that does not scroll (`mask-image: none` and the `-webkit-` form); look at a part at 375 px with its edges in view.

## Tests and tools

- **A test read the Dependabot settings as a workflow** (0.4.11). It took every `*.yml` under `.github`. *Prevents it:* a test selects exactly the files it means.
- **The privacy test failed in every git worktree** (until 0.4.7). In a worktree, `.git` is a file that holds a local path. *Prevents it:* the test skips that file; tests run in worktrees too.
- **A build chat could not start because the disk was full.** The Docker build cache had grown to 18 GB. *Prevents it:* remove the probe images and containers you made after use; never prune shared Docker things (see below).
- **A memory dump nearly went into a public commit** (0.4.12). A crashed git left a 2.6 MB core file in the repository, and `git add -A` took it. *Prevents it:* `.gitignore` has `core.[0-9]*`; look at `git status` before every commit, not only at `git diff`.
- **The walkthrough saw no layout jump at phone width** (0.5.1, before its release). With the browser's phone mode switched on (`mobile: true` of the DevTools protocol), Chromium reported a layout shift of 0 for a page that jumps on purpose. *Prevents it:* the walkthrough uses a narrow window without that mode; a new measurement is tried against a page that is broken on purpose before it is believed.
- **A build agent stopped processes by name and killed other agents' test runs** (1.0). Many chats share one machine, and a name such as `dotnet` matches all of them. *Prevents it:* stop only a process you started, by its id; every brief says so.
- **A build agent emptied the shared Docker build cache** (1.0). `docker builder prune -f` cleared about 35 GB that other chats' builds relied on. *Prevents it:* remove only the containers, images and volumes you made (`cleanup.sh --probes`); never prune shared Docker things.
- **A crash dump of 182 MB went into a local commit** (1.0). The agent had to rewrite that unpushed commit to take it out. *Prevents it:* `core.[0-9]*` stays in `.gitignore`; look at `git status` before every commit (the lesson of 0.4.12 above).
- **Build agents were lost without a trace when the app restarted** (1.0). Nothing reported that they had stopped. *Prevents it:* the chief watches for "no file change and no process" and starts the work again from its branch.
- **The walkthrough was red now and then with a layout shift of 0.065 to 0.123** (1.1). The new font came with `font-display: swap` and nothing asked for it early; when it arrived after the first paint, the text changed width and a sheet bottom-aligned on a phone (the confirmation, the door) moved with its height. It showed only on some runs because it depends on timing. *Prevents it:* the head preloads the font under the exact address the CSS uses; `WALK_SLOWNET` and `WALK_SHIFTINFO` of the walkthrough show what moves; a new font is judged by a cold run, not by one green run.
- **A release broke every app except the start app** (1.1.0). The base named a text that only the start app has (`ask.title`) for a place it adds to every app, and every test and walkthrough of the base runs with the start app's texts, so nothing saw it. *Prevents it:* a rule test checks that every place the base adds names a text of the base itself; before a release, at least one real app other than the start app is built and walked on the candidate.
- **The machine's disk ran full and stopped everything** (1.1, the JulOS chief's report). About 90 headless-browser profiles of about 110 MB each stayed in /tmp and in scratch folders: a walkthrough that crashed skipped its cleanup (an unhandled exception may skip a `finally`), and agents started Chromium by hand without removing its profile. *Prevents it:* the walkthrough catches its own faults so its `finally` always runs, puts the profile and Chromium's temporary folders under the script's own folder that a trap removes on any exit, and `check.sh` and `walkthrough.sh` refuse to start above 85 % disk use; every brief says to delete browser profiles and temporary folders right after use, check `df -h /` before builds, browsers and tests, and remove probe containers, images and volumes when a task ends.
- **The owner rejected a look that was built "after" his mockup: "that is not our style"** (1.3, the airy look). The builder tuned base's old CSS towards the reference by eye and kept its own values (44 px buttons, 16 px field corners), so the result drifted in many small values. *Prevents it:* an approved mockup is the spec in its computed values. The kit copies the mockup's own rules and class names, and a tool compares computed styles part by part until no difference is left; base's earlier choices are no reason to differ.
