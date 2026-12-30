using System.Collections.Concurrent;
using System.Text;
using Base.Data;
using Base.Web;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Terminal;

/// <summary>
/// The terminals that are open (slice 9, decision 77): THE one place that opens, feeds, reads, resizes and ends one. A terminal is a shell in a running container, attached through the engine (<see cref="DockerAccess.OpenTerminalAsync"/>:
/// protected containers and the app's own project are refused there, for a person and for an AI alike). The rules: one session for each owner and container (a second open gets the same one back), at most <see cref="TerminalLimits.MaxSessions"/>
/// in all, one that nobody types in for <see cref="TerminalLimits.Idle"/> or that lives <see cref="TerminalLimits.MaxAge"/> is closed by <see cref="SweepAsync"/>. The output is kept in a bounded buffer for readers that come late, told to the live
/// stream (<c>/api/live/terminal/{id}</c>: event <c>out</c> with the offset and the bytes, event <c>end</c>), and recorded (<see cref="TerminalStore"/>: output as bytes, input as sizes). An owner is a person or an AI (<see cref="Actor"/>): an AI
/// reads and writes only the sessions it opened; a person in the browser may also watch and close any. Everything that touches the clock takes it from the <see cref="TimeProvider"/> (CODE-05).
/// </summary>
public sealed class TerminalHub(DockerAccess docker, TerminalStore store, NpgsqlDataSource db, LiveHub live, TimeProvider time, ILogger<TerminalHub> log)
{
    private readonly ConcurrentDictionary<string, TerminalSession> _sessions = new();
    private readonly SemaphoreSlim _opening = new(1, 1);

    // an AI is the same owner only with the same client of the same token: another client of the same person has its own terminals (it gets not_found for these)
    private static bool Same(Actor a, Actor b) => a.Kind == b.Kind && a.Id == b.Id && (a.Kind != "ai" || a.Chat == b.Chat);

    /// <summary>The stack of the container a session runs in (null when it has none or there is no such session); for the hiding of secrets in what a tool reads.</summary>
    public string? StackOf(string id) => Find(id)?.Stack;

    // ---- what is there

    /// <summary>The sessions that are open on one container (the page tells an AI's to the person), or on every container.</summary>
    public IReadOnlyList<TerminalInfo> Sessions(string? container = null) =>
        [.. _sessions.Values.Where(s => !s.IsEnded && (container is null || s.Container == container)).OrderBy(s => s.Started).Select(s => Info(s))];

    public int Open => _sessions.Values.Count(s => !s.IsEnded);

    private static TerminalInfo Info(TerminalSession s, bool resumed = false) => new(s.Key, s.Container, s.Stack, s.Owner, s.Started, s.IsEnded, s.Reason, resumed);

    private TerminalSession? Find(string id) => TerminalRules.IsId(id) && _sessions.TryGetValue(id, out var s) ? s : null;

    // ---- open

    /// <summary>
    /// Opens a terminal in a container for an owner, or gives back the one the owner has there already. The answer is the session, or a code: <c>limit</c> (too many are open), <c>audit</c> (the note of it could not be written, so it did not
    /// open), and the codes of <see cref="DockerAccess.OpenTerminalAsync"/> (<c>protected</c>, <c>not_running</c>, <c>not_found</c>, <c>self_unknown</c>, ...).
    /// </summary>
    public async Task<(TerminalInfo? Info, string? Code)> OpenAsync(Actor who, string container, TerminalLimits limits, CancellationToken ct)
    {
        await _opening.WaitAsync(ct);
        try
        {
            if (_sessions.Values.FirstOrDefault(s => !s.IsEnded && s.Container == container && Same(s.Owner, who)) is { } own)
            {
                own.Touch(time.GetUtcNow());
                return (Info(own, resumed: true), null);
            }
            if (Open >= limits.MaxSessions) return (null, "limit");
            var opened = await docker.OpenTerminalAsync(container, ct, who.Kind == "person");
            if (!opened.Ok) return (null, opened.Code);
            var o = opened.Value!;
            var now = time.GetUtcNow();
            var session = new TerminalSession(Base.Core.Ids.New(), o.Name, o.ContainerId, o.Stack, who, o.ExecId, o.Stream, now, limits);
            try
            {
                await using var tx = await SqlTx.BeginAsync(db, ct);
                await store.OpenAsync(tx, session.Id, session.Container, session.Stack, who, now, now + limits.MaxAge + TimeSpan.FromDays(limits.KeepDays), ct);
                await tx.CommitAsync(ct);
            }
            catch (Exception e) when (e is NpgsqlException or InvalidOperationException)
            {
                log.LogWarning(e, "A terminal was not opened: its note could not be written");
                await o.Stream.DisposeAsync();
                return (null, "audit");
            }
            _sessions[session.Key] = session;
            session.Reader = Task.Run(() => ReadLoopAsync(session));
            return (Info(session), null);
        }
        finally { _opening.Release(); }
    }

    /// <summary>What the program writes goes to the buffer, the recording and the live stream, until it ends or the session is closed.</summary>
    private async Task ReadLoopAsync(TerminalSession s)
    {
        var buffer = new byte[TerminalRules.ReadChunk];
        try
        {
            while (true)
            {
                var n = await s.Stream.ReadAsync(buffer, s.Stop.Token);
                if (n == 0) break;
                var offset = s.Buffer.End;
                s.Buffer.Append(buffer.AsSpan(0, n));
                s.RecordOutput(time.GetUtcNow(), buffer.AsSpan(0, n));
                live.Publish(LiveNames.TerminalTopic(s.Key), "out", offset.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + Convert.ToBase64String(buffer.AsSpan(0, n)));
                s.Signal();
                if (s.PendingBytes >= 16 * 1024) await FlushAsync(s);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { log.LogWarning(e, "A terminal's output stopped"); }
        await FinishAsync(s, "ended");
    }

    // ---- feed, read, resize

    /// <summary>Sends keys to the program. The owner only; a session that ended is <c>ended</c>, one that is not the caller's is <c>not_found</c>, a text over <see cref="TerminalRules.MaxInput"/> bytes is <c>too_long</c>.</summary>
    public async Task<string?> SendAsync(string id, Actor who, string data, CancellationToken ct)
    {
        if (Find(id) is not { } s || !Same(s.Owner, who)) return "not_found";
        if (s.IsEnded) return "ended";
        var bytes = Encoding.UTF8.GetBytes(data);
        if (bytes.Length is 0 or > TerminalRules.MaxInput) return bytes.Length == 0 ? null : "too_long";
        await s.WriteGate.WaitAsync(ct);
        try
        {
            await s.Stream.WriteAsync(bytes, ct);
            var now = time.GetUtcNow();
            s.Touch(now);
            s.RecordInput(now, bytes.Length);
            return null;
        }
        catch (IOException) { return "ended"; }
        finally { s.WriteGate.Release(); }
    }

    /// <summary>Makes the program's screen this big. The owner only. Not a sign of life: a tab that nobody types in does not keep a session open by resizing.</summary>
    public async Task<string?> ResizeAsync(string id, Actor who, int rows, int cols, CancellationToken ct)
    {
        if (Find(id) is not { } s || !Same(s.Owner, who)) return "not_found";
        if (s.IsEnded) return "ended";
        var reply = await docker.ResizeTerminalAsync(s.ExecId, rows, cols, ct);
        return reply.Ok ? null : reply.Code;
    }

    /// <summary>
    /// What the program wrote from an offset on. <paramref name="owner"/> is the caller when it may use the session (it counts as a sign of life); <paramref name="anyOwner"/> lets a person in the browser watch a session that is not theirs
    /// (an AI's), read only. With <paramref name="wait"/> a read that finds nothing new waits up to that long for something, or for the end.
    /// </summary>
    public async Task<TerminalOutput?> ReadAsync(string id, Actor who, bool anyOwner, long from, TimeSpan wait, int max, CancellationToken ct)
    {
        if (Find(id) is not { } s) return null;
        var mine = Same(s.Owner, who);
        if (!mine && !anyOwner) return null;
        if (mine) s.Touch(time.GetUtcNow());
        if (wait > TimeSpan.Zero && s.Buffer.End <= from && !s.IsClosed)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(wait);
            var changed = s.Changed;
            if (s.Buffer.End <= from && !s.IsClosed)
            {
                try { await changed.WaitAsync(limit.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            }
        }
        var closed = s.IsClosed;                                   // asked before the buffer is read: a closed session has all its output in it
        var (bytes, begin, next) = s.Buffer.Read(from, max);
        return new TerminalOutput(bytes, begin, next, begin > from, closed, closed ? s.Reason : null, closed ? s.Exit : null);
    }

    // ---- end

    /// <summary>Closes a session: by its owner, or (<paramref name="anyOwner"/>) by a person in the browser. Waits until the recording is written. False when there is no such open session for the caller.</summary>
    public async Task<bool> CloseAsync(string id, Actor who, bool anyOwner, CancellationToken ct)
    {
        if (Find(id) is not { } s || s.IsEnded || !anyOwner && !Same(s.Owner, who)) return false;
        await EndAsync(s, "closed");
        return true;
    }

    private async Task EndAsync(TerminalSession s, string reason)
    {
        if (!s.TryFinish(reason)) { await s.Reader; return; }
        await s.Stop.CancelAsync();
        await s.Stream.DisposeAsync();
        await s.Reader;                                            // the loop ends and writes the recording
    }

    /// <summary>The end of a session, always run by its read loop: the exit code (when the program ended by itself), the recording's last frames, the row and the history line, the word to the stream. Once.</summary>
    private async Task FinishAsync(TerminalSession s, string readerReason)
    {
        s.TryFinish(readerReason);
        var reason = s.Reason ?? readerReason;
        try { await s.Stream.DisposeAsync(); } catch (Exception e) when (e is IOException or ObjectDisposedException) { }
        if (reason == "ended")
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try { if (await docker.ExecStateAsync(s.ExecId, limit.Token) is { Ok: true, Value: { Running: false } state }) s.Exit = state.ExitCode; }
            catch (OperationCanceledException) { }
        }
        var now = time.GetUtcNow();
        s.Ended = now;
        try
        {
            await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
            var (first, frames) = s.TakePending();
            await store.AddFramesAsync(tx, s.Id, first, frames, CancellationToken.None);
            await store.CloseAsync(tx, s.Id, s.Owner, s.Container, s.Stack, reason, s.Exit, s.InputBytes, s.OutputBytes, s.Truncated, now, TimeSpan.FromDays(s.Limits.KeepDays), CancellationToken.None);
            await tx.CommitAsync(CancellationToken.None);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException) { log.LogWarning(e, "The end of a terminal could not be written"); }
        s.MarkClosed();
        live.Publish(LiveNames.TerminalTopic(s.Key), "end", reason);
        s.Signal();
    }

    private async Task FlushAsync(TerminalSession s)
    {
        if (!s.HasPending) return;
        var (first, frames) = s.TakePending();
        try
        {
            await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
            await store.AddFramesAsync(tx, s.Id, first, frames, CancellationToken.None);
            await tx.CommitAsync(CancellationToken.None);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException)
        {
            s.Restore(first, frames);
            log.LogWarning(e, "A terminal's recording could not be written yet");
        }
    }

    /// <summary>
    /// The look of the limits, run every few seconds by <see cref="TerminalWatcher"/> (and by a test, which holds the clock): a session nobody has typed in or read for the idle time is closed (<c>idle</c>), one older than its longest life
    /// (<c>too_long</c>); what waits to be recorded is written; a session that ended long ago is forgotten; the recordings whose days are over are taken away.
    /// </summary>
    public async Task SweepAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        foreach (var s in _sessions.Values.ToArray())
        {
            if (s.IsEnded)
            {
                if (s.Ended is { } ended && now - ended >= TerminalRules.EndedKept) _sessions.TryRemove(s.Key, out _);
                continue;
            }
            if (now - s.LastActive >= s.Limits.Idle) await EndAsync(s, "idle");
            else if (now - s.Started >= s.Limits.MaxAge) await EndAsync(s, "too_long");
            else await FlushAsync(s);
        }
        try
        {
            await using var tx = await SqlTx.BeginAsync(db, ct);
            var gone = await store.ExpireAsync(tx, now, ct);
            await tx.CommitAsync(ct);
            if (gone > 0) log.LogInformation("{Count} terminal recordings whose time was over were removed", gone);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException) { log.LogWarning(e, "The old terminal recordings could not be removed"); }
    }

    /// <summary>
    /// The person's access ended (C-32): every open terminal of theirs, and of an AI that acts as them, is cut at once. An open that is under way is waited for, so it is cut too. The end of the recording is written by the session's own loop,
    /// which is not waited for: the caller holds a transaction.
    /// </summary>
    public async Task EndOfAsync(string person, CancellationToken ct)
    {
        await _opening.WaitAsync(ct);
        try
        {
            foreach (var s in _sessions.Values.Where(s => !s.IsEnded && s.Owner.Id == person).ToArray())
            {
                if (!s.TryFinish("closed")) continue;
                await s.Stop.CancelAsync();
                await s.Stream.DisposeAsync();
            }
        }
        finally { _opening.Release(); }
    }

    /// <summary>The app stops: every open session ends with the word <c>shutdown</c> and its recording is written. A session that a crash left open is marked <c>lost</c> at the next start (<see cref="TerminalStore.CloseLeftOpenAsync"/>).</summary>
    public async Task CloseAllAsync()
    {
        foreach (var s in _sessions.Values.Where(s => !s.IsEnded).ToArray()) await EndAsync(s, "shutdown");
    }

    /// <summary>At the start: what a crash left open ended with it.</summary>
    public async Task MarkLostAsync(TerminalLimits limits, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(db, ct);
        await store.CloseLeftOpenAsync(tx, time.GetUtcNow(), TimeSpan.FromDays(limits.KeepDays), ct);
        await tx.CommitAsync(ct);
    }
}
