using System.Collections.Concurrent;
using System.Security.Cryptography;
using Base.Data;
using Base.Service;
using Base.Web;
using Base.Web.Settings;
using DockerApp.Actions;
using DockerApp.Machine;
using DockerApp.Stacks;
using DockerApp.History;
using Npgsql;

namespace DockerApp.Updates;

/// <summary>
/// Runs updates, for a person's click and for the window (slice 6, decision 74): a run is one stack after the other, each by <see cref="UpdateDesk"/>, kept in memory for an hour for its page; one run at a time. <see cref="TickAsync"/> is the window's whole
/// mind, called by the worker every minute: it makes the check when the setting's hours are over, and when the window is open (the days, the start hour and the length of the settings, in the installation's time zone) it runs every stack that has something
/// ready, once, then asks for ONE core update a night (decision 63): never while JulOS is in use or does not say that it is not (no word counts as in use), and not again on a day it already decided. A stack whose update failed and was taken back is held
/// for three days (<see cref="UpdateStore"/>; for a core stack the mark is written when the core program answers <c>put_back</c>, <c>needs_person</c> or <c>refused</c>), a code that did nothing (<see cref="UpdateRules.Transient"/>) is tried again ten minutes later.
/// </summary>
public sealed class UpdateRunner(UpdateDesk desk, UpdateScanner scanner, UpdateStore store, StackStore stacks, NpgsqlDataSource db, CoreRequests core, SettingsStore settings, Zones zones, JobHistory history, LiveHub hub, TimeProvider time, ILogger<UpdateRunner> log, IHostApplicationLifetime lifetime)
{
    private const int KeepRuns = 10, MaxStacks = 50;
    private static readonly TimeSpan KeepFor = TimeSpan.FromHours(1), RetryAfter = TimeSpan.FromMinutes(10);
    public static readonly string[] StepKeys = ["copy", "update", "check"];

    private sealed class Run
    {
        public required string Id, Person;
        public required bool Window;
        public required DateTimeOffset Started;
        public readonly object Gate = new();
        public required List<UpdateItem> Items;
        public DateTimeOffset? Finished;
        public IReadOnlyDictionary<string, IReadOnlyList<UpdateCandidate>>? Planned;

        public UpdateRunView View() { lock (Gate) return new UpdateRunView(Id, Person, Window, [.. Items], Started, Finished); }
    }

    private readonly ConcurrentDictionary<string, Run> _runs = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _retry = new();
    private readonly object _start = new();
    private DateOnly? _coreDay;

    public UpdateRunView? Find(string id) => _runs.TryGetValue(id, out var run) ? run.View() : null;

    public UpdateRunView? Running => _runs.Values.Select(r => r.View()).FirstOrDefault(v => !v.Done);

    /// <summary>The run that goes on, else the newest one that is still kept.</summary>
    public UpdateRunView? Latest => Running ?? _runs.Values.Select(r => r.View()).OrderByDescending(v => v.Started).FirstOrDefault();

    /// <summary>Starts a run of these stacks: its id, or <c>bad_value</c>, <c>busy</c> (one run at a time) or <c>nothing_to_do</c>.</summary>
    public (string? Id, string? Code) Start(Actor actor, string? address, IReadOnlyList<string> stacks, bool window, IReadOnlyDictionary<string, IReadOnlyList<UpdateCandidate>>? planned = null)
    {
        if (stacks.Count is 0 or > MaxStacks || stacks.Any(s => !StackNames.IsValid(s)) || stacks.Distinct().Count() != stacks.Count) return (null, "bad_value");
        Run run;
        lock (_start)
        {
            if (Running is not null) return (null, "busy");
            run = new Run
            {
                Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(), Person = actor.Id, Window = window, Started = time.GetUtcNow(), Planned = planned,
                Items = [.. stacks.Select(s => new UpdateItem(s, s, StepState.Wait, null, [.. StepKeys.Select(k => new StepView(k, StepState.Wait, ""))]))],
            };
            _runs[run.Id] = run;
        }
        Forget();
        _ = Task.Run(() => RunAsync(run, actor, address));
        _ = Task.Run(() => HeartbeatAsync(run));
        return (run.Id, null);
    }

    private async Task RunAsync(Run run, Actor actor, string? address)
    {
        var stop = lifetime.ApplicationStopping;
        try
        {
            for (var i = 0; i < run.Items.Count; i++)
            {
                var item = run.Items[i];
                await scanner.IdleAsync(stop);          // the check that follows a finished stack holds stacks in turn
                Set(run, i, item with { State = StepState.Run });
                var outcome = await desk.UpdateStackAsync(actor, address, item.Stack, run.Window, (key, state, detail) => Step(run, i, key, state, detail), stop, run.Planned?.GetValueOrDefault(item.Stack));
                if (outcome.Transient) _retry[item.Stack] = time.GetUtcNow() + RetryAfter;
                lock (run.Gate) item = run.Items[i];
                Set(run, i, item with { State = outcome.Ok ? StepState.Done : StepState.Failed, Code = outcome.Ok ? null : outcome.Code });
            }
        }
        catch (OperationCanceledException) { Cut(run, "cancelled"); }
        catch (Exception e)
        {
            log.LogWarning(e, "A run of updates failed");
            Cut(run, "failed");
        }
        lock (run.Gate) run.Finished = time.GetUtcNow();
        Tell(run);
    }

    private static void Cut(Run run, string code)
    {
        lock (run.Gate)
            for (var i = 0; i < run.Items.Count; i++)
                if (run.Items[i].State is StepState.Wait or StepState.Run) run.Items[i] = run.Items[i] with { State = StepState.Failed, Code = code };
    }

    private void Step(Run run, int index, string key, StepState state, string detail)
    {
        lock (run.Gate)
        {
            var item = run.Items[index];
            var steps = item.Steps.ToList();
            var at = steps.FindIndex(s => s.Key == key);
            if (at < 0) steps.Add(new StepView(key, state, detail)); else steps[at] = new StepView(key, state, detail);
            run.Items[index] = item with { Steps = steps };
        }
        Tell(run);
    }

    private void Set(Run run, int index, UpdateItem item)
    {
        lock (run.Gate) run.Items[index] = item;
        Tell(run);
    }

    private async Task HeartbeatAsync(Run run)
    {
        try
        {
            for (int beat = 0, after = 0; beat < 7200 && after < 4; beat++)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), lifetime.ApplicationStopping);
                Tell(run);
                if (run.View().Done) after++;
            }
        }
        catch (OperationCanceledException) { }
    }

    private void Tell(Run run) => hub.PublishRegion(LiveNames.UpdateTopic(run.Id), LiveNames.RegionUpdate);

    private void Forget()
    {
        foreach (var id in _runs.Values.Where(r => r.Finished is not null && time.GetUtcNow() - r.Started > KeepFor).Select(r => r.Id).ToList()) _runs.TryRemove(id, out _);
        foreach (var id in _runs.Values.Where(r => r.Finished is not null).OrderByDescending(r => r.Started).Skip(KeepRuns).Select(r => r.Id).ToList()) _runs.TryRemove(id, out _);
    }

    // ---- the window

    /// <summary>The window's look. Returns what it started, for the tests: the id of a run and the core stack it asked for.</summary>
    public async Task<(string? Run, string? Core)> TickAsync(CancellationToken ct)
    {
        var stored = await settings.GetInstanceAsync(ct);
        var window = UpdateRules.Read(stored);
        var now = time.GetUtcNow();
        if (scanner.Due(window.CheckHours)) await scanner.ScanAsync(false, ct);
        if (!window.On) return (null, null);
        var local = TimeZoneInfo.ConvertTime(now, zones.Default).DateTime;
        if (UpdateRules.WindowDay(local, window) is not { } day) return (null, null);
        if (Running is not null) return (null, null);
        if (scanner.Due(1)) await scanner.ScanAsync(false, ct);

        bool Held(UpdateCandidate c) => UpdateRules.Held(scanner.Failures, c, now);

        var candidates = scanner.Current.Candidates;
        // (decision 219) a stack that runs another version than stored is left to a person: nothing of it would roll out
        var apart = scanner.Current.Others.Where(r => r.State == "runs_other").Select(r => r.Candidate.Stack).Concat(scanner.Current.Held.Keys).ToHashSet(StringComparer.Ordinal);
        var due = candidates.Where(c => !c.Core && !apart.Contains(c.Stack)).Select(c => c.Stack).Distinct(StringComparer.Ordinal)
            .Where(s => UpdateRules.Together(UpdateDesk.Applicable(candidates, s, true), c => !Held(c)).Count > 0 && !(_retry.TryGetValue(s, out var again) && again > now)).Order(StringComparer.Ordinal).ToList();
        if (due.Count > 0)
        {
            var (id, _) = Start(UpdateDesk.Window, null, due, true);
            return (id, null);
        }
        return (null, await CoreAsync(day, candidates, Held, now, ct));
    }

    /// <summary>One core update a night: the stacks with a request that is answered are settled first; then, once for each day of the window, JulOS's use decides.</summary>
    private async Task<string?> CoreAsync(DateOnly day, IReadOnlyList<UpdateCandidate> candidates, Func<UpdateCandidate, bool> held, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var stack in candidates.Where(c => c.Core).Select(c => c.Stack).Distinct())
        {
            var answer = core.Of(stack);
            // an answer that is not "good" holds the target like a failed update of an ordinary stack, or the next night would ask for it again
            if (answer?.State is "put_back" or "needs_person" or "refused" && !await MarkAsync(stack, candidates, answer.State, now)) continue;
            core.Settle(stack, answer);
        }
        if (_coreDay == day) return null;
        var open = UpdateRules.Together(candidates, c => c is { Core: true, AutoUpdate: true, Major: false, MayRunFrom: null } && !held(c) && core.Of(c.Stack) is null);
        if (open.Count == 0) return null;
        // (decision 219) the core program is only asked while the list still fits the stored version
        Dictionary<string, string> composes;
        await using (var sql = new SqlScope(db)) composes = await stacks.CurrentComposesAsync(sql, ct);
        var next = UpdateRules.Fitting(open, composes).OrderBy(c => c.Stack, StringComparer.Ordinal).FirstOrDefault();
        if (next is null) return null;
        _coreDay = day;
        var line = await history.BeginAsync(UpdateDesk.Window, "update.core_request", next.Stack, next.From + " -> " + next.To);
        if (UpdateRules.JulosInUse(core.Activity(), now))
        {
            // decision 63: a core update waits for the next night while somebody uses JulOS, and while we do not know
            await history.EndAsync(line, "julos_in_use");
            return null;
        }
        var asked = core.Ask(next.Stack, next.From, next.To, "window");
        await history.EndAsync(line, asked);
        return asked == CoreRequests.Asked ? next.Stack : null;
    }

    /// <summary>Writes the mark of a core stack's answer for every candidate of the stack and shows it to the scanner; false when the database did not take it (the request then stays, and the next look tries again).</summary>
    private async Task<bool> MarkAsync(string stack, IReadOnlyList<UpdateCandidate> candidates, string state, DateTimeOffset now)
    {
        try
        {
            await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
            foreach (var c in candidates.Where(c => c.Core && c.Stack == stack)) await store.MarkAsync(tx, stack, c.NewRef.Length > 400 ? c.NewRef[..400] : c.NewRef, state, now, CancellationToken.None);
            scanner.SetFailures(await store.FailuresAsync(tx, CancellationToken.None));
            await tx.CommitAsync(CancellationToken.None);
            return true;
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException)
        {
            log.LogError(e, "The mark of a core update could not be written");
            return false;
        }
    }
}
