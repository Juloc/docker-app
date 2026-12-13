# Verification: terminal review (2026-12-13)

Read-only check of `docs/reviews/2026-12-13-terminal.md` against the working tree on `dev`. Nothing was built, run or tested. Paths are under `src/DockerApp/` unless named otherwise.

Result: 11 confirmed, 1 refuted, 0 unsure.

## TERM-1: CONFIRMED (medium)
`Workers/TerminalWatcher.cs:15-22`: `MarkLostAsync`, `GetInstanceAsync` and the timer loop sit in one `try`; a `NpgsqlException`/`InvalidOperationException` at start is logged and `ExecuteAsync` returns. No restart exists (`Logic/DockerServices.cs:84` is a plain `AddHostedService`). Nothing in the loop itself throws these (`SweepAsync` catches its own), so the only exit is the start, which is exactly the "database still starting" case.
Fix: in `TerminalWatcher.ExecuteAsync`, retry `MarkLostAsync` (with the settings read) every tick until it succeeds, and give the loop body its own `try/catch` so one bad tick never ends the sweep. Test: a watcher test whose first `MarkLostAsync` fails (closed data source or fake), then asserts that an idle session is still closed by a later tick.

## TERM-2: CONFIRMED (medium)
`Integrations/Terminal/TerminalHub.cs:60-71`: after `docker.OpenTerminalAsync` returned a live stream, `SqlTx.BeginAsync(db, ct)`, `store.OpenAsync(..., ct)` and `CommitAsync(ct)` use the request token (`OpenTerminal.Run` passes `c.Ct`, which is `ctx.RequestAborted` in `base/src/Base.Web/ServiceEndpoints.cs:134` and `base/src/Base.Web/Tools/ToolDoor.cs:245`). Npgsql throws `OperationCanceledException` on cancel, which the `catch` (line 66) does not take, so `o.Stream` is never disposed and the session is neither stored nor in `_sessions`.
Fix: use `CancellationToken.None` for the audit transaction (it is short), and dispose `o.Stream` in a catch-all (`catch { await o.Stream.DisposeAsync(); throw; }`) for any other exception. Test: a hub test with an already-cancelled token after a fake engine opened a stream, asserting the stream was disposed or the session row exists.

## TERM-3: CONFIRMED (low)
`TerminalHub.cs:94` (read loop, at 16 KiB pending) and `:236` (sweep) call `FlushAsync` with no per-session gate; `TerminalSession.TakePending` (`TerminalSession.cs:103-114`) advances `_nextSeq`, and `Restore` (`:116-124`) sets `_nextSeq = first`. The described sequence (A takes 0-9, B takes 10-14 and commits, A fails and restores) yields next `first = 0` with 10+ frames, so seq 10-14 collide with the primary key `(session_id, seq)` (`Migrations/007_terminal.sql:22-30`), and every later flush and the final write in `FinishAsync` fail. Severity low, not medium: it needs a database failure that hits one of two overlapping flushes and not the other.
Fix: a `SemaphoreSlim` per session held around take-and-write in `FlushAsync` and `FinishAsync`; in `Restore`, do not touch `_nextSeq` when the gate guarantees nothing was taken in between (or keep the failed frames with their original numbers). Test: a session unit test that takes twice, restores the first, takes again, and asserts the new numbers do not overlap the committed ones.

## TERM-4: CONFIRMED (low)
`TerminalHub.cs:190-198`: a failed close transaction is only logged. The row keeps `ended_at = null`; `ExpireAsync` skips it (`Logic/Terminal/TerminalStore.cs:69`, `ended_at is not null`); `ReadRecording` sets `Open = record.EndedAt is null` (`Service/Terminal/TerminalServices.cs:177`); `RecordingPage` then shows "still open" and the Close button (`Pages/Terminal/RecordingPage.cs:38-41`), whose `not_found` redirects to the same page (`:28`). Only `CloseLeftOpenAsync` at the next start fixes it.
Fix: remember in the session that the close is not yet written, and let `SweepAsync` retry the close (frames plus `CloseAsync`) for such sessions before it forgets them after `EndedKept`. Test: a hub test where the close transaction fails once, then a sweep tick, then the row has `ended_at` set.

## TERM-5: CONFIRMED (low)
`TerminalHub.cs:24` compares only `Kind` and `Id`; `Logic/Stacks/Actor.cs:8` sets `Id = caller.Name` (the person's name, `base/src/Base.Service/Caller.cs:26`) and puts `Client` in `Chat`. So two AI clients or chats of one person share sessions (send, read, close, resume on open). This contradicts decision 77 ("An AI reads and writes only its own sessions") and the tool texts ("a terminal you opened").
Fix: for kind `ai`, compare `Chat` too in `Same`; or, if sharing is wanted, say so in decision 77 and the tool texts. Test: a hub test with two AI actors of the same name and different `Chat`, asserting the second gets `not_found` on send and a new session on open.

## TERM-6: REFUTED
`Integrations/Docker/ExecStream.cs:36-40`: `WriteAsync` catches `IOException`, `ObjectDisposedException` and `SocketException` and rethrows them all as `IOException`, which `SendAsync` (`TerminalHub.cs:120`) turns into `ended`. A write racing the dispose in `EndAsync` therefore answers `terminal_ended`, not 500. The only uncaught cancellation is the caller's own request token, which is correct.

## TERM-7: CONFIRMED (low)
`Logic/Terminal/TerminalRules.cs:88-108`: anything but `[` or `]` after ESC returns `at + 1`, so for `ESC ( B` the loop continues at `B` and prints it. `tput sgr0` on xterm-like terminals emits `ESC ( B ESC [ m`. DCS/APC/PM (`ESC P`, `ESC _`, `ESC ^`) are also not skipped, so their payload shows as text.
Fix: in `SkipEscape`, for next in `( ) * + - . / # % space` return `at + 2` (bounded by length); treat `P`, `_`, `^` (and `X`) like `]` up to `ESC \`. Test: `Plain("a\u001b(B\u001b[mb") == "ab"` and a DCS case in the rules tests.

## TERM-8: CONFIRMED (low)
`Service/Terminal/TerminalServices.cs:104-108`: `max = TextMax` bytes is passed to `TerminalBuffer.Read`, and the slice is decoded with `Encoding.UTF8.GetString` and then `Plain`, so a cut inside a multibyte character gives U+FFFD and a cut inside an escape leaves its tail as text for the next read. Note: the same happens without the cap when a read ends at the live buffer end mid-sequence (the engine's 8 KiB chunks), so the fix should not depend on `max` being reached.
Fix: in text mode, before decoding, move the end back to the start of an incomplete UTF-8 sequence or an unterminated ESC sequence at the end of the slice, and return that as `Next`. Test: a service or rules test with a buffer cut inside `é` and inside `ESC [ 0 m`, asserting no U+FFFD and no `[0m` across two reads.

## TERM-9: CONFIRMED (low)
`Pages/Terminal/TerminalPage.js:236-243`: the bar has Esc, Tab, Ctrl+C, Up, Down, Close. Ctrl combinations and Left/Right are handled only from a hardware keyboard (`:426-438`, `e.ctrlKey`, `ArrowLeft`), which a phone keyboard does not send.
Fix: add a sticky "Ctrl" button (next typed letter sent as `charCode & 0x1f`) and Left/Right buttons (`\x1b[D`/`\x1b[C`, or `\x1bOD`/`\x1bOC` under `appCursor`), with their words in both languages. Check by looking at the page at 375 px.

## TERM-10: CONFIRMED (low)
`TerminalHub.cs:13-14` and decision 77 (`docs/DECISIONS.md:84`) say protected containers are refused "for a person and an AI alike"; decision 100 (`docs/DECISIONS.md:116`) opens a core container's terminal to a person, and `OpenAsync` passes `who.Kind == "person"` (`TerminalHub.cs:55`). `Texts/tools.en.txt` (`open_terminal`) says "Everything you type and everything shown is recorded", but `RecordInput` keeps only the size (`TerminalSession.cs:66-73`).
Fix: update the hub summary, add "changed by decision 100" to decision 77, and change the `open_terminal` text (both languages) to "everything shown is recorded, what you type only by its size". No test; a docs change.

## TERM-11: CONFIRMED (low)
`Service/Machine/ReadLoad.cs:42`: `ReadMergedLogs` has neither `[Tool]` nor `[NoTool]`, while its siblings carry `[NoTool("a log may hold a secret that a program printed")]` (`ReadLoad.cs:31`, `Service/Machine/LogDownload.cs:21`). Not a hole today (not a tool without the attribute).
Fix: add the same `[NoTool(...)]` line above the class. Check with `check-app.sh`.

## TERM-12: CONFIRMED (low)
`TerminalStore.CountFramesAsync` (`Logic/Terminal/TerminalStore.cs:64`) has no caller in `src` or `tests`; `TerminalRules.Reasons` (`TerminalRules.cs:32`) is referenced only in a doc `cref` (`TerminalSession.cs:31`); `RecordingView`'s summary (`TerminalServices.cs:159`) promises "the number of frames" that the record does not hold.
Fix: remove `CountFramesAsync` (or use it in a store test), either remove `Reasons` and the cref or use it (e.g. a test that every reason the hub writes is in it), and drop "and the number of frames" from the summary.
