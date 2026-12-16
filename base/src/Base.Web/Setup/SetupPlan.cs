using System.Text.Json;
using System.Text.RegularExpressions;

namespace Base.Web;

/// <summary>What is stored of the guided setup (the installation setting <see cref="SetupPlan.SettingKey"/>): whether an administrator has begun it, whether the banner was hidden and which steps were put off.</summary>
/// <param name="DismissedKeys">The keys of the steps the app declared when the banner was hidden; null when the state was written without them (then the hiding counts for every step). A step the app declares later brings the banner back.</param>
public sealed record SetupState(bool Started, bool Dismissed, IReadOnlyList<string> Skipped, IReadOnlyList<string>? DismissedKeys = null)
{
    public static readonly SetupState None = new(false, false, []);

    /// <summary>Whether the banner is hidden: it was hidden and the app has declared no step since that the person had not seen.</summary>
    public bool HiddenFor(IReadOnlyList<SetupStep> steps) => Dismissed && (DismissedKeys is null || steps.All(s => DismissedKeys.Contains(s.Key)));

    /// <summary>The state with the banner hidden for the steps declared now.</summary>
    public SetupState Hide(IReadOnlyList<SetupStep> steps) => this with { Dismissed = true, DismissedKeys = [.. steps.Select(s => s.Key)] };
}

/// <summary>
/// The logic of the guided setup, pure so it is tested without a page (decision 796): which step is next, how many are done, when the setup is finished and what the stored state may say. A step is open while it is neither done (the live check) nor skipped.
/// Keys in a stored state that no step has any more are ignored, so an app may rename or remove a step without breaking the state.
/// </summary>
public static partial class SetupPlan
{
    /// <summary>The installation setting that holds the state as JSON <c>{"started":true,"dismissed":false,"skipped":["key"]}</c>; no rule names it, so the settings page and the settings API never show or change it.</summary>
    public const string SettingKey = "base.setup";

    public const int MaxSteps = 30;

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,39}$")]
    private static partial Regex KeyPattern();

    /// <summary>Stops the start when the declaration is wrong: at least one step, unique keys of lower-case letters, digits and dashes, a title, a Done check and a link that is a path of this server.</summary>
    public static void Check(IReadOnlyList<SetupStep> steps)
    {
        if (steps.Count == 0) throw new InvalidOperationException("Setup: declare at least one step, or leave Setup null for no guided setup.");
        if (steps.Count > MaxSteps) throw new InvalidOperationException($"Setup: at most {MaxSteps} steps.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in steps)
        {
            if (s.Key is null || !KeyPattern().IsMatch(s.Key)) throw new InvalidOperationException($"Setup step '{s.Key}': a key of lower-case letters, digits and dashes (at most 40).");
            if (!seen.Add(s.Key)) throw new InvalidOperationException($"Setup step '{s.Key}': the key is used twice; every step needs its own.");
            if (s.Title is null || string.IsNullOrWhiteSpace(s.Title.En)) throw new InvalidOperationException($"Setup step '{s.Key}' needs a title.");
            if (s.Text is { } text && (string.IsNullOrWhiteSpace(text.En) || (text.De is not null && string.IsNullOrWhiteSpace(text.De)))) throw new InvalidOperationException($"Setup step '{s.Key}': Text is empty in English or German; give a text in both or leave Text null.");
            if (s.Done is null) throw new InvalidOperationException($"Setup step '{s.Key}' needs a Done check.");
            if (s.Link is null || !s.Link.StartsWith('/') || s.Link.StartsWith("//", StringComparison.Ordinal) || s.Link.Contains('\\') || s.Link.Any(char.IsControl))
                throw new InvalidOperationException($"Setup step '{s.Key}': Link is a path of this app (one slash at the start).");
        }
    }

    /// <summary>The state out of its stored JSON; unreadable or empty is "not started". Keys that no step has, and steps that may not be skipped, are dropped.</summary>
    public static SetupState Parse(string? json, IReadOnlyList<SetupStep> steps)
    {
        if (string.IsNullOrWhiteSpace(json)) return SetupState.None;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return SetupState.None;
            bool Flag(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
            var skipped = new List<string>();
            if (root.TryGetProperty("skipped", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var item in list.EnumerateArray())
                    if (item.ValueKind == JsonValueKind.String && item.GetString() is { } key && !skipped.Contains(key) && steps.Any(s => s.Key == key && s.MaySkip)) skipped.Add(key);
            List<string>? seen = null;
            if (root.TryGetProperty("dismissedKeys", out var keys) && keys.ValueKind == JsonValueKind.Array)
                seen = [.. keys.EnumerateArray().Where(k => k.ValueKind == JsonValueKind.String).Select(k => k.GetString()!).Take(MaxSteps * 4)];
            return new SetupState(Flag("started"), Flag("dismissed"), skipped, seen);
        }
        catch (JsonException) { return SetupState.None; }
    }

    public static string ToJson(SetupState state) => JsonSerializer.Serialize(new { started = state.Started, dismissed = state.Dismissed, skipped = state.Skipped, dismissedKeys = state.DismissedKeys });

    /// <summary>The first step that is neither done nor skipped; null when none is left.</summary>
    public static SetupStep? Next(IReadOnlyList<SetupStep> steps, IReadOnlySet<string> done, SetupState state) =>
        steps.FirstOrDefault(s => !done.Contains(s.Key) && !state.Skipped.Contains(s.Key));

    /// <summary>How many steps are done (a skipped step is not done).</summary>
    public static int DoneCount(IReadOnlyList<SetupStep> steps, IReadOnlySet<string> done) => steps.Count(s => done.Contains(s.Key));

    /// <summary>Finished: every step is done or skipped.</summary>
    public static bool Finished(IReadOnlyList<SetupStep> steps, IReadOnlySet<string> done, SetupState state) => Next(steps, done, state) is null;

    /// <summary>The steps that were put off and are still not done, in the order of the declaration (the end page lists them).</summary>
    public static IReadOnlyList<SetupStep> SkippedOpen(IReadOnlyList<SetupStep> steps, IReadOnlySet<string> done, SetupState state) =>
        [.. steps.Where(s => state.Skipped.Contains(s.Key) && !done.Contains(s.Key))];

    /// <summary>Where "Weiter" leads: the first open step, else the first one that was put off, else null (everything done).</summary>
    public static SetupStep? Resume(IReadOnlyList<SetupStep> steps, IReadOnlySet<string> done, SetupState state) =>
        Next(steps, done, state) ?? SkippedOpen(steps, done, state).FirstOrDefault();

    /// <summary>The state with this step put off; null when no such step exists or it may not be skipped (the caller refuses).</summary>
    public static SetupState? Skip(IReadOnlyList<SetupStep> steps, SetupState state, string? key)
    {
        var step = steps.FirstOrDefault(s => s.Key == key);
        if (step is null || !step.MaySkip) return null;
        return state.Skipped.Contains(step.Key) ? state with { Started = true } : state with { Started = true, Skipped = [.. state.Skipped, step.Key] };
    }
}
