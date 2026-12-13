# Verification of review 13 Dec 2026: area EVENTS

Read-only check of `docs/reviews/2026-12-13-events.md` against the working tree on `dev`. Nothing was built, tested or run.

Count: confirmed 6, refuted 0, unsure 1, partly confirmed 1 (EVENTS-3: scenario A confirmed, scenario B refuted). In the totals it counts as confirmed, so the counts are confirmed 7, refuted 0, unsure 1.

## EVENTS-1: CONFIRMED (medium)
- `HistoryStore.cs:34` filters `errors` with `h.result = any($4)`, and `$4` is `HistoryRules.Failures` (line 36). Deploy lines are set to `failed:<code>` by `history.SetResultAsync` (`DeployDesk.cs:210/251`, `DeployDesk.Reach.cs:118/222/241`, `DeployDesk.TakeOver.cs:36/41`). That is the same `history` table (`HistoryLog.cs:13-14`). No exact word matches them, but `IsFailure` (`HistoryRules.cs:37`) colours them red. Stale `running` lines are never rewritten: only `schedule_runs` gets an "interrupted" sweep (`ScheduleStore.cs:83`), so they are also left out while `State` shows them red.
- Fix: in `HistoryStore.PageAsync`, make the errors branch `($3 = 'errors' and (h.result = any($4) or h.result like 'failed:%' or (h.result = 'running' and h.at < $7)))`, with `$7 = now - HistoryRules.StaleAfter`. Test: in `EventTests` or `CopyTests`, write one `failed:x` line and one `running` line older than 2 h, then check that `/history?f=errors` lists both.

## EVENTS-2: CONFIRMED (medium)
- `ActionPlan.Word` (`ActionPlan.cs:128-129`) knows `predefined` and `name_taken`. `HistoryRules.Failures` (`HistoryRules.cs:16-21`) has neither. A concrete path: `create_network` with a name that is already taken. `NewNetwork.Check` only checks the form, so Docker answers 409 → `name_taken` (`DockerEngine.Networks.cs:25`) → `StorageDesk.CreateNetworkAsync` returns the code (`StorageDesk.cs:114`) → `Fail(job, "name_taken")` (`ActionRunner.cs:199`) → `jobHistory.EndAsync(..., "name_taken")` (`ActionRunner.cs:268`). `HistoryRules.Word`/`State` then show "ok", green (`HistoryRules.cs:29/34`). The same happens for `remove_network` on `bridge`: `NetworkName.Check` only checks `IsPlain`, and the access layer answers `predefined` (`DockerAccess.Networks.cs:42`). `bad_value` is mostly caught earlier by the service validation, so that case is not proven.
- Fix: add `predefined` and `name_taken` (and `bad_value`, to be safe) to `HistoryRules.Failures`. Better, add a pure test that every word `ActionPlan.Word` can return, except `ok`, is in `HistoryRules.Failures`, so the two lists cannot drift. Test: that unit test, plus a test that `State("name_taken", …) == "danger"`.

## EVENTS-3: PARTLY CONFIRMED. A confirmed (medium), B refuted
- A, confirmed: the question page computes the refusal with `docker.Shielded(view)` (`BatchServices.cs:61-62`). That is only `DOCKER_PROTECTED` plus the app's own names (`DockerAccess.cs:162-166`). It does not include `Core.Names` (`ComposeCheck.cs:53`). So a core stack such as `caddy` is listed as going ahead for stop. The batch then calls `runner.StartAsync` with `SpecOf` without `Confirmed` (`BatchRunner.cs:60`), for a person actor. `ActionRunner.cs:104-106` builds `Asker(Person: true, Confirmed: false)`, the guard answers `confirm_core` (`Guard.cs:61`), and the item fails (`BatchRunner.cs:78`). The dialog and the job disagree.
- B, refuted as a bug: decision 100 (`docs/DECISIONS.md`, entry 100) says "a tool, a schedule or a batch is not a click and keeps today's `protected` for core and self". Leaving protected stacks out of a bulk restart is the documented rule.
- So the review's fix idea (treat the bulk yes as `Confirmed = true`) goes against decision 100. That would need the owner's decision. The fix that follows the current decision: in `BulkRules.Refusal`, call it "protected" when `Guard.StandingOf(protected, own, name, stack) != Standing.Other`. For a project, use `Guard.StandingOfStack`, so `Core.Names` is covered. Then the dialog leaves core stacks out, as the batch rule says. Also have `BatchRunner` start its jobs as a non-click (`Asker.Tool`), so the guard answers `protected` and not a question. Test: a pure `BulkRules` test that `caddy` is `protected` for stop, and a batch test that a core stack never becomes a `confirm_core` item.

## EVENTS-4: CONFIRMED (medium)
- `TerminalWatcher.cs:15-22`: `MarkLostAsync` (it opens a transaction, `TerminalHub` around line 255) and `settings.GetInstanceAsync` run outside the loop. If either throws `NpgsqlException` or `InvalidOperationException`, the catch on line 22 ends `ExecuteAsync` for good. After that, no sweep runs. Idle and max-age closing (`SweepAsync`, lines 234-235) stop, which are decision 77 limits on open shells, and flushing and expiring the recordings stop too. Inside `SweepAsync`, only the expiry block is guarded. `FlushAsync` guards itself, but an exception thrown by `EndAsync` also ends the loop.
- Fix: in `TerminalWatcher.ExecuteAsync`, retry the start step until it succeeds (a try/catch, then a wait of one tick). Put a try/catch with `catch (Exception e) when (e is not OperationCanceledException)` around each `SweepAsync` call inside the loop. Test: a fake settings store that throws once at start, then check that a session past its idle time is still closed by a later tick.

## EVENTS-5: UNSURE (low if real)
- The weakness is real. `EventProcessor.HandleAsync` catches only `NpgsqlException` and `InvalidOperationException` (`EventProcessor.cs:42`). An exception of any other type would end the consumer task (`EventFollower.cs:33-36`), and nothing would log it until shutdown, when `await consumer` (line 66) throws it again. But I could not find a real trigger. `HubMessages.QueueAsync` throws `ArgumentException` only for a bad audience (`base/src/Base.Web/Hub/HubMessage.cs:16-22`), and `EventMessages.Of` builds the audience in a fixed way. Npgsql timeouts arrive as `NpgsqlException`.
- Cheap hardening, if wanted: in the consumer loop, `try { await processor.HandleAsync(e, ct); } catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(...); }`.

## EVENTS-6: CONFIRMED (low)
- `EventStore.cs` `NeedsAsync`: `order by 7 desc limit 200` applies to the whole union. The `u` rows are only filtered after that, in C#. With 200 or more newer unseen event lines, a held-back update failure is cut off. The trigger is unlikely, because repeats fold into one line within the repeat window.
- Fix: `(select … from history … order by at desc limit 100) union all (select … from update_failures … group by stack)`, then drop the outer limit. Test: put 201 newer events and one update failure in the store, and check that `NeedList.Updates` has the failure.

## EVENTS-7: CONFIRMED (low)
- `ExceptionRemovePage.Post` (`ExceptionPages.cs:107-111`) never calls `Load`. The base calls only `page.Post` on a POST (`base/src/Base.Ui/PageHost.cs:392`). `RemoveException.Run` (`ExceptionServices.cs:54-63`) finds the row by its id alone. So the route's stack name is never checked, and the redirect names the wrong stack. It needs `docker.write` and a browser person, so the access is the same.
- Fix: put an optional `Stack` field on `ExceptionId`, or check in `Post`. In `RemoveException.Run`, answer `NotFound` when `row.Stack != c.In.Stack`. Test: a POST to `/stacks/a/exceptions/<id of b>/remove` gives 404, and b's row is still there.

## EVENTS-8: CONFIRMED (low)
- `EventRules.IsEvent` (`EventRules.cs:33`) has no caller in `src/` or `tests/` (checked with grep).
- Fix: delete it. The build proves it.
