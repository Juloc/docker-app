using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using Base.Accounts;
using Base.Web;
using DockerApp.Actions;
using DockerApp.Machine;

namespace DockerApp;

/// <summary>
/// Runs an action (start, stop or restart of one container or one Compose project) as a background job and keeps it for an hour for its page (DECISIONS 37). One at a time: the filter allows one writing command at a time too. The step-up is
/// asked by the service that starts it (<c>StartAction</c>), never here. Before anything is sent to the filter a line goes to the security history (who, what), and when the action ends another one says how it ended; a line that cannot be written
/// stops the action before it starts. The steps are told to the live page of the job (<see cref="LiveNames.RegionAction"/>).
/// </summary>
public sealed class ActionRunner(FilterClient filter, MachineSnapshot machine, AuditStore audit, LiveHub hub, TimeProvider time, ILogger<ActionRunner> log, IHostApplicationLifetime lifetime)
{
    public const int KeepJobs = 20;
    private static readonly TimeSpan KeepFor = TimeSpan.FromHours(1), Poll = TimeSpan.FromSeconds(2);

    /// <summary>The audit events: the start of an action, and how it ended.</summary>
    public const string StartEvent = "docker.action.start", DoneEvent = "docker.action.done", FailedEvent = "docker.action.failed";

    private sealed class Job
    {
        public required string Id, Scope, Verb, Target, Person;
        public required IReadOnlyList<string> Names;
        public required DateTimeOffset Started;
        public readonly object Gate = new();
        public IReadOnlyList<StepView> Steps = [];
        public readonly List<ActionLine> Log = [];
        public DateTimeOffset? Finished;
        public string? Outcome;

        public ActionView View() { lock (Gate) return new ActionView(Id, Scope, Verb, Target, Person, Names, Steps, [.. Log], Started, Finished, Outcome); }
    }

    private readonly ConcurrentDictionary<string, Job> _jobs = new();
    private readonly object _start = new();

    public ActionView? Find(string id) => _jobs.TryGetValue(id, out var job) ? job.View() : null;

    /// <summary>The job that is running now, if any.</summary>
    public ActionView? Running => _jobs.Values.Select(j => j.View()).FirstOrDefault(v => !v.Done);

    /// <summary>
    /// Starts an action: the id of its job, or a fixed code ("bad_value", "not_found" when no such container or stack is known, "busy" when one is running, "audit" when the line of the security history could not be written). The machine as it was last seen
    /// names the containers; the filter checks again by itself (and refuses what is protected).
    /// </summary>
    public async Task<(string? Id, string? Code)> StartAsync(string person, string? address, string scope, string verb, string target, CancellationToken ct)
    {
        if (!ActionPlan.Scopes.Contains(scope) || !ActionPlan.Verbs.Contains(verb) || !FilterClient.NamePattern().IsMatch(target)) return (null, "bad_value");
        var view = machine.Current;
        IReadOnlyList<string> names = scope == "project"
            ? target == StackMath.Apps ? [] : StackMath.Find(view, target)?.Containers.Select(c => c.Name).ToList() ?? []
            : StackMath.FindContainer(view, target) is { } found ? [found.Row.Name] : [];
        if (names.Count == 0) return (null, "not_found");
        Job job;
        lock (_start)
        {
            if (Running is not null) return (null, "busy");
            job = new Job { Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(), Scope = scope, Verb = verb, Target = target, Person = person, Names = names, Started = time.GetUtcNow(), Steps = ActionPlan.NewSteps(verb) };
            _jobs[job.Id] = job;                              // taken before the line is written, so a second press finds it busy
        }
        try { await audit.AddAsync(person, StartEvent, address, Detail(job, null), CancellationToken.None); }
        catch (Exception e)
        {
            log.LogError(e, "The line of the security history for an action could not be written, so the action did not start");
            _jobs.TryRemove(job.Id, out _);
            return (null, "audit");
        }
        Forget();
        _ = Task.Run(() => RunAsync(job, address));
        _ = Task.Run(() => HeartbeatAsync(job));
        return (job.Id, null);
    }

    /// <summary>
    /// A page that has just been opened has not joined the live stream yet, and a quick step may be over before it has: so the page of a job is told again every second while the job runs, and four times after it has ended. A page that
    /// missed a step catches up at the next beat; nothing is kept for it.
    /// </summary>
    private async Task HeartbeatAsync(Job job)
    {
        try
        {
            for (int beat = 0, after = 0; beat < 400 && after < 4; beat++)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), lifetime.ApplicationStopping);
                Tell(job);
                if (job.View().Done) after++;
            }
        }
        catch (OperationCanceledException) { }
    }

    private static string Detail(Job job, string? outcome) =>
        job.Verb + " " + job.Scope + " " + job.Target + (outcome is null ? "" : ": " + outcome + (job.Finished is { } f ? " (" + (int)Math.Round((f - job.Started).TotalSeconds) + " s)" : ""));

    private async Task RunAsync(Job job, string? address)
    {
        var stop = lifetime.ApplicationStopping;
        try
        {
            var answer = await filter.ActAsync(job.Scope, job.Verb, job.Target, p => Progress(job, p), stop);
            if (!answer.Ok) { Fail(job, answer.Code); return; }
            var failed = ActionPlan.FailedOf(answer.Data);
            lock (job.Gate) job.Steps = ActionPlan.Finish(job.Steps, failed, job.Names);
            Tell(job);
            if (failed.Count > 0) { Fail(job, "failed", keepSteps: true); return; }
            if (job.Verb != "stop" && !await WaitHealthyAsync(job, stop)) return;
            Finish(job, "ok");
        }
        catch (OperationCanceledException) { Fail(job, "unreachable"); }
        catch (Exception e)
        {
            log.LogWarning(e, "An action failed");
            Fail(job, "failed");
        }
        finally
        {
            await Closing(job, address);
        }
    }

    private void Progress(Job job, JsonElement p)
    {
        string Text(string n) => p.TryGetProperty(n, out var x) && x.ValueKind == JsonValueKind.String ? x.GetString()! : "";
        var (phase, name, state) = (Text("phase"), Text("name"), Text("state"));
        if (!FilterClient.NamePattern().IsMatch(name)) return;                // a name that is no plain name is not shown
        lock (job.Gate)
        {
            job.Steps = ActionPlan.Progress(job.Steps, phase, name, state);
            if (job.Log.Count < 200) job.Log.Add(new ActionLine(time.GetUtcNow(), phase, name, state));
        }
        Tell(job);
    }

    /// <summary>After a start: the machine is looked at every two seconds until the containers are healthy, one is not, or a minute has passed.</summary>
    private async Task<bool> WaitHealthyAsync(Job job, CancellationToken stop)
    {
        SetStep(job, "health", StepState.Run, "");
        var until = time.GetUtcNow() + ActionPlan.HealthWait;
        while (true)
        {
            try { await machine.RefreshAsync(stop); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "Looking at the machine during an action failed"); }
            var now = time.GetUtcNow();
            var rows = machine.Current.Stacks.SelectMany(s => s.Containers).Where(c => job.Names.Contains(c.Name)).ToList();
            var health = rows.Count == job.Names.Count ? ActionPlan.Health(rows, now) : ContainerHealth.Pending;
            if (health == ContainerHealth.Ok) { SetStep(job, "health", StepState.Done, string.Join(", ", job.Names)); return true; }
            if (health == ContainerHealth.Failed || now >= until)
            {
                SetStep(job, "health", StepState.Failed, "");
                Fail(job, "unhealthy", keepSteps: true);
                return false;
            }
            await Task.Delay(Poll, stop);
        }
    }

    private void SetStep(Job job, string key, StepState state, string detail)
    {
        lock (job.Gate) job.Steps = [.. job.Steps.Select(s => s.Key == key ? s with { State = state, Detail = detail.Length > 0 ? detail : s.Detail } : s)];
        Tell(job);
    }

    private void Fail(Job job, string code, bool keepSteps = false)
    {
        lock (job.Gate)
        {
            if (!keepSteps) job.Steps = [.. job.Steps.Select(s => s.State is StepState.Run or StepState.Wait ? s with { State = StepState.Failed } : s)];
        }
        Finish(job, code);
    }

    private void Finish(Job job, string outcome)
    {
        lock (job.Gate) { if (job.Outcome is not null) return; job.Finished = time.GetUtcNow(); job.Outcome = outcome; }
        Tell(job);
    }

    /// <summary>The line of the security history for the end, and a new look at the machine. A failure of either is logged; the action is over whatever they do.</summary>
    private async Task Closing(Job job, string? address)
    {
        Finish(job, "failed");                                 // an action that ended in no other way
        var outcome = job.Outcome!;
        try { await audit.AddAsync(job.Person, outcome == "ok" ? DoneEvent : FailedEvent, address, Detail(job, outcome), CancellationToken.None); }
        catch (Exception e) { log.LogError(e, "The line of the security history for the end of an action could not be written"); }
        try { await machine.RefreshAsync(CancellationToken.None); }
        catch (Exception e) { log.LogWarning(e, "Looking at the machine after an action failed"); }
    }

    private void Tell(Job job) => hub.PublishRegion(LiveNames.ActionTopic(job.Id), LiveNames.RegionAction);

    /// <summary>Drops jobs that are over an hour old, and the oldest beyond <see cref="KeepJobs"/>; a running one stays.</summary>
    private void Forget()
    {
        var old = _jobs.Values.Where(j => j.Outcome is not null && time.GetUtcNow() - j.Started > KeepFor).Select(j => j.Id).ToList();
        foreach (var id in old) _jobs.TryRemove(id, out _);
        foreach (var id in _jobs.Values.Where(j => j.Outcome is not null).OrderByDescending(j => j.Started).Skip(KeepJobs).Select(j => j.Id).ToList()) _jobs.TryRemove(id, out _);
    }
}
