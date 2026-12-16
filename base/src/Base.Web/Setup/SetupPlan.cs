using System.Text.Json;

namespace Base.Web;

/// <summary>What is stored of the guided setup (the installation setting <see cref="SetupPlan.SettingKey"/> for the App steps, the person's own setting of the same name for their Person steps): whether it was begun, whether the banner was hidden, which steps were put off and which confirm-only steps the person pressed.</summary>
/// <param name="DismissedKeys">The keys of the steps the app declared when the banner was hidden; null when the state was written without them (then the hiding counts for every step). A step the app declares later brings the banner back.</param>
public sealed record SetupState(bool Started, bool Dismissed, IReadOnlyList<string> Skipped, IReadOnlyList<string>? DismissedKeys = null, IReadOnlyList<string>? ConfirmedKeys = null)
{
    public static readonly SetupState None = new(false, false, []);

    /// <summary>Whether the banner is hidden: it was hidden and the app has declared no step since that the person had not seen.</summary>
    public bool HiddenFor(IReadOnlyList<SetupStep> steps) => Dismissed && (DismissedKeys is null || steps.All(s => DismissedKeys.Contains(s.Key)));

    /// <summary>Whether the person pressed "Erledigt, weiter" on this step (only a step without a Done check is ever confirmed).</summary>
    public bool IsConfirmed(string key) => ConfirmedKeys?.Contains(key) == true;

    /// <summary>The state with the banner hidden for the steps declared now.</summary>
    public SetupState Hide(IReadOnlyList<SetupStep> steps) => this with { Dismissed = true, DismissedKeys = [.. steps.Select(s => s.Key)] };
}

/// <summary>
/// The logic of the guided setup, pure so it is tested without a page (decisions 796 and 797): which steps a person sees, which step is next, how many are done, when the setup is finished and what the stored state may say. A step is open while it is neither done (the live check) nor skipped.
/// Keys in a stored state that no step has any more are ignored, so an app may rename or remove a step without breaking the state.
/// </summary>
public static class SetupPlan
{
    /// <summary>The installation setting that holds the state as JSON <c>{"started":true,"dismissed":false,"skipped":["key"]}</c>; no rule names it, so the settings page and the settings API never show or change it.</summary>
    public const string SettingKey = "base.setup";

    public const int MaxSteps = 30;

    /// <summary>The steps of the first start that come before the app's own (decision 802): 1 Welcome (language, time zone) and 2 Account. The guided frame goes on from the next number for an administrator.</summary>
    public const int DoorSteps = 2;

    /// <summary>How the steps are numbered for one viewer (pure): an administrator's steps come after the two door steps and end with the end page (<c>DoorSteps + steps + 1</c>), so the app's own guided steps read "Step 3 of N"; anybody else's start at 1 and the end page is the last of their steps.</summary>
    public static (int Offset, int Total) Numbering(int steps, bool admin) => admin ? (DoorSteps, DoorSteps + steps + 1) : (0, steps);

    /// <summary>
    /// The number of steps the first start announces ("in seven small steps", "Step 1 of 7") before there is any viewer: the two door steps, the steps of an administrator (every App step and every Person step that needs no permission an administrator lacks, which is each of them) and the end page.
    /// Without any guided step the first start is the two door steps and ends at the start page. A step whose <see cref="SetupStep.Applies"/> says no later is not counted here (the check needs a person), so the frame may end on a smaller total; it never ends on a larger one.
    /// </summary>
    public static int DoorTotal(IReadOnlyList<SetupStep> steps)
    {
        var mine = ForViewer(steps, holdsSettings: true, _ => true).Count;
        return mine == 0 ? DoorSteps : Numbering(mine, admin: true).Total;
    }

    /// <summary>Stops the start when the declaration is wrong: at least one step, unique keys of lower-case letters, digits and dashes, a title, a link that is a path of this server.</summary>
    public static void Check(IReadOnlyList<SetupStep> steps)
    {
        if (steps.Count == 0) throw new InvalidOperationException("Setup: declare at least one step, or leave Setup null for no guided setup.");
        if (steps.Count > MaxSteps) throw new InvalidOperationException($"Setup: at most {MaxSteps} steps.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in steps)
        {
            if (s.Key is null || !SetupFrame.KeyPattern().IsMatch(s.Key)) throw new InvalidOperationException($"Setup step '{s.Key}': a key of lower-case letters, digits and dashes (at most 40).");
            if (!seen.Add(s.Key)) throw new InvalidOperationException($"Setup step '{s.Key}': the key is used twice; every step needs its own.");
            if (s.Title is null || string.IsNullOrWhiteSpace(s.Title.En)) throw new InvalidOperationException($"Setup step '{s.Key}' needs a title.");
            if (s.Text is { } text && (string.IsNullOrWhiteSpace(text.En) || (text.De is not null && string.IsNullOrWhiteSpace(text.De)))) throw new InvalidOperationException($"Setup step '{s.Key}': Text is empty in English or German; give a text in both or leave Text null.");
            if (s.HasForm && s.Done is null) throw new InvalidOperationException($"Setup step '{s.Key}': a step with its own form (HasForm) needs a Done check, else nothing can ever mark it done.");
            if (s.Scope == SetupScope.App && s.Permission is not null) throw new InvalidOperationException($"Setup step '{s.Key}': an App step is for whoever holds base.settings; Permission belongs to a Person step.");
            if (s.Scope == SetupScope.Person && s.Permission is { } perm && string.IsNullOrWhiteSpace(perm)) throw new InvalidOperationException($"Setup step '{s.Key}': Permission is a permission name, or null for any signed-in person.");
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
            var confirmed = new List<string>();
            if (root.TryGetProperty("confirmed", out var done) && done.ValueKind == JsonValueKind.Array)
                foreach (var item in done.EnumerateArray())
                    if (item.ValueKind == JsonValueKind.String && item.GetString() is { } key && !confirmed.Contains(key) && steps.Any(s => s.Key == key && s.Done is null)) confirmed.Add(key);
            return new SetupState(Flag("started"), Flag("dismissed"), skipped, seen, confirmed);
        }
        catch (JsonException) { return SetupState.None; }
    }

    public static string ToJson(SetupState state) => JsonSerializer.Serialize(new { started = state.Started, dismissed = state.Dismissed, skipped = state.Skipped, dismissedKeys = state.DismissedKeys, confirmed = state.ConfirmedKeys ?? [] });

    /// <summary>
    /// The steps one person sees, in order (pure): the App steps first when they hold <c>base.settings</c>, then the Person steps whose permission they hold (<c>session</c> when the step names none); a step whose key is in <paramref name="notApplying"/> (its <see cref="SetupStep.Applies"/> said no) is left out and not counted.
    /// </summary>
    public static IReadOnlyList<SetupStep> ForViewer(IReadOnlyList<SetupStep> steps, bool holdsSettings, Func<string, bool> allows, IReadOnlySet<string>? notApplying = null) =>
    [
        .. steps.Where(s => s.Scope == SetupScope.App && holdsSettings && notApplying?.Contains(s.Key) != true),
        .. steps.Where(s => s.Scope == SetupScope.Person && allows(s.Permission ?? Base.Service.Permissions.Session) && notApplying?.Contains(s.Key) != true),
    ];

    /// <summary>Whether a step is done: the live check said so, or (a step without a check) the person confirmed it.</summary>
    public static bool IsDone(SetupStep step, bool checkSaysDone, SetupState state) => step.Done is null ? state.IsConfirmed(step.Key) : checkSaysDone;

    /// <summary>The state with this confirm-only step confirmed; null when no such step exists or it has a check of its own (the caller refuses).</summary>
    public static SetupState? Confirm(IReadOnlyList<SetupStep> steps, SetupState state, string? key)
    {
        var step = steps.FirstOrDefault(s => s.Key == key);
        if (step is null || step.Done is not null) return null;
        return state.IsConfirmed(step.Key) ? state with { Started = true } : state with { Started = true, ConfirmedKeys = [.. state.ConfirmedKeys ?? [], step.Key] };
    }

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
