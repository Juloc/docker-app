using Base.Core;
using Base.Data;
using Base.Web;
using Base.Web.Files;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Base.Paperless;

internal sealed record PaperlessJob(Guid Person, string Kind, int Step);

/// <summary>
/// The job of one search of one person (decision 916). A run looks at what was changed since the last full run, in the order of the id, and hands the new documents to the app's consumer; a job takes a bounded batch
/// (<see cref="Batch"/> documents or <see cref="PaperlessOptions.BatchLimit"/>) and queues the next one, so a first import never holds the app's other jobs for long. The place in the run is stored after every document, so a restart goes on where it was.
/// One job at a time works on a search, across processes (an advisory lock), and every write names the job's claim and the connection it opened, so a job that comes late changes nothing.
/// </summary>
internal sealed class PaperlessRunner : IJobHandler
{
    public const string JobKind = "paperless.run";
    public const int Batch = 10, MaxTake = 3, PageSize = 50;

    private static readonly TimeSpan Later = TimeSpan.FromMinutes(1);

    private readonly PaperlessOptions _options;
    private readonly PaperlessStore _store;
    private readonly PaperlessAccess _access;
    private readonly IPaperlessSource _source;
    private readonly Dictionary<string, IPaperlessConsumer> _consumers;
    private readonly FileSaver _files;
    private readonly Jobs _jobs;
    private readonly TimeProvider _time;
    private readonly ILogger<PaperlessRunner> _log;

    public PaperlessRunner(PaperlessOptions options, PaperlessStore store, PaperlessAccess access, IPaperlessSource source, IEnumerable<IPaperlessConsumer> consumers, FileSaver files, Jobs jobs, TimeProvider time, ILogger<PaperlessRunner> log)
    {
        (_options, _store, _access, _source, _files, _jobs, _time, _log) = (options, store, access, source, files, jobs, time, log);
        _consumers = consumers.ToDictionary(c => c.Kind, StringComparer.Ordinal);
        if (options.Kinds.FirstOrDefault(k => !_consumers.ContainsKey(k.Id)) is { } lonely) throw new InvalidOperationException($"The Paperless kind '{lonely.Id}' has no IPaperlessConsumer.");
    }

    string IJobHandler.Kind => JobKind;

    /// <summary>Longer than a batch and its last document together.</summary>
    public TimeSpan Lease => TimeSpan.FromMinutes(25);

    internal static string Key(Guid person, string kind, string slot) => $"{person:N}.{kind}.{slot}";

    internal static ValueTask<bool> QueueAsync(Jobs jobs, SqlTx tx, Guid person, string kind, string slot, int step, CancellationToken ct, DateTimeOffset? after = null) =>
        jobs.QueueAsync(tx, JobKind, Key(person, kind, slot), new PaperlessJob(person, kind, step), after, ct);

    /// <summary>What one job writes with: whose search, its claim on the run and the connection it opened.</summary>
    private sealed record Run(Guid Person, string Kind, Guid Id, Guid Connection = default, PaperlessTarget? Target = null, string Text = "");

    public async Task RunAsync(JobContext job, CancellationToken ct)
    {
        if (job.PayloadAs<PaperlessJob>() is not { } asked || _options.Find(asked.Kind) is null || !await _access.MayAsync(asked.Person, ct)) return;

        await using var held = await _store.Data.OpenConnectionAsync(ct);
        var name = $"paperless:{asked.Person}:{asked.Kind}";
        if (!await LockAsync(held, "select pg_try_advisory_lock(hashtextextended($1, 0))", name, ct))
        {
            // another job works on this search: what was asked for is looked at again a little later
            await QueueNextAsync(asked, "later", _time.GetUtcNow() + Later, ct);
            return;
        }
        try { await RunHeldAsync(asked, ct); }
        finally { await LockAsync(held, "select pg_advisory_unlock(hashtextextended($1, 0))", name, CancellationToken.None); }
    }

    private static async Task<bool> LockAsync(NpgsqlConnection held, string sql, string name, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, held) { Parameters = { new NpgsqlParameter { Value = name } } };
        return await command.ExecuteScalarAsync(ct) is true;
    }

    private async Task QueueNextAsync(PaperlessJob job, string slot, DateTimeOffset? after, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(_store.Data, ct);
        await QueueAsync(_jobs, tx, job.Person, job.Kind, slot + (job.Step % 2), job.Step + 1, ct, after);
        await tx.CommitAsync(ct);
    }

    private async Task RunHeldAsync(PaperlessJob job, CancellationToken ct)
    {
        var started = _time.GetUtcNow();
        var run = new Run(job.Person, job.Kind, Guid.NewGuid());
        if (await _store.ClaimAsync(run.Person, run.Kind, run.Id, started, ct) is not { } search) return;
        var open = await _store.OpenAsync(run.Person, ct);
        if (!open.Ok) { await FailedAsync(run, open.Error!.Code, ct); return; }
        run = run with { Connection = open.Value.Connection, Target = open.Value.Target, Text = search.Text };
        var target = open.Value.Target;

        var handled = 0;
        bool Full() => handled >= Batch || (handled > 0 && _time.GetUtcNow() - started >= _options.BatchLimit);

        // first what waits (tried again after an earlier run, or asked for by the person): it needs no pattern
        foreach (var waiting in await _store.PendingAsync(run.Person, run.Kind, search.RunStarted!.Value, Batch, ct))
        {
            if (!await TakeAsync(run, null, waiting, cursor: null, ct)) return;
            handled++;
            if (Full()) break;
        }
        if (Full()) { await QueueNextAsync(job, "more", null, ct); return; }

        IReadOnlyList<long> types = [];
        if (search.Pattern.Length > 0)
        {
            var names = await _source.NamesAsync(target, PaperlessNameKind.DocumentTypes, ct);
            if (!names.Ok) { await FailedAsync(run, names.Error!.Code, ct); return; }
            var matched = PaperlessPatterns.Match(search.Pattern, names.Value);
            if (!matched.Ok) { await FailedAsync(run, matched.Error!.Code, ct); return; }
            types = matched.Value;
            // no type, no search: without a filter every document would match. The place is kept
            if (types.Count == 0) { await NothingAsync(run, ct); return; }
        }

        if (!search.RunPrepared)
        {
            // the newest change of all, taken before the run looks: whatever changes during the run is newer and belongs to the next one
            var newest = await _source.ListAsync(target, new PaperlessQuery(PageSize: 1) { NewestChangedFirst = true }, 1, ct);
            if (!newest.Ok) { await FailedAsync(run, newest.Error!.Code, ct); return; }
            var horizon = newest.Value.Items.Count > 0 ? newest.Value.Items[0].Modified : null;
            await WriteAsync(run, """
                run_prepared = true, run_horizon = $5, cursor_types = $6, cursor_modified = case when cursor_types = $6 then cursor_modified else null end
                """, ct, horizon, string.Join(',', types));
            if (await _store.SearchAsync(run.Person, run.Kind, ct) is not { } prepared) return;
            search = prepared;
        }

        var cursor = search.CursorId;
        for (var page = 1; !Full();)
        {
            var found = await _source.ListAsync(target, new PaperlessQuery(search.Text.Length > 0 ? search.Text : null, types, cursor, search.CursorModified, PageSize), page, ct);
            if (!found.Ok) { await FailedAsync(run, found.Error!.Code, ct); return; }
            var fresh = found.Value.Items.Where(i => i.Id > cursor).OrderBy(i => i.Id).ToList();
            if (fresh.Count == 0)
            {
                // a server that ignores "id after" sends old pages: go on to the next one
                if (found.Value.NextPage is { } next) { page = next; continue; }
                await FinishAsync(run, ct);
                return;
            }
            foreach (var item in fresh)
            {
                if (Full()) break;
                var record = await _store.RecordAsync(run.Person, run.Kind, item.Id, ct);
                // taken and rejected never come again, waiting ones are handled above; a failed one comes once more when it changed
                if (record is not null && !(record.State == "failed" && item.Modified > record.Modified))
                {
                    if (!await AdvanceAsync(run, item.Id, ct)) return;
                }
                else
                {
                    if (!await TakeAsync(run, item, record is null ? null : record with { Tries = 0 }, item.Id, ct)) return;
                    handled++;
                }
                cursor = item.Id;
            }
            page = 1;
        }

        await QueueNextAsync(job, "more", null, ct);
    }

    /// <summary>
    /// Hands one document over and records what became of it, within its own time limit. False: the run stops (the Paperless is not usable, or the run or its connection is no longer this job's).
    /// </summary>
    private async Task<bool> TakeAsync(Run run, PaperlessSummary? listed, PaperlessRecord? record, long? cursor, CancellationToken ct)
    {
        var id = listed?.Id ?? record!.Id;
        var summary = listed;
        PaperlessVerdict verdict;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_options.DocumentLimit);
        try
        {
            var document = await _source.GetAsync(run.Target!, id, limit.Token);
            if (!document.Ok)
            {
                var code = document.Error!.Code;
                // the Paperless or only this document? One cheap call tells. A wish to slow down is always the Paperless
                if (PaperlessCodes.Stops(code) && (code == PaperlessCodes.RateLimited || !(await _source.TestAsync(run.Target!, ct)).Ok))
                {
                    await FailedAsync(run, code, ct);
                    return false;
                }
                verdict = PaperlessVerdict.Again(code);
            }
            else
            {
                summary = document.Value.Summary;
                // the text filter once more, on what came: a server that does not know the filter must not hand everything over. A document the person asked for again is not filtered
                if (listed is not null && run.Text.Length > 0 && !summary.Title.Contains(run.Text, StringComparison.OrdinalIgnoreCase)
                    && document.Value.Content?.Contains(run.Text, StringComparison.OrdinalIgnoreCase) != true)
                    return await AdvanceAsync(run, id, ct);
                var find = new PaperlessFind(_source, run.Target!, _files, run.Person, run.Kind, document.Value, limit.Token);
                try
                {
                    var taking = _consumers[run.Kind].TakeAsync(find, limit.Token);
                    // a consumer that does not watch its token is left behind; its late failure is read here
                    _ = taking.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                    verdict = await taking.WaitAsync(limit.Token);
                }
                catch (Exception e) when (!limit.IsCancellationRequested)
                {
                    _log.LogWarning("The Paperless consumer of {Kind} failed: {Error}", run.Kind, e.GetType().Name);
                    verdict = PaperlessVerdict.Again(PaperlessCodes.ConsumerFailed);
                }
                finally { find.Close(); }
            }
        }
        // the document's own time is over; a stop of the server writes nothing
        catch (Exception) when (limit.IsCancellationRequested && !ct.IsCancellationRequested) { verdict = PaperlessVerdict.Again(PaperlessCodes.TooSlow); }
        ct.ThrowIfCancellationRequested();

        var tries = (record?.Tries ?? 0) + (verdict.Outcome == PaperlessOutcome.Again ? 1 : 0);
        var state = verdict.Outcome switch
        {
            PaperlessOutcome.Taken => "taken",
            PaperlessOutcome.Rejected => "rejected",
            _ when tries >= MaxTake => "failed",
            _ => "again",
        };
        var written = new PaperlessRecord(id, state, tries, summary?.Title ?? record?.Title ?? "", summary?.Created ?? record?.Created, summary?.Modified ?? record?.Modified);

        await using var tx = await SqlTx.BeginAsync(_store.Data, ct);
        if (!await PaperlessStore.SaveRecordAsync(tx, run.Person, run.Kind, run.Id, run.Connection, written, verdict.Outcome == PaperlessOutcome.Again ? Clean(verdict.Code) : null, _time.GetUtcNow(), ct)) return false;
        var alive = await tx.ExecAsync("update paperless_searches set cursor_id = greatest(cursor_id, $3), run_new = run_new + $4 where user_id = $1 and kind = $2 and enabled",
            ct, run.Person, run.Kind, cursor ?? 0, verdict.Outcome == PaperlessOutcome.Taken ? 1 : 0) == 1;
        await tx.CommitAsync(ct);
        return alive;
    }

    /// <summary>A code of the app is kept only in the shape of a text key, so nothing else (an address, a token) can get into a column or a page.</summary>
    private static string Clean(string? code) =>
        code is { Length: > 0 and <= 60 } && code.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '_') ? code : PaperlessCodes.Failed;

    private async Task<bool> AdvanceAsync(Run run, long id, CancellationToken ct) => await WriteAsync(run, "cursor_id = greatest(cursor_id, $5)", ct, id) == 1;

    private Task<int> FinishAsync(Run run, CancellationToken ct) => WriteAsync(run, """
        cursor_modified = coalesce(run_horizon, cursor_modified), cursor_id = 0, run_started = null, run_horizon = null, run_id = null,
        last_run_at = $5, last_new = run_new, run_new = 0, last_error = null
        """, ct, _time.GetUtcNow());

    private Task<int> NothingAsync(Run run, CancellationToken ct) =>
        WriteAsync(run, "run_started = null, run_horizon = null, run_id = null, cursor_id = 0, last_run_at = $5, last_new = run_new, run_new = 0, last_error = null", ct, _time.GetUtcNow());

    /// <summary>The run stops with a code; its place is kept and the next run goes on.</summary>
    private Task<int> FailedAsync(Run run, string code, CancellationToken ct) => WriteAsync(run, "last_run_at = $5, last_error = $6", ct, _time.GetUtcNow(), code);

    /// <summary>A write of the run's own row: only while this job holds the run and the connection it opened (none before it is opened) still stands. The values are $5 and up.</summary>
    private Task<int> WriteAsync(Run run, string set, CancellationToken ct, params object?[] values) => _store.Data.ExecAsync($"""
        update paperless_searches set {set}
        where user_id = $1 and kind = $2 and run_id = $3 and enabled
          and ($4::uuid is null or exists (select 1 from paperless_connections c where c.user_id = $1 and c.id = $4))
        """, ct, [run.Person, run.Kind, run.Id, run.Target is null ? null : run.Connection, .. values]);
}
