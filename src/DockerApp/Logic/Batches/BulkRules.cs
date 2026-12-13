using System.Text.RegularExpressions;
using DockerApp.Cleanup;
using DockerApp.Docker;
using DockerApp.Machine;

namespace DockerApp.Batches;

/// <summary>
/// The rules of doing one thing to several, pure (slice 3b, decision 70): which verbs a kind of list has, what a batch may hold (1 to 50 names, none twice, each a plain name; an image is its id of 64 hex characters), and why a target is left out of the
/// question (it is gone, it is protected (the core and the app itself too: a batch is not a click, decision 100), a container uses the image). Each target still goes through the rules of its own action when its turn comes; this only keeps the question honest.
/// </summary>
public static partial class BulkRules
{
    public const int Max = 50;

    [GeneratedRegex(@"^[0-9a-f]{64}\z")] private static partial Regex ImageHex();

    /// <summary>The address word of a list (<c>stacks</c>, <c>containers</c>, <c>images</c>, <c>volumes</c>) as the scope of its jobs; null for any other word.</summary>
    public static string? ScopeOf(string? kind) => kind switch { "stacks" => "project", "containers" => "container", "images" => "image", "volumes" => "volume", _ => null };

    public static string KindOf(string scope) => scope switch { "project" => "stacks", "container" => "containers", "image" => "images", _ => "volumes" };

    public static IReadOnlyList<string> Verbs(string scope) => scope switch { "project" or "container" => ["restart", "stop", "start"], "image" => ["remove", "pull"], "volume" => ["copy"], _ => [] };

    public static bool Allowed(string? scope, string? verb) => scope is not null && verb is not null && Verbs(scope).Contains(verb);

    public static bool IsTarget(string scope, string? name) => scope == "image" ? name is not null && ImageHex().IsMatch(name) : EngineNames.IsPlain(name);

    /// <summary>Null when the batch is acceptable, else <c>bad_value</c>.</summary>
    public static string? Check(string? scope, string? verb, IReadOnlyList<string>? targets) =>
        Allowed(scope, verb) && targets is { Count: > 0 and <= Max } && targets.All(t => IsTarget(scope!, t)) && targets.Distinct().Count() == targets.Count ? null : "bad_value";

    private static ImageFacts? Image(MachineView view, string hex) => view.Storage?.ImageList?.FirstOrDefault(i => i.Id == "sha256:" + hex);

    /// <summary>The words a target is shown with: the name, or for an image its first tag (else its short id).</summary>
    public static string Label(MachineView view, string scope, string target) =>
        scope == "image" ? Image(view, target) is { } image ? image.Tags.FirstOrDefault() ?? CleanupPlan.ShortId(image.Id) : CleanupPlan.ShortId(target) : target;

    /// <summary>The size of a target as the last count has it, -1 when it is not known.</summary>
    public static long SizeOf(MachineView view, string scope, string target) => scope switch
    {
        "image" => Image(view, target)?.Size ?? -1,
        "volume" => view.Storage?.Volumes.FirstOrDefault(v => v.Name == target)?.Size ?? -1,
        _ => -1,
    };

    /// <summary>Why the question leaves a target out, as a fixed code; null when it may go on.</summary>
    public static string? Refusal(MachineView view, IReadOnlySet<string> shielded, string scope, string verb, string target)
    {
        switch (scope)
        {
            case "project":
                if (target == StackMath.Apps || StackMath.Find(view, target) is null) return "not_found";
                return Guard.StandingOfStack(shielded, target) != Standing.Other ? "protected" : null;
            case "container":
                if (StackMath.FindContainer(view, target) is not { } found) return "not_found";
                return found.Stack.Name == StackMath.Apps || Guard.StandingOf(shielded, null, found.Row.Name, found.Stack.Name) != Standing.Other ? "protected" : null;
            case "image":
                if (Image(view, target) is not { } image) return "not_found";
                if (verb == "pull") return image.Tags.Any(t => DockerAccess.SplitTag(t) is not null) ? null : "no_tag";
                return view.Stacks.Any(s => s.Containers.Any(c => c.ImageId == image.Id)) ? "in_use" : null;
            default:
                return view.Storage?.Volumes.Any(v => v.Name == target) == true ? null : "not_found";
        }
    }
}
