# Verified: updates and schedules (13 Dec 2026)

Read-only check of `docs/reviews/2026-12-13-updates.md` against the working tree on `dev` (head `008e3a4`). Nothing was built, run or tested. The review's line numbers do not match the files (for example, `UpdateRunner.cs` has 188 lines). The places below are found by their code.

Result: 8 confirmed, 0 refuted, 2 unsure (UPD-6, UPD-9). Some findings are only partly right; the notes say which parts.

## UPD-1: CONFIRMED (medium)

`UpdateRunner.CoreAsync` picks `c is { Core: true, AutoUpdate: true, MayRunFrom: null } && !held(c) && core.Of(c.Stack) is null` and never checks `Major`. `UpdateScanner.FromRegistryAsync` builds a candidate with `Major: newer.Major` for core stacks too. `UpdateRules.Newest` returns a higher major when the same major has nothing newer. `Applicable` excludes core stacks, so its `Major: false` rule never applies here. Decision 74 says another major version is for a person only. This is medium, not high: the contract makes `from`/`to` words for people only, and the core program "decides itself" and "updates only ... to a version it knows". It can refuse. Still, the window starts a core update just because a major exists.
Fix: add `Major: false` to the pattern in `CoreAsync`. Test in `UpdateRunnerTests`: a core candidate with only `Major: true` and JulOS idle gives `Core == null` and no request file.

## UPD-2: CONFIRMED (medium)

`CoreAsync` calls `core.Settle(stack, core.Of(stack))`, and `Settle` deletes the request on `good|put_back|needs_person|refused`. No code path writes an `update_failures` mark for a core stack: `MarkAsync` is only called in `UpdateDesk.UpdateStackAsync`, which core stacks never reach. So `held(c)` is false for core. After a `put_back` the same candidate stays (the old version runs), `Of` is null, and the next window day asks again. `needs_person` and `refused` are also forgotten after one night. This is limited by `_coreDay` (once a night) and by the JulOS idle gate, and the core program does its own way back. So medium, not "JulOS down every night" for sure.
Fix: in `UpdateRunner.CoreAsync`, before `Settle`, when `Of(stack).State` is `put_back`, `needs_person` or `refused`, write `store.MarkAsync(tx, stack, candidate.NewRef, state, now)` and refresh `scanner.SetFailures`. `CoreRequests` has no database, so the mark belongs in the runner, which needs `UpdateStore` and `NpgsqlDataSource`. Test: write a `put_back` result, tick the next night, and expect no new request.

## UPD-3: CONFIRMED (low)

In `UpdateDesk.UpdateStackAsync`, the target is the sorted `NewRef`s joined by `;` and cut at 400 characters (the column in `005_update_failures.sql` is limited to 400 too). `TickAsync`'s `Held` uses `f.Target.Contains(c.NewRef)` per candidate, and `due` needs only one candidate that is not held. A cut target leaves the last refs unheld, `rolled_back` sets no `_retry`, and the next tick (once the run has finished) starts the stack again. A pinned ref is about 90 to 100 characters, so this needs five or more pinned services that change at once. It is real but rare, so low. (`Contains` can also match by substring, for example `name:1.2` inside `name:1.2.3`. That fails safe.)
Fix: store one mark per `NewRef` (the key stays `stack, target`) and compare with `==`. Or store a SHA-256 of the full joined target and compare it with the hash of the same target worked out at tick time. Test: six long pinned candidates, a `rolled_back` outcome, then a tick, and expect no run.

## UPD-4: CONFIRMED (medium), one sub-claim wrong

In `UpdateDesk.RunAsync`, after `docker.ActAsync("project","stop", …)` the start runs only after the copy loop ends normally. An `OperationCanceledException` from `CopyVolumeAsync(…, ct)` or from `jobHistory.BeginAsync`/`EndAsync` (with `ct` = `ApplicationStopping`, passed down from `UpdateRunner.RunAsync`) skips it, and so does any other exception. The database stack then stays stopped. `UpdateStackAsync` has no catch around `RunAsync`. The exception goes to `UpdateRunner.RunAsync`, which only calls `Cut`: no mark, no `_retry`, and the `update.run` line stays "running". `HistoryRules` does show a stale "running" as `interrupted`, so "forever" is only true in the table. A steady exception makes the window stop and copy again on the next tick.
Wrong sub-claim: a cancelled `WaitFineAsync` does not leave the stack stopped, because `start` has already run with `CancellationToken.None` before it.
Fix: put the copy loop in `try { … } finally { if (stopped) await docker.ActAsync("project","start", stack, _ => { }, CancellationToken.None); }`, and keep `WaitFineAsync` after it for the result. In `UpdateStackAsync`, catch around `RunAsync`, end the line with `failed`/`cancelled`, and treat it as transient (set `_retry`). Test: a storage stand-in that throws makes the stack get `start`, and the line ends.

## UPD-5: CONFIRMED (medium)

`ScheduleDesk.TickAsync` chooses what is due from `active`, which it read at the start. `RunAsync(byHand: false)` waits on `_one`, reads the row again (`FindAsync`) and runs it without checking `Paused` or `NextRunAt` again. A hand run (`StartAsync` → `RunBeganAsync`) holds `_one`. When it ends, `EndAsync` moves `next_run_at` past the end, and the waiting tick then runs the schedule a second time. A pause made while the tick waits is also ignored. For `update_stack` the second run usually ends as `nothing_to_do` after a good update, but after a rollback it copies and rolls out again.
Fix: in `RunAsync`, after `FindAsync`, when `!byHand` go on only if `s is { Paused: false, NextRunAt: { } n } && ScheduleRules.Due(n, time.GetUtcNow()) == DueState.Run`. Otherwise return null and do not begin a run. Test in `ScheduleTests`: hold `_one` with a hand run over the due time, then tick, and expect one run row.

## UPD-6: UNSURE

`UpdatesBodies.cs` links the row's "Update now" to `/updates/run?t=` and the ticks to `/bulk/updates/ask`. Both reach `UpdateAskPage` with a `ConfirmDialog`. Decision 113 lists "update" among the buttons that post directly, but it speaks of the stack actions (`StackRules`, the stacks list). The Updates page's update also makes copies and checks space, and decision 134 does not list it either way. Whether 113 covers it is the owner's call, not something the code can settle.
If he says it is covered: post the button to `StartUpdates` directly, refuse a lack of space on the server, and record the decision. If not: add one sentence to `DECISIONS.md` saying why this update asks.

## UPD-7: CONFIRMED (low)

`ScheduleDesk.UpdateAsync` calls `updates.Start(actor, null, [stack], window: true)`. `UpdateDesk.UpdateStackAsync` uses only `Applicable(..., window)`, which has no hold check. The hold is applied only in `UpdateRunner.TickAsync`. The schedule's doc comment says "the same as the update window", so a schedule retries a rolled-back target daily.
Fix: in `UpdateStackAsync`, when `window` is true, filter `chosen` by `scanner.Failures` with `UpdateRules.Held`. Better, share one `Held` helper with `TickAsync` that does the exact compare from UPD-3. Test: a mark less than 3 days old, run the schedule, and expect `nothing_to_do`.

## UPD-8: CONFIRMED (low)

`CoreRequests.Of` accepts `answered >= asked`, but the contract says "not later than ... is ignored". In practice this is hard to reach: there is one request a night, and an old answer comes from an earlier night. The other two parts are also true. `StackNames.IsValid` (`^[a-z0-9][a-z0-9_-]{0,62}`) allows `_` while the contract says `[a-z0-9-]`. And `Ask` returns `false` for a value that is not `Plain`, which `CoreAsync` writes as `already_asked` when the folder is writable.
Fix: use `answered > asked`. Change the contract to `[a-z0-9_-]` (the stack names already allow it). Return a reason from `Ask` (for example `bad_value`) and write it to the history. Test: a result whose `at` equals `asked_at` gives `State == null`.

## UPD-9: UNSURE (low at most)

The fact is right: `RegistryRoutes.Parent` keeps the last two labels, so for `registry.example.co.uk` any `*.co.uk` realm is accepted. But the realm comes from the registry's own 401 answer, and the image's registry is chosen by the person who wrote the stack. Only a registry that is already hostile can point the app elsewhere. The request then carries no credential, only the repository name, and the token that comes back goes only to that same registry. The real effect is close to nothing. If it is fixed: accept the registry host itself or `auth.docker.io` for the Hub, and for other registries a realm host that ends with `"." + registry host`, or equals it, so the parent is never cut to a public suffix. Add a test with `co.uk` to `RegistryClient` tests.

## UPD-10: CONFIRMED (low), one claim wrong

- `UpdatesBodies.cs`: `next.ToString("ddd HH:mm", CultureInfo.InvariantCulture)` gives English day names on a German page. Fix: use `SayAt`/`Moment` as on the other rows.
- `ScheduleRules` `Instant`: `while (zone.IsInvalidTime(wall)) wall = wall.AddMinutes(30);`. With a gap from 02:00 to 03:00, 02:15 becomes 02:45 and then 03:15, not 03:00. The comment's own example (02:30 → 03:00) happens to work. Fix: step by one minute, or set the time to the end of the gap (`wall.Date.AddHours(wall.Hour + 1)` while it is invalid). Test: 02:15 on the spring day in Europe/Berlin gives 03:00 local.
- `ScheduleServices.cs:128`: "It does not change the next run" is false, because `EndAsync` always sets `next_run_at` after the run. The claim that a long hand run "skips that day's run" is wrong, though: the tick that was waiting runs it again (see UPD-5). Fix: correct the comment together with UPD-5.
