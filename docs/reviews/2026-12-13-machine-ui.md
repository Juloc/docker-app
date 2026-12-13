# Review MACHINE-UI (13 Dec 2026)

Area: `src/DockerApp/Pages/Machine/*`, `Components/*`, `Logic/Machine/*`, `Service/Machine/*`, `Data/Machine/*`, `Assets/app.css` (phone and dead rules only). I read the working tree on `dev`. Nothing was built, run or opened in a browser. The STOPGAP parts are reviewed only for their behaviour.

Counts: high 1, medium 4, low 5.

## MUI-1 (high): the containers list asks before every restart, pause and stop, and the "⋯" menu of the same row does not

- Where: `Pages/Machine/ContainersTable.cs:124-130` (the fixed slots link to `/go/<id>/restart`, `/pause` and `/stop`), `Components/ExplorerParts.cs:41` (`GoPage.Ends` maps them to `/confirm/restart`, `/confirm/pause` and `/confirm/stop`), and also `Pages/Machine/ListPanels.cs:57-58`.
- Scenario: a person with `docker.write` clicks Restart on a normal, non-core container on `/containers`. The person gets the question page "Restart X?" first. The "⋯" menu of the same row (`StacksMarkup.RowMenu` with `StackRules.KidActions`) posts the restart straight away. The stacks list does the same thing in one click.
- Why it matters: decision 113 (base 465/466) says the button is the confirmation, and only a core stop and Down ask. Here one row behaves in two ways.
- How sure: sure.
- Fix: make the slots `RowAction.Post` to `/containers/<name>` with `do=restart|pause|stop`, as `StacksMarkup.Target` already does. Let the guard's `confirm_core` redirect handle the core case.

## MUI-2 (medium): the guard also asks before a core update and a core pause

- Where: `Logic/Machine/Guard.cs:154` (`CoreAsks = ["stop","down","pause","remove","update","forget"]`), followed by `StackPage.cs:89-90` and `ContainerPage.cs:463` (redirect to the question page).
- Scenario: Update on a core stack, which the row shows as a one-click Post, lands on `/stacks/x/confirm/update`. Pause on a core container lands on `/containers/x/confirm/pause`.
- Why it matters: decision 113 lists update and pause among the actions the button posts. Only core **stop** and **Down** should ask. The comment in `StackPage.cs:75` ("a core update") and the guard follow an older rule.
- How sure: likely. Either the code or the decision is stale. Ask the owner which one holds.
- Fix: remove `update` and `pause` from `CoreAsks`, or write the exception into DECISIONS 113.

## MUI-3 (medium): core, own and loose containers get different actions depending on the place

- Where: `Logic/Machine/ListBuild.cs:15,34` (`CanAct = stack != apps && !Covers(shielded…)`), `ContainersTable.cs:117`, `ContainerPage.cs:484,492` and `LogsPage.cs:111`, compared with `StackRules.KidActions` (`StackRules.cs:90-106`).
- Scenario 1: a core container (on `DOCKER_PROTECTED`) has no Restart, Stop or Start and no Terminal on its own page or in the fixed slots of `/containers`. The stacks list offers Restart, Stop (with the question), Pause and Terminal for the same container. The guard allows them for a person (decision 100, `TerminalRefusal` allows the core for a person).
- Scenario 2: the family's loose containers (stack `apps`) have no actions on `/containers` or their own page. The stacks list offers them all.
- Side effect: the `confirm_core` branch in `ContainerPage.Post` can only be reached from the stacks list.
- How sure: sure.
- Fix: decide in one place (`StackRules.KidActions`) and use it for the container page, the fixed slots and the logs page. Drop `CanAct` as the gate for actions.

## MUI-4 (medium): a kept stack without containers vanishes, and "Forget" can never be reached

- Where: `Logic/Machine/OverviewBuild.cs:36-41` (lines only from `view.Stacks`, and `MachineBuild.Build` groups only existing containers), `StackRules.cs:85` (Forget only when `Total == 0`), `StackPage.cs:157-168` (`StackConfirmPage.Load` uses `ReadStackDetail`, which returns `not_found` when no container is shown, `ReadOverview.cs:60`), and `StacksList.cs:372` (head actions only when `line` is not null).
- Scenario: Down on a kept stack removes its containers. The stack is then missing from `/stacks`. `/stacks/x` shows the empty state with no Start button. `/stacks/x/confirm/forget` answers 404, so `ForgetStack` has no way in from the interface. The rule at `StackRules.cs:85` is dead code.
- How sure: sure for Forget. Likely for "no way to start it again": the editor may still redeploy it.
- Fix: add the rows of `StackStore` without containers to `OverviewBuild.Lines`, with Total 0. Let `StackConfirmPage` and the head accept a kept stack that has no containers.

## MUI-5 (medium): "List changed, reload" stays on `/containers` after any search

- Where: `Pages/Machine/ListPages.cs:50` passes `_view.Counts.All`, and that count is taken after the search word (`ListBuild.cs:16-18`). `Workers/CellWatcher.cs:83-84` sends the number of all containers.
- Scenario: `/containers?q=web` lists 3 of 20 containers. The stream sends `rows=20` and the page has `data-rows=3`, so the notice appears at once. Its link reloads the same filtered page, and the notice comes back.
- How sure: sure.
- Fix: pass the number of all containers that are shown, for example `view.Stacks.Sum(...)` or a new `Total` in `ContainersView`, as `StacksPage` does with `Strip.Total`.

## MUI-6 (low): Stop and Pause are offered for a container of the app's own project, and then refused

- Where: `OverviewBuild.cs:24` (`StackKid.Own = own.Contains(c.Name)`) and `StackRules.cs:99,101`. The guard treats every container of the own project as `Self` (`Guard.StandingOf`, `Protection.Covers(own, name, stack)`).
- Scenario: the app's stack has a second container, for example a database. Its row shows Stop and Pause as one-click buttons. The click ends on the error `self_stop`.
- How sure: likely (only when the app's own stack has more than one container).
- Fix: use `own.Contains(c.Name) || own.Contains(stack.Name)` for `StackKid.Own`, or use `l.Own` in `KidActions`.

## MUI-7 (low): dead code and dead CSS

- In `ContainerBodies.cs:48-109`: `Columns`, `HealthCell`, `Sorts`, `SortKeys`, `Go`, `MenuRead`, `MenuWrite` and both `Explorer` overloads have no caller.
- `ListPanels.Container` and `ContainerPanelPart`: the containers list has no panel (a test asserts that). The part only answers a hand-typed address.
- `StackLine.CanAct` (`OverviewView.cs:10`), `KitParts.Hero` and `OverviewBodies.KindKey` (private, and a copy of `AdoptBodies.KindKey`) are unused.
- The briefing path: nobody sets `StackFilter.Needs` or `StackName.WithNeeds`, so `BriefingBuild`, `ReadOverview.NeedsAsync`, `OverviewView.Brief` and the `EventStore`/`UpdateScanner` dependencies of `ReadOverview` never run. `BriefingBuild.cs:90` still links to `/stacks?f=hints`, a chip that no longer exists.
- In `app.css`: the briefing and dashboard rules have no markup (`.dk-head-row`/`.solo` 49-51, `.dk-sum` 52, `.dk-kind` 29, `.dash-low/.dash-two/.dash-three` 109-113, 249-250, 600-602, `.trio.n5`, `.brief-*`, `.ml-brief`, `.ml-top`, `.ml-recent` 594-613).
- How sure: sure (checked with grep over `src/` and `base/src`; tests may still call some of these).
- Fix: delete them, or move what the tests need.

## MUI-8 (low): code comments contradict the behaviour

- `ContainerPage.cs:3-4` (class summary) says stop, pause and restart are asked on their own page. `Post` starts them at once.
- `StackPage.Came` (`StackPage.cs:96-98`) says the head buttons without `h` go to the job's page. But `StacksMarkup.Header` always passes `here` as `h` (`StacksList.cs:373`), so the head waits 3 seconds and comes back with a note.
- `ContainerConfirmPage` summary: "stopped, restarted … one question" is still the old rule.
- How sure: sure.
- Fix: update the summaries (C-11).

## MUI-9 (low): `ReadMergedLogs` carries no tool mark

- Where: `Service/Machine/ReadLoad.cs:42-43`. It has neither `[Tool]` nor `[NoTool]`. `ReadLogs` above it has `[NoTool]`.
- Effect: TOOL-01 wants every User/Admin service marked, so `check-app.sh` will warn. It is not callable as a tool, because the door is an allow-list. Its input carries `Trusted` from the caller, so it must never become one.
- How sure: sure.
- Fix: add `[NoTool("a log may hold a secret that a program printed")]`.

## MUI-10 (low): a remembered "group by tag" reloads the list and drops the note of an action

- Where: `Pages/Machine/StacksList.js:482-485` (the note words are taken out of the address) and `:558-562` (`location.replace` when `group` is missing and the browser has saved `tag`).
- Scenario: the person saved "group by tag" earlier. After Down from the question page, the redirect goes to `/stacks?open=x&ran=down&…` without `group` (`StackPage.cs:190`). The script first removes `ran/res/job/stack` and then reloads with `group=tag`, so the note "x taken down" is never seen. The same happens with `pull` without `h` (`StackPage.cs:84`).
- How sure: likely.
- Fix: skip the group redirect when the address had `ran`, or keep `group` in the redirect addresses on the server.

## Checked and clean

- PAGE-01: folding uses the chevron link with `?open=`, the search field shows without script, question links fall back to their own page, and the logs chooser is a plain GET form.
- Permissions: pages are `docker.read`. Question pages are `docker.write`. Every write service checks `docker.write` in its `ServiceInfo`. `GoPage.Post` checks it too. The log stream and the log download pick `trusted` from `docker.write` on the server.
- `SafeHere` only lets `/stacks…` and `/containers…` paths through.
- The live cells of the stacks list are made by the same functions as the first paint (`StackCells.Cell`).
- Phone at 375 px: the strip and chips scroll, the three page buttons become `.stk-qa` and the pill is hidden only there, the tabs scroll, and the logs check boxes are capped and scroll. I saw no overflow in the markup.
