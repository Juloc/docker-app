using DockerApp.Machine;

namespace DockerApp.Actions;

/// <summary>What waiting for health says.</summary>
public enum ContainerHealth { Pending, Ok, Failed }

/// <summary>
/// The rules of an action, as pure functions: which steps a verb has, how far along it is, how the progress lines and the result of an action move the steps, and when a container counts as healthy again. No socket, no clock of its own.
/// </summary>
public static class ActionPlan
{
    public static readonly string[] Verbs = ["start", "stop", "restart", "pause", "unpause"];

    /// <summary>Pause and its way back freeze and thaw one container: they are for a container, never a whole project (decision 88).</summary>
    public static bool IsPause(string verb) => verb is "pause" or "unpause";

    /// <summary>Whether a scope and a verb go together: a project is started, stopped or restarted, never paused.</summary>
    public static bool Fits(string scope, string verb) => Scopes.Contains(scope) && Verbs.Contains(verb) && !(scope == "project" && IsPause(verb));
    public static readonly string[] Scopes = ["container", "project"];

    /// <summary>How long a container may take to become healthy after it was started.</summary>
    public static readonly TimeSpan HealthWait = TimeSpan.FromSeconds(60);

    /// <summary>A container without a health check counts as healthy once it has been up for this long.</summary>
    public static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(3);

    /// <summary>
    /// What takes things away (slice 3a, decision 69): a stopped container is removed, a volume is deleted (with its copy first, unless a person said otherwise), a copy is restored (the undo of a deletion). Each is a (scope, verb) pair;
    /// the target of a restore is the id of the copy.
    /// </summary>
    public static readonly (string Scope, string Verb)[] Storage = [("container", "remove"), ("volume", "delete"), ("copy", "restore"), ("volume", "copy"), ("image", "pull"), ("image", "remove"), ("cleanup", "run"), ("network", "create"), ("network", "remove")];

    public static bool IsStorage(string scope, string verb) => Storage.Contains((scope, verb));

    public static IReadOnlyList<string> StepKeys(string verb, bool copy = true) => verb switch
    {
        "stop" => ["stop"],
        "start" => ["start", "health"],
        "remove" => ["remove"],
        "delete" => copy ? ["copy", "remove"] : ["remove"],
        "restore" => ["restore"],
        "copy" => ["copy"],
        "pull" => ["pull"],
        "create" => ["create"],
        "pause" => ["pause"],
        "unpause" => ["unpause"],
        _ => ["stop", "start", "health"],
    };

    /// <summary>The steps of a clean-up: one for each kind of thing that was chosen (the containers of the two groups are one step).</summary>
    public static IReadOnlyList<StepView> CleanupSteps(IReadOnlyList<string> groups) =>
        [.. new[] { (CleanupKeyImages, "images"), (CleanupKeyContainers, "containers"), (CleanupKeyCache, "cache") }
            .Where(k => k.Item2 == "images" ? groups.Contains("images") : k.Item2 == "containers" ? groups.Contains("containers") || groups.Contains("stacked") : groups.Contains("cache"))
            .Select(k => new StepView(k.Item1, StepState.Wait, ""))];

    public const string CleanupKeyImages = "images", CleanupKeyContainers = "containers", CleanupKeyCache = "cache";

    public static IReadOnlyList<StepView> NewSteps(string verb, bool copy = true) => [.. StepKeys(verb, copy).Select(k => new StepView(k, StepState.Wait, ""))];

    /// <summary>Per cent done: every finished step is a whole share, the one that runs counts half.</summary>
    public static int Percent(IReadOnlyList<StepView> steps, bool done)
    {
        if (steps.Count == 0) return done ? 100 : 0;
        if (done && steps.All(s => s.State is StepState.Done or StepState.Skipped)) return 100;
        var score = steps.Sum(s => s.State switch { StepState.Done or StepState.Skipped => 1.0, StepState.Failed => 1.0, StepState.Run => 0.5, _ => 0.0 });
        return (int)Math.Clamp(Math.Round(100 * score / steps.Count), 0, done ? 100 : 99);
    }

    /// <summary>
    /// The steps after one progress line ({phase, name, state}). A line for a later phase finishes the earlier ones. A name is added to the step's detail once. "failed" marks the step; the rest of its names go on.
    /// </summary>
    public static IReadOnlyList<StepView> Progress(IReadOnlyList<StepView> steps, string phase, string name, string state)
    {
        var at = steps.ToList().FindIndex(s => s.Key == phase);
        if (at < 0 || state is not ("begin" or "done" or "unchanged" or "failed")) return steps;
        var next = steps.ToList();
        for (var i = 0; i < at; i++)
            if (next[i].State is StepState.Wait or StepState.Run) next[i] = next[i] with { State = StepState.Done };
        var step = next[at];
        var names = step.Detail.Length == 0 ? [] : step.Detail.Split(", ").ToList();
        if (!names.Contains(name)) names.Add(name);
        next[at] = step with { Detail = string.Join(", ", names), State = state == "failed" ? StepState.Failed : step.State == StepState.Failed ? StepState.Failed : StepState.Run };
        return next;
    }

    /// <summary>The steps after the last line: the stop and start steps are done (or failed, for a container that could not be stopped or started); a step that was never reached because nothing happened is done too.</summary>
    public static IReadOnlyList<StepView> Finish(IReadOnlyList<StepView> steps, IReadOnlyCollection<string> failed, IReadOnlyList<string> names)
    {
        var next = steps.ToList();
        for (var i = 0; i < next.Count; i++)
        {
            if (next[i].Key == "health") continue;
            var bad = next[i].State == StepState.Failed || failed.Count > 0 && next[i].Detail.Split(", ").Any(failed.Contains);
            next[i] = next[i] with { State = bad ? StepState.Failed : StepState.Done, Detail = next[i].Detail.Length == 0 ? string.Join(", ", names) : next[i].Detail };
        }
        return next;
    }

    /// <summary>
    /// Whether the containers of an action are healthy again. One that does not run is a failure (unless it is on its way: "restarting" or "created" wait); one that is unhealthy is a failure; one that is still "starting" or has a health check
    /// that has not answered waits; one without a check is healthy once it has been up for <see cref="SettleTime"/>.
    /// </summary>
    public static ContainerHealth Health(IEnumerable<ContainerRow> rows, DateTimeOffset now)
    {
        var any = false;
        var pending = false;
        foreach (var r in rows)
        {
            any = true;
            if (!r.Running)
            {
                if (r.State is "restarting" or "created") { pending = true; continue; }
                return ContainerHealth.Failed;
            }
            switch (r.Health)
            {
                case "unhealthy": return ContainerHealth.Failed;
                case "starting": pending = true; break;
                case "healthy": break;
                default: if (r.StartedAt is not { } at || now - at < SettleTime) pending = true; break;
            }
        }
        return !any || pending ? ContainerHealth.Pending : ContainerHealth.Ok;
    }

    /// <summary>A word for the outcome of a refusal or a failure, from a closed set (the page chooses its text from it).</summary>
    public static string Word(string code) => code is "protected" or "not_found" or "busy" or "unreachable" or "timeout" or "cancelled" or "refused" or "bad_answer" or "api_too_old" or "unhealthy" or "failed" or "self_unknown" or "self_stop" or "confirm_core" or "confirm_down" or "confirm_forget" or "ok"
        or "container_running" or "in_use" or "predefined" or "name_taken" or "not_running" or "disk_full" or "no_backup_dir" or "copy_failed" or "restore_failed" or "exists" or "expired" or "no_tag" or "database_major" or "cold_copy_failed" or "data_failed" or "network_lost" or "side_file_missing" or "runs_unlike_stored" or "not_released" or "no_address_range" ? code : "other";
}
