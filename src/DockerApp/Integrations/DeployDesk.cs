using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Accounts;
using Base.Core;
using DockerApp.Deploy;
using DockerApp.Machine;

namespace DockerApp;

/// <summary>
/// What the deploy tools do (DEPLOY-TOOLS 4 to 7): checks what the tool may touch, keeps the limits, signs the job and sends it to the deployer, and writes the lines of the security history. The deployer decides
/// again by itself (the protected list, the compose lint, the guard); this side is the first belt and the one that knows the person. Limits: one deploy job at a time, a stack's guarded update once in 20 minutes
/// (60 after a way back), 10 deploys and 30 container calls an hour, 20 log reads and 6 stack lists a minute. A line that goes to the history holds a stack, a job, a commit and image references: never an environment value, a compose
/// file, a log line, a key or a token. The jobs of this process are kept in memory (the guard itself runs on, whatever happens to this app).
/// </summary>
public sealed partial class DeployDesk(DeployClient deployer, HealthFile healthFile, FilterClient filter, ActionRunner actions, MachineSnapshot machine, AuditStore audit, TimeProvider time, IConfiguration configuration, ILogger<DeployDesk> log)
{
    public const string StartEvent = "deploy.start", AcceptedEvent = "deploy.accepted", OkEvent = "deploy.ok", FailedEvent = "deploy.failed", RolledBackEvent = "deploy.rolled_back", RollbackFailedEvent = "deploy.rollback_failed";
    public static readonly TimeSpan GuardedGap = TimeSpan.FromMinutes(20), AfterWayBack = TimeSpan.FromMinutes(60);
    public const int DeploysPerHour = 10, ContainerCallsPerHour = 30, LogReadsPerMinute = 20, ListsPerMinute = 6;

    [GeneratedRegex(@"^[a-z0-9][a-z0-9_-]{0,62}\z")] private static partial Regex StackPattern();
    [GeneratedRegex(@"^[0-9a-f]{40}\z")] private static partial Regex CommitPattern();
    [GeneratedRegex(@"^[0-9a-f]{32}\z")] private static partial Regex JobPattern();
    [GeneratedRegex(@"[^A-Za-z0-9._:/@+-]")] private static partial Regex Unsafe();
    [GeneratedRegex(@"^[a-z0-9_-]{1,63}:[a-z_]{1,40}\z")] private static partial Regex ReasonPattern();

    /// <summary>The codes a person or a model may be shown; any other code of the deployer is "deploy_failed".</summary>
    private static readonly HashSet<string> Known = ["protected", "not_core", "use_guarded", "no_baseline", "needs_dump", "unpinned", "has_secret_env", "not_healthy", "no_space", "nothing_to_do", "unsafe_compose", "busy", "not_found", "tool_failed", "not_running", "self_unknown", "starting"];

    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly ConcurrentDictionary<string, (string Stack, bool Closed)> _jobs = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _nextGuarded = new();
    private readonly Limiter _limits = new(time);
    private string? _last;

    /// <summary>The names no tool may change: <c>DOCKER_PROTECTED</c> (comma separated; the root-owned stack file of the machine sets it, as it sets the filter's list). Names that are no plain name are left out.</summary>
    public IReadOnlySet<string> Protected => (configuration["DOCKER_PROTECTED"] ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(n => FilterClient.NamePattern().IsMatch(n)).ToHashSet();

    private static Error Fail(DeployAnswer a)
    {
        if (a.Code is "unreachable" or "no_key" or "bad_answer" or "denied") return Error.Conflict("deploy_unreachable", "The deployer cannot be reached.");
        if (a.Code == "not_found") return Error.NotFound();
        if (a.Code == "unsafe_compose")
        {
            var reasons = a.Data.ValueKind == JsonValueKind.Array ? a.Data.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).Where(r => ReasonPattern().IsMatch(r)).Take(10) : [];
            return Error.Conflict("unsafe_compose", "The compose file of this stack breaks a rule: " + (reasons.Any() ? string.Join(", ", reasons) : "variables") + ".");
        }
        return Known.Contains(a.Code) ? Error.Conflict(a.Code == "busy" ? "deploy_busy" : a.Code, "The deployer refused: " + a.Code + ".") : Error.Conflict("deploy_failed", "The deployer could not do it.");
    }

    private static string Safe(string? text, int max = 120) => Unsafe().Replace(text ?? "", "") is var s && s.Length > max ? s[..max] : Unsafe().Replace(text ?? "", "");

    private static IReadOnlyList<ImageChange> Changes(JsonElement data) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty("changes", out var list) && list.ValueKind == JsonValueKind.Array
            ? [.. list.EnumerateArray().Where(c => c.ValueKind == JsonValueKind.Object).Take(50).Select(c => new ImageChange(Safe(Text(c, "service"), 63), Safe(Text(c, "old")), Safe(Text(c, "new"))))]
            : [];

    private static string? Text(JsonElement o, string name) => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string Detail(string stack, string? job, string? commit, IReadOnlyList<ImageChange>? changes, string? result) =>
        stack + (job is null ? "" : " job " + job[..8]) + (commit is null ? "" : " @" + commit[..7]) + (changes is { Count: > 0 } ? ": " + string.Join(", ", changes.Select(c => c.Service + " " + c.Old + " -> " + c.New)) : "") + (result is null ? "" : " = " + result);

    private async Task<bool> NoteAsync(string person, string? address, string ev, string detail)
    {
        try { await audit.AddAsync(person, ev, address, detail, CancellationToken.None); return true; }
        catch (Exception e) { log.LogError(e, "A line of the security history for a deploy could not be written"); return false; }
    }

    private Error? Refuse(string stack) =>
        !StackPattern().IsMatch(stack) ? Error.Invalid("invalid", "That is not a stack name.") : Protected.Contains(stack) ? Error.Conflict("protected", "This stack is protected: no tool changes it.") : null;

    // ---- reads

    public async Task<Result<StackList>> ListAsync(string person, CancellationToken ct)
    {
        if (_limits.TryTake("list", ListsPerMinute, TimeSpan.FromMinutes(1)) is { } wait) return Error.TooMany(wait);
        var a = await deployer.AskAsync("stack.list", person, "list_stacks", ct);
        if (!a.Ok) return Fail(a);
        var rows = health().Keys.ToHashSet();
        var view = machine.Current;
        var list = a.Data.TryGetProperty("stacks", out var s) && s.ValueKind == JsonValueKind.Array ? s.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).Where(n => StackPattern().IsMatch(n)).ToList() : [];
        var commit = Text(a.Data, "commit") is { } c && CommitPattern().IsMatch(c) ? c : "";
        return new StackList(commit, [.. list.Select(n => new StackRow(n, Protected.Contains(n), rows.Contains(n), StackMath.Find(view, n)?.Containers.Count ?? 0, StackMath.Find(view, n)?.Containers.All(x => x.Fine) ?? false))]);
    }

    private IReadOnlyDictionary<string, DeployHealth> health() => healthFile.Read();

    public async Task<Result<StackPlan>> PlanAsync(string person, string stack, CancellationToken ct)
    {
        if (Refuse(stack) is { } e) return e;
        var a = await deployer.AskAsync("stack.plan", person, "plan_stack_update", ct, ("stack", stack));
        if (!a.Ok) return Fail(a);
        return new StackPlan(Text(a.Data, "commit") is { } c && CommitPattern().IsMatch(c) ? c : "", Changes(a.Data), a.Data.TryGetProperty("baseline", out var b) && b.ValueKind == JsonValueKind.True);
    }

    // ---- updates

    /// <summary>The plain update. A stack with a health row takes the guarded one only (<c>use_guarded</c>).</summary>
    public async Task<Result<DeployStarted>> UpdateAsync(string person, string? address, string stack, string? commit, CancellationToken ct)
    {
        if (Refuse(stack) is { } e) return e;
        if (commit is not null && !CommitPattern().IsMatch(commit)) return Error.Invalid("invalid", "That is not a commit.");
        if (health().ContainsKey(stack)) return Error.Conflict("use_guarded", "This stack has a health check: use the guarded update.");
        return await RunAsync(person, address, stack, "update_stack", guarded: false, null, commit, false, ct);
    }

    public async Task<Result<DeployStarted>> GuardedAsync(string person, string? address, string stack, string? commit, bool dumpTaken, CancellationToken ct)
    {
        if (Refuse(stack) is { } e) return e;
        if (commit is not null && !CommitPattern().IsMatch(commit)) return Error.Invalid("invalid", "That is not a commit.");
        if (!health().TryGetValue(stack, out var row)) return Error.Conflict("no_health", "This stack has no health check, so it cannot be updated with a guard.");
        return await RunAsync(person, address, stack, "update_stack_guarded", guarded: true, row, commit, dumpTaken, ct);
    }

    public async Task<Result<DeployStarted>> RollbackAsync(string person, string? address, string stack, CancellationToken ct)
    {
        if (Refuse(stack) is { } e) return e;
        if (!health().TryGetValue(stack, out var row)) return Error.Conflict("no_health", "This stack has no health check, so it cannot be put back with a guard.");
        return await RunAsync(person, address, stack, "rollback_stack", guarded: true, row, null, false, ct, rollback: true);
    }

    private async Task<Result<DeployStarted>> RunAsync(string person, string? address, string stack, string tool, bool guarded, DeployHealth? row, string? commit, bool dumpTaken, CancellationToken ct, bool rollback = false)
    {
        if (_limits.TryTake("deploy", DeploysPerHour, TimeSpan.FromHours(1)) is { } wait) return Error.TooMany(wait);
        if (guarded && _nextGuarded.TryGetValue(stack, out var next) && next > time.GetUtcNow()) return Error.TooMany((int)Math.Ceiling((next - time.GetUtcNow()).TotalSeconds));
        if (!await _one.WaitAsync(0, CancellationToken.None)) return Error.Conflict("deploy_busy", "Another deploy is running.");
        try
        {
            if (!await NoteAsync(person, address, StartEvent, tool + " " + stack)) return Error.Conflict("deploy_audit", "The note of this deploy could not be written, so it did not start.");
            var fields = new List<(string, object)> { ("stack", stack) };
            if (commit is not null) fields.Add(("commit", commit));
            if (guarded) fields.Add(("health", row!));
            if (guarded && !rollback) fields.Add(("dump_taken", dumpTaken));
            var a = await deployer.AskAsync(rollback ? "stack.rollback" : guarded ? "stack.guarded" : "stack.deploy", person, tool, ct, [.. fields]);
            if (!a.Ok)
            {
                await NoteAsync(person, address, FailedEvent, Detail(stack, null, null, null, a.Code));
                return Fail(a);
            }
            var job = Text(a.Data, "job") is { } j && JobPattern().IsMatch(j) ? j : null;
            var got = Text(a.Data, "commit") is { } c && CommitPattern().IsMatch(c) ? c : "";
            var changes = Changes(a.Data);
            if (guarded && job is null) { await NoteAsync(person, address, FailedEvent, Detail(stack, null, null, null, "bad_answer")); return Error.Conflict("deploy_unreachable", "The deployer cannot be reached."); }
            if (guarded)
            {
                _jobs[job!] = (stack, false);
                _last = job;
                _nextGuarded[stack] = time.GetUtcNow() + GuardedGap;
            }
            await NoteAsync(person, address, guarded ? AcceptedEvent : OkEvent, Detail(stack, job, got.Length == 40 ? got : null, changes, null));
            _ = machine.RefreshAsync(CancellationToken.None);
            return new DeployStarted(job ?? "", stack, got, guarded, changes);
        }
        finally { _one.Release(); }
    }

    /// <summary>
    /// A guarded update as it stands. The first time a finished one is seen, the closing line goes to the history (<c>deploy.ok</c>, <c>deploy.rolled_back</c>, <c>deploy.rollback_failed</c>, <c>deploy.failed</c>); a way back moves the next
    /// guarded update of that stack out by an hour. After a restart of this app a job is asked for by its id and gets its line then (the guard ran on alone).
    /// </summary>
    public async Task<Result<DeployState>> StatusAsync(string person, string? address, string? job, CancellationToken ct)
    {
        job ??= _last;
        if (job is null || !JobPattern().IsMatch(job)) return Error.NotFound();
        var a = await deployer.AskAsync("job.status", person, "deploy_status", ct, ("job", job));
        if (!a.Ok) return Fail(a);
        var state = Text(a.Data, "state") is { } s && s is "running" or "ok" or "rolled_back" or "rollback_failed" or "guard_error" ? s : "guard_error";
        var lines = a.Data.TryGetProperty("log", out var l) && l.ValueKind == JsonValueKind.Array ? l.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Take(20).Select(e => Safe(e.GetString(), 200)).ToList() : [];
        var stack = _jobs.TryGetValue(job, out var known) ? known.Stack : "";
        if (state != "running" && (!_jobs.TryGetValue(job, out var j) || !j.Closed))
        {
            _jobs[job] = (stack, true);
            if (state == "rolled_back" && stack != "") _nextGuarded[stack] = time.GetUtcNow() + AfterWayBack;
            await NoteAsync(person, address, state switch { "ok" => OkEvent, "rolled_back" => RolledBackEvent, "rollback_failed" => RollbackFailedEvent, _ => FailedEvent }, Detail(stack == "" ? "-" : stack, job, null, null, state));
        }
        return new DeployState(job, stack, state, lines);
    }

    // ---- containers (the filter does the work and keeps its own protection)

    public async Task<(string? Id, Error? Error)> ContainerAsync(string person, string? address, string verb, string name, CancellationToken ct)
    {
        if (!FilterClient.NamePattern().IsMatch(name)) return (null, Error.Invalid("invalid", "That is not a container name."));
        if (Protected.Contains(name)) return (null, Error.Conflict("protected", "This container is protected: no tool changes it."));
        if (_limits.TryTake("container", ContainerCallsPerHour, TimeSpan.FromHours(1)) is { } wait) return (null, Error.TooMany(wait));
        var (id, code) = await actions.StartAsync(person, address, "container", verb, name, ct);
        return id is not null ? (id, null) : (null, code switch
        {
            "busy" => Error.Conflict("action_busy", "Another action is running."),
            "not_found" => Error.NotFound(),
            "audit" => Error.Conflict("action_audit", "The note of this action could not be written, so it did not start."),
            _ => Error.Invalid("invalid", "That cannot be done."),
        });
    }

    /// <summary>The last lines of a log. Never sends <c>protected_ok</c>: the logs of protected things stay closed to the tool door.</summary>
    public async Task<Result<LogLines>> LogsAsync(string name, int lines, CancellationToken ct)
    {
        if (!FilterClient.NamePattern().IsMatch(name) || lines is < 1 or > 200) return Error.Invalid("invalid", "That is not a container name, or the number of lines is not 1 to 200.");
        if (_limits.TryTake("logs", LogReadsPerMinute, TimeSpan.FromMinutes(1)) is { } wait) return Error.TooMany(wait);
        var a = await filter.LogsAsync(name, lines, false, ct);
        return a.Ok ? new LogLines([.. LogFeed.ParseLines(a.Data).Select(l => l.Text)]) : a.Code switch
        {
            "not_found" => Error.NotFound(),
            "protected" => Error.Conflict("protected", "The log of a protected container is closed to tools."),
            "busy" => Error.Conflict("action_busy", "The filter is busy. Try again."),
            _ => Error.Conflict("deploy_failed", "The log cannot be read now."),
        };
    }

    /// <summary>A sliding window per bucket: null when the call may go on, else the seconds to wait.</summary>
    private sealed class Limiter(TimeProvider time)
    {
        private readonly Dictionary<string, Queue<DateTimeOffset>> _seen = [];

        public int? TryTake(string bucket, int max, TimeSpan window)
        {
            lock (_seen)
            {
                var now = time.GetUtcNow();
                if (!_seen.TryGetValue(bucket, out var q)) _seen[bucket] = q = new();
                while (q.Count > 0 && q.Peek() <= now - window) q.Dequeue();
                if (q.Count >= max) return (int)Math.Ceiling((q.Peek() + window - now).TotalSeconds);
                q.Enqueue(now);
                return null;
            }
        }
    }
}
