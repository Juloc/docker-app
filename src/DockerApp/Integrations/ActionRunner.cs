using System.Collections.Concurrent;
using System.Security.Cryptography;
using Base.Accounts;
using Base.Web;
using DockerApp.Actions;
using DockerApp.Cleanup;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Stacks;
using DockerApp.Copies;
using DockerApp.History;

namespace DockerApp;

/// <summary>
/// Runs an action (start, stop or restart of one container or one Compose project) as a background job and keeps it for an hour for its page (DECISIONS 37). One at a time: the engine layer allows one writing command at a time too. The step-up is
/// asked by the service that starts it (<c>StartAction</c>), never here. Before anything is sent to Docker a line goes to the security history (who, what), and when the action ends another one says how it ended; a line that cannot be written
/// stops the action before it starts. The steps are told to the live page of the job (<see cref="LiveNames.RegionAction"/>).
/// </summary>
public sealed class ActionRunner(DockerAccess docker, StorageDesk storage, CleanupDesk cleanup, JobHistory jobHistory, MachineSnapshot machine, AuditStore audit, LiveHub hub, TimeProvider time, ILogger<ActionRunner> log, IHostApplicationLifetime lifetime)
{
    public const int KeepJobs = 20;
    private static readonly TimeSpan KeepFor = TimeSpan.FromHours(1), Poll = TimeSpan.FromSeconds(2);

    /// <summary>The audit events: the start of an action, and how it ended.</summary>
    public const string StartEvent = "docker.action.start", DoneEvent = "docker.action.done", FailedEvent = "docker.action.failed";

    private sealed class Job
    {
        public required string Id, Scope, Verb, Target, Person;
        public required Actor Actor;
        public bool Copy = true, Internal;
        public Asker By;
        public Guid? CopyId, CopyMade;
        public long? Freed;
        public IReadOnlyList<string>? Groups;
        public string? Label;
        public long? HistoryId;
        public required IReadOnlyList<string> Names;
        public required DateTimeOffset Started;
        public readonly object Gate = new();
        public IReadOnlyList<StepView> Steps = [];
        public readonly List<ActionLine> Log = [];
        public DateTimeOffset? Finished;
        public string? Outcome;
        /// <summary>How the work ended and when; made public (<see cref="Outcome"/>, <see cref="Finished"/>) only after the closing work, so whoever sees an outcome sees the new state.</summary>
        public (string Outcome, DateTimeOffset At)? Ending;

        public ActionView View() { lock (Gate) return new ActionView(Id, Scope, Verb, Target, Person, Names, Steps, [.. Log], Started, Finished, Outcome, CopyMade, Freed, Label, HistoryId); }
    }

    private readonly ConcurrentDictionary<string, Job> _jobs = new();
    private readonly object _start = new();

    public ActionView? Find(string id) => _jobs.TryGetValue(id, out var job) ? job.View() : null;

    /// <summary>The job that is running now, if any.</summary>
    public ActionView? Running => _jobs.Values.Select(j => j.View()).FirstOrDefault(v => !v.Done);

    /// <summary>
    /// Starts an action: the id of its job, or a fixed code ("bad_value", "not_found" when no such container or stack is known, "busy" when one is running, "audit" when the line of the security history could not be written). The machine as it was last seen
    /// names the containers; the access layer checks again by itself (and refuses what is protected).
    /// </summary>
    public Task<(string? Id, string? Code)> StartAsync(string person, string? address, string scope, string verb, string target, CancellationToken ct) =>
        StartAsync(new Actor("person", person, null), address, new JobSpec(scope, verb, target), ct);

    public async Task<(string? Id, string? Code)> StartAsync(Actor actor, string? address, JobSpec spec, CancellationToken ct)
    {
        var (scope, verb, target) = (spec.Scope, spec.Verb, spec.Target);
        var removal = ActionPlan.IsStorage(scope, verb);
        if (!removal && !ActionPlan.Fits(scope, verb) || !EngineNames.IsPlain(target)) return (null, "bad_value");
        if (verb == "restore" && spec.CopyId is null) return (null, "bad_value");
        var view = machine.Current;
        string? stack = null;
        IReadOnlyList<string> names;
        string? label = null;
        if (removal && scope == "container")
        {
            if (StackMath.FindContainer(view, target) is not { } one) return (null, "not_found");
            (names, stack) = ([one.Row.Name], one.Stack.Name == StackMath.Apps ? null : one.Stack.Name);
        }
        else if (scope == "cleanup")
        {
            if (!CleanupPlan.ValidGroups(spec.Groups) || target != "all") return (null, "bad_value");
            names = [];
        }
        else if (scope == "image")
        {
            var hex = "sha256:" + target;
            if (!System.Text.RegularExpressions.Regex.IsMatch(target, "^[0-9a-f]{64}$") || view.Storage?.ImageList?.FirstOrDefault(i => i.Id == hex) is not { } image) return (null, "not_found");
            names = [target];
            label = image.Tags.FirstOrDefault() ?? CleanupPlan.ShortId(image.Id);
        }
        else if (removal)
        {
            names = [target];
            stack = scope == "volume" ? view.Storage?.Volumes.FirstOrDefault(v => v.Name == target)?.Stack : null;
        }
        else
        {
            names = scope == "project"
                ? target == StackMath.Apps ? [] : StackMath.Find(view, target)?.Containers.Select(c => c.Name).ToList() ?? []
                : StackMath.FindContainer(view, target) is { } found ? [found.Row.Name] : [];
            if (names.Count == 0) return (null, "not_found");
            stack = scope == "project" ? target : StackMath.FindContainer(view, target)?.Stack.Name is { } s && s != StackMath.Apps ? s : null;
        }
        var by = spec.Batch ? Asker.Tool : new Asker(actor.Kind == "person", actor.Kind == "person" && spec.Confirmed);
        // a question of the guard is answered before a job is made (the page asks, then calls again with Confirmed); every other refusal is the outcome of a job, with its lines in the history
        if (scope is "container" or "project" && await docker.RefusalAsync(scope, verb, target, by, ct) is { } question && Guard.IsQuestion(question)) return (null, question);
        Job job;
        lock (_start)
        {
            if (Running is not null) return (null, "busy");
            job = new Job { Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(), Scope = scope, Verb = verb, Target = target, Person = actor.Id, Actor = actor, Names = names, Started = time.GetUtcNow(), Steps = scope == "cleanup" ? ActionPlan.CleanupSteps(spec.Groups!) : ActionPlan.NewSteps(verb, spec.Copy), Copy = spec.Copy, Internal = spec.Internal, By = by, CopyId = spec.CopyId, Groups = spec.Groups, Label = label };
            _jobs[job.Id] = job;                              // taken before the line is written, so a second press finds it busy
        }
        var person = actor.Id;
        try { await audit.AddAsync(person, StartEvent, address, Detail(job, null), CancellationToken.None); }
        catch (Exception e)
        {
            log.LogError(e, "The line of the security history for an action could not be written, so the action did not start");
            _jobs.TryRemove(job.Id, out _);
            return (null, "audit");
        }
        job.HistoryId = await jobHistory.BeginAsync(actor, HistoryAction(scope, verb), stack, scope is "project" or "cleanup" || verb == "restore" ? null : label ?? target);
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

    /// <summary>The name of the action in the history: <c>container.start</c>, <c>stack.restart</c>, <c>volume.delete</c>, <c>volume.restore</c>.</summary>
    public static string HistoryAction(string scope, string verb) => scope switch { "project" => "stack." + verb, "copy" => "volume.restore", _ => scope + "." + verb };

    private static string Detail(Job job, string? outcome, DateTimeOffset? ended = null) =>
        job.Verb + " " + job.Scope + " " + job.Target + (job is { Verb: "delete", Copy: false } ? " (no copy)" : "") + (job is { Scope: "network", Verb: "create", Internal: true } ? " (internal)" : "") + (job.Freed is { } freed ? " (freed " + freed + " bytes)" : "") + (outcome is null ? "" : ": " + outcome + (ended is { } f ? " (" + (int)Math.Round((f - job.Started).TotalSeconds) + " s)" : ""));

    private async Task RunAsync(Job job, string? address)
    {
        var stop = lifetime.ApplicationStopping;
        try
        {
            if (ActionPlan.IsStorage(job.Scope, job.Verb)) { await RunStorageAsync(job, stop); return; }
            var answer = await docker.ActAsync(job.Scope, job.Verb, job.Target, p => Progress(job, p), stop, job.By);
            if (!answer.Ok) { Fail(job, answer.Code); return; }
            var failed = answer.Failed;
            lock (job.Gate) job.Steps = ActionPlan.Finish(job.Steps, failed, job.Names);
            Tell(job);
            if (failed.Count > 0) { Fail(job, "failed", keepSteps: true); return; }
            if (job.Verb is "start" or "restart" && !await WaitHealthyAsync(job, stop)) return;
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

    /// <summary>Removing a stopped container, deleting a volume (its copy first) and restoring a copy: the work is <see cref="StorageDesk"/>'s, the steps are told as they come.</summary>
    private async Task RunStorageAsync(Job job, CancellationToken stop)
    {
        StorageResult result;
        if (job.Scope == "container") result = new((await storage.RemoveContainerAsync(job.Target, p => Progress(job, p), stop, job.By)).Code);
        else if (job.Scope == "image") result = job.Verb == "pull" ? await storage.PullImageAsync(job.Target, p => Progress(job, p), stop) : await storage.RemoveImageAsync(job.Target, p => Progress(job, p), stop);
        else if (job.Scope == "network") result = job.Verb == "create" ? await storage.CreateNetworkAsync(job.Target, job.Internal, p => Progress(job, p), stop) : await storage.RemoveNetworkAsync(job.Target, p => Progress(job, p), stop);
        else if (job.Scope == "cleanup")
        {
            var run = await cleanup.RunAsync(job.Groups!, (key, state, detail) => SetStep(job, key, state, detail), stop);
            lock (job.Gate) job.Freed = run.Ok ? run.Freed : null;
            result = new(run.Code);
            if (run.Ok) { Tell(job); Finish(job, "ok"); return; }
        }
        else if (job.Scope == "volume" && job.Verb == "copy") result = await storage.CopyVolumeAsync(job.Target, job.CopyId ?? Guid.NewGuid(), p => Progress(job, p), stop);
        else if (job.Scope == "volume") result = await storage.DeleteVolumeAsync(job.Target, job.Copy, job.CopyId ?? Guid.NewGuid(), p => Progress(job, p), stop);
        else result = await storage.RestoreAsync(job.CopyId!.Value, p => Progress(job, p), stop);
        job.CopyMade = result.CopyId;
        if (!result.Ok) { Fail(job, result.Code); return; }
        lock (job.Gate) job.Steps = [.. job.Steps.Select(s => s with { State = StepState.Done, Detail = s.Detail.Length == 0 ? job.Target : s.Detail })];
        Tell(job);
        Finish(job, "ok");
    }

    private void Progress(Job job, ActionProgress p)
    {
        var (phase, name, state) = (p.Phase, p.Name, p.State);
        if (!EngineNames.IsPlain(name)) return;                               // a name that is no plain name is not shown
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
        Tell(job);
    }

    /// <summary>Records how the work ended (the first ending wins); it is published by <see cref="Closing"/>.</summary>
    private void Finish(Job job, string outcome)
    {
        lock (job.Gate) job.Ending ??= (outcome, time.GetUtcNow());
    }

    /// <summary>The line of the security history for the end, and a new look at the machine; only then the outcome is published and the job counts as over. A failure of either is logged; the action is over whatever they do.</summary>
    private async Task Closing(Job job, string? address)
    {
        Finish(job, "failed");                                 // an action that ended in no other way
        var (outcome, ended) = job.Ending!.Value;
        try
        {
            try { await audit.AddAsync(job.Person, outcome == "ok" ? DoneEvent : FailedEvent, address, Detail(job, outcome, ended), CancellationToken.None); }
            catch (Exception e) { log.LogError(e, "The line of the security history for the end of an action could not be written"); }
            await jobHistory.EndAsync(job.HistoryId, outcome, job.CopyMade, outcome == "ok" && job.Verb == "delete" && job.CopyMade is not null ? "available" : null);
            try { await machine.RefreshAsync(CancellationToken.None); }
            catch (Exception e) { log.LogWarning(e, "Looking at the machine after an action failed"); }
        }
        finally { Publish(job, outcome, ended); }                  // whatever the closing work did, the job does not stay running
    }

    private void Publish(Job job, string outcome, DateTimeOffset ended)
    {
        lock (job.Gate) { job.Finished = ended; job.Outcome = outcome; }
        Tell(job);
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
