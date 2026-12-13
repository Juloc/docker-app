# Verification of review MACHINE-UI (13 Dec 2026)

Source: `docs/reviews/2026-12-13-machine-ui.md`. Read-only check of the working tree on `dev` (no build, no run, no browser). Paths are under `src/DockerApp/` unless said otherwise. Several line numbers in the review are off (the files are shorter now); the places below are the current ones.

Counts: confirmed 10, refuted 0, unsure 0.

"Look" says whether the fix changes what people see (look, markup, text). Those need the owner's look approval and are not built tonight.

## MUI-1: CONFIRMED (medium, the review said high)

- `Pages/Machine/ContainersTable.cs:122-128`: for a normal container (`CanAct`) the fixed slots Restart, Pause (running) and Stop (running) are `RowAction.Link` to `/go/<id>/restart|pause|stop`; `Components/ExplorerParts.cs:41` (`GoPage.Ends`) maps them to `/confirm/restart|pause|stop`, so the person gets the question page. The "⋯" of the same row (`ContainersTable.cs:131`, `StackRules.KidActions` `StackRules.cs:90-106`, `StacksList.cs:93-99`) posts `do=restart|stop|pause` to `/containers/<name>` at once. The side panel `ListPanels.cs:57-58` also links to `/confirm/restart|stop` (only reachable via `/panels/containers/<id>`, see MUI-7).
- Against `docs/DECISIONS.md` 113 (button is the confirmation; only core stop and Down ask). The comment at `ContainersTable.cs:123` still cites decision 88 (pause after a question).
- Severity medium, not high: the extra step is a question too many, nothing unsafe happens.
- Fix: in `ContainersTable.Slots` use `RowAction.Post(ref h, "/go/", id, "/restart", …, "do", "restart", here)` etc. only if `GoPage.Post` handles those verbs; it handles only `start` and `unpause` now. Simpler: post straight to `/containers/<name>` with `do=restart|pause|stop` (as `StacksMarkup.Target`), and let `ContainerPage.Post` turn `confirm_core` into the question page (`ContainerPage.cs:41`). Same change in `ListPanels.cs:57-58`. Test: a page test on `/containers` asserting the restart/stop slots are forms with `do=` and no `/go/…/restart` link; an action test that posting `do=restart` from the list starts the action.
- Look: markup changes (link becomes form/button), the icon and place stay; `RowAction.Post` is already used in the same slots for start/unpause, so the look should be unchanged. The visible behaviour change (no question page) is what decision 113 already approved. Check with the owner's look rule whether a markup-only change counts; I would build it.

## MUI-2: CONFIRMED (medium; code vs decision, owner must choose)

- `Logic/Machine/Guard.cs:37` `CoreAsks = ["stop","down","pause","remove","update","forget"]`, applied at `Guard.cs:61`. Container pause goes through `DockerAccess.ActAsync` (`Integrations/Docker/DockerAccess.cs:250-251`) → `confirm_core` → `ContainerPage.cs:41` redirects to `/containers/x/confirm/pause`. Stack update: `DeployDesk.Reach.cs:89` → `StackPage.cs:88-89` redirects to `/stacks/x/confirm/update`. The row offers both as one-click Post (`StackRules.cs:79,101`).
- Decision 113 lists pause and update among the verbs the button posts; only core stop and Down ask. The guard doc (`Guard.cs:25`), the comment `StackPage.cs:74` and `tests/DockerApp.Tests/GuardTests.cs:26` (asserts core pause and update need `confirm_core`) follow the older rule.
- Fix (if the owner says decision 113 holds): remove `pause` and `update` from `CoreAsks` (keep `remove`, `forget`, which have their own question anyway), update `Guard.cs:25`, `StackPage.cs:74` and `GuardTests.cs:26` (move pause/update to the `Assert.Null` set for a confirmed=false person on core). Else write the exception into DECISIONS 113.
- Look: no markup change; behaviour only (one question page fewer). Needs the owner's decision on the rule, not on the look.

## MUI-3: CONFIRMED (medium)

- `ListBuild.cs:15` and `:36` set `CanAct = stack != apps && !Covers(shielded, …)`; `shielded` = protected names plus the app's own names (`Integrations/Docker/DockerAccess.cs:162-166`). Gated by `CanAct`: slots `ContainersTable.cs:117`, terminal tab and action pill `ContainerPage.cs:62,70`, logs terminal link `LogsPage.cs:104`, panel `ListPanels.cs:51`. `StackRules.KidActions` (`StackRules.cs:90-106`) has no such gate: a core container gets Terminal, Restart, Stop (question), Pause; a loose `apps` container gets all actions. The guard allows them for a person (`Guard.cs:52-66`, `TerminalRefusal` `Guard.cs:73`).
- So on `/containers` one row shows empty slots and a full "⋯" menu at the same time; `ContainerPage.Post`'s `confirm_core` branch is reachable only from the "⋯"/stacks list.
- Fix: one source of truth. Derive the container page pill, the fixed slots and the logs terminal link from `StackRules.KidActions` (with the kid from `StackHeads.Of`, as `ListPages.Kid` already does), and stop using `ContainerLine.CanAct`/`ContainerPageView.CanAct` as the action gate. Test: pure tests in the StackRules tests for core/apps kids; page tests that `/containers/<core>` shows Restart and a Stop that leads to the question.
- Look: YES, visible (new buttons on the container page, in the slots and on the logs page). Needs look approval.

## MUI-4: CONFIRMED (medium)

- `MachineBuild.cs:16-17` builds stacks only from existing containers; `OverviewBuild.Lines` (`OverviewBuild.cs:36-40`) takes only `view.Stacks`, so a kept stack with no container is not listed. `StackRules.cs:85` (Forget only when `Total == 0`) can therefore never fire. `StackConfirmPage.Load` (`StackPage.cs:166-167`) calls `ReadStackDetail`, which answers `not_found` when `StackMath.Find` fails (`Service/Machine/ReadOverview.cs:60`), so `/stacks/x/confirm/forget` is 404 for exactly the stacks Forget is for. `StackHeads.Of` returns null (`StackPage.cs:145`), so the head shows no actions (`StacksList.cs:372`); the overview shows the empty state (`StackPage.cs:124`). The only link to `confirm/forget` is `StacksList.cs:80`. `ForgetStack` has no way in from the interface.
- "No way to start it again" not verified end to end (the editor may redeploy).
- Fix: add the rows of `StackStore` without containers to `OverviewBuild.Lines` (Total 0, Adopted true); let `StackHeads.Of` build a line for a kept stack without containers; let `StackConfirmPage.Load` accept a kept stack (read `StackStore` when `ReadStackDetail` is not found, at least for `forget`). Test: a page test that Down then `/stacks` lists the kept stack with Forget, and `/stacks/x/confirm/forget` answers 200 and the post forgets it.
- Look: YES, visible (new rows in the list, buttons in the head). Needs look approval.

## MUI-5: CONFIRMED (medium)

- `ListBuild.cs:15-17`: `all` is filtered by the search word before `counts` (`ContainerCounts(all.Count, …)`). `Pages/Machine/ListPages.cs:50` passes `_view.Counts.All` as `data-rows`. `Workers/CellWatcher.cs:83-84` publishes `rows` = all containers of the machine. `Pages/Machine/LiveRows.js:6` shows the notice when they differ. With `?q=` matching fewer than all containers the notice shows at the first `rows` event, and its link (`Here()`) reloads the same filtered page.
- Fix: in `ListBuild.Containers` add the unfiltered total to `ContainersView` (e.g. `Total = view.Stacks.Sum(s => s.Containers.Count)`) and pass that at `ListPages.cs:50`, as `StacksPage.cs:116` does with `Strip.Total`. Test: pure test of `ListBuild.Containers` with a query that the total stays the machine's count.
- Look: no (a wrong notice stops showing; no markup change).

## MUI-6: CONFIRMED (low)

- `OverviewBuild.cs:24`: `StackKid.Own = own.Contains(c.Name)`; `own` holds the own container's name and its project (`Protection.cs:51-59`). A second container of the own project has `Own=false`; `Core(l)` is false because `l.Own` is true (`StackRules.cs:65`), so `KidActions` gives Stop and Pause as Post (`StackRules.cs:99,101`). The guard treats every container of the own project as Self (`Guard.cs:41-42`, `Protection.Covers` `Protection.cs:32`) and refuses with `self_stop` (`Guard.cs:38,58`).
- Fix: in `OverviewBuild.Line` set the kid's Own to `isOwn || own.Contains(c.Name)` (or use `l.Own` in `KidActions`). Test: pure test of `KidActions` for a sibling container of the own stack (Stop and Pause Disabled with `sk.why.own`).
- Look: YES, visible (Stop and Pause become greyed with the reason), though in the pattern decision 113 already describes for the own stack. Needs look approval to be safe.

## MUI-7: CONFIRMED (low)

- `Pages/Machine/ContainerBodies.cs:48-109`: `Columns`, `HealthCell`, `Sorts`, `SortKeys`, `Go`, `MenuRead`, `MenuWrite` and both `Explorer` overloads are only used by each other; no caller outside the file in `src/`, `tests/` or `base/src` (grep `ContainerBodies.Explorer|Sorts|SortKeys`: none).
- `ListPanels.Container` is used only by `ContainerPanelPart` (`ListPanels.cs:117,134`, route `/panels/containers/{id}`); the list itself has no panel (`tests/DockerApp.Tests/ContainerPageTests.cs:66-67`). It is still requested by a test (`ContainerPageTests.cs:143`), so deleting it means changing that test.
- `StackLine.CanAct` (`Data/Machine/OverviewView.cs:10`), `KitParts.Hero` (`Components/KitParts.cs:13`) and the private `OverviewBodies.KindKey` (`OverviewBodies.cs:21`, copy of `AdoptBodies.KindKey`) have no caller.
- Briefing path: `StackFilter.Needs` is never set (`StacksList.cs:465`, `CleanupPages.cs:22`, `StacksPage.cs:86` all use the default), `StackName.WithNeeds` is never true, and `ReadOverview` is `[NoTool]`; so `BriefingBuild.Make`, `ReadOverview.NeedsAsync` and `OverviewView.Brief` never run outside `tests/DockerApp.Tests/BriefingTests.cs`. `BriefingBuild.cs:90` links `/stacks?f=hints`.
- `Assets/app.css`: no markup or script in `src/` or `base/src` uses `dk-head-row`, `dk-sum`, `dk-kind`, `dash-low`, `dash-two`, `dash-three`, `brief-*`, `ml-brief`, `ml-top`, `ml-recent` (`.trio` itself is used; `.trio.n5` not checked in detail).
- Fix: delete the dead code with its tests (BriefingTests, the panel line of ContainerPageTests) and the dead CSS rules, in small commits.
- Look: no, if the rules are really dead. Confirm by a 375 px and wide look at `/`, `/stacks`, `/containers` before and after.

## MUI-8: CONFIRMED (low)

- `ContainerPage.cs:9-13` (class summary) says stop, pause and restart are asked on their own page; `Post` (`ContainerPage.cs:34-43`) starts them at once.
- `StackPage.Came` summary (`StackPage.cs:94-97`) says head buttons without `h` go to the job's page; the head calls `Act(…, here)` (`StacksList.cs:373`) and `Act` writes `h` for every stack-level post (`StacksList.cs:129`), so the head also waits up to 3 s and comes back with a note.
- `ContainerConfirmPage` summary (`ContainerPage.cs:98-101`) cites decisions 52, 67, 69 and "one click and one question" for stop and restart, the rule before 113.
- Also stale: comment `ContainersTable.cs:123` (decision 88), `StackPage.cs:74`, `Guard.cs:25` (see MUI-2).
- Fix: update the summaries and comments (C-11), together with MUI-1/MUI-2.
- Look: no.

## MUI-9: CONFIRMED (low)

- `Service/Machine/ReadLoad.cs:42-43`: `ReadMergedLogs` has neither `[Tool]` nor `[NoTool]`; `ReadLogs` above it has `[NoTool("a log may hold a secret that a program printed")]` (`ReadLoad.cs:29`). TOOL-01 (`base/RULES-INDEX.md:31`) wants every User/Admin service marked. Not callable as a tool today (allow-list).
- Fix: add `[NoTool("a log may hold a secret that a program printed")]` to `ReadMergedLogs`. Proof: `base/tools/check.sh` / `check-app.sh` no longer warns.
- Look: no.

## MUI-10: CONFIRMED (low)

- `Pages/Machine/StacksList.js:9-11` removes `ran/res/job/stack` from the address with `history.replaceState`; `:81` then reads `location.href` (already without them), and `:85-88` does `location.replace(url)` with `group=tag` when the browser saved `tag` and the address has no `group`. The server redirects after Down (`StackPage.cs:186`, `Noted("/stacks?open=x", …)`) and after pull without `h` (`StackPage.cs:84`) carry no `group`, so the reload drops the note. (The review's line numbers 482/558 are wrong; the file has 102 lines.)
- Fix: in `StacksList.js` skip the group redirect when the original address had `ran` (read it before line 11), or carry the remembered `group` into the reload together with the note words. Test: by hand in a browser (save group by tag, Down from the question page, note must show).
- Look: no (the note shows as designed; no markup change).
