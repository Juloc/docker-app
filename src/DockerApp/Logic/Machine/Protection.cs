using System.Text.RegularExpressions;

namespace DockerApp.Machine;

/// <summary>
/// The rules of what the app may touch, as pure functions (they were the filter's before the app spoke to Docker itself, DECISIONS 65). What is shown: a container with a family label or a Compose project. What is protected:
/// the names and Compose projects of <c>DOCKER_PROTECTED</c> (the machine's core) and the app's own project, found by the app's own container id; <see cref="Guard"/> says what a person, a tool or a schedule may do to them (decision 100), and their logs are for people who may write.
/// Protection fails closed: when the app cannot tell which container is its own, it changes nothing (DECISIONS 39).
/// </summary>
public static partial class Protection
{
    /// <summary>The labels that make a container visible: the family's own kind label, and the Compose project label, so the page can show every stack.</summary>
    public static readonly string[] VisibleLabels = ["io.julos.kind", "com.docker.compose.project"];

    [GeneratedRegex(@"^[0-9a-f]{12,64}\z")] private static partial Regex HexId();
    [GeneratedRegex(@"[0-9a-f]{64}")] private static partial Regex LongId();

    public static bool IsVisible(IReadOnlyDictionary<string, string> labels) => VisibleLabels.Any(labels.ContainsKey);

    /// <summary>The names of a comma separated list. A name that is no plain name is left out, so it cannot silently unprotect anything by being half understood.</summary>
    public static IReadOnlySet<string> Parse(string? list, out IReadOnlyList<string> ignored)
    {
        var names = new HashSet<string>();
        var bad = new List<string>();
        foreach (var raw in (list ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            if (EngineNames.IsPlain(raw)) names.Add(raw); else bad.Add(raw.Length > 40 ? raw[..40] : raw);
        ignored = bad;
        return names;
    }

    /// <summary>Whether a container's name, or its Compose project, is on the list.</summary>
    public static bool Covers(IReadOnlySet<string> names, string name, string? stack) => names.Contains(name) || stack is not null && names.Contains(stack);

    /// <summary>
    /// The id of the app's own container: the setting <c>DOCKER_SELF_ID</c> if there is one, else the hostname when it is a container id (Docker's default), else the id found in the control group or mount table of the
    /// process. Null when none of them says (the caller then fails closed).
    /// </summary>
    public static string? SelfId(string? configured, string? hostname, string? cgroup, string? mountinfo)
    {
        if (configured is { Length: > 0 } c) return HexId().IsMatch(c) ? c : null;
        if (hostname is { Length: > 0 } h && HexId().IsMatch(h)) return h;
        foreach (var text in new[] { cgroup, mountinfo })
            if (text is not null && LongId().Match(text) is { Success: true } m) return m.Value;
        return null;
    }

    /// <summary>Whether a container is the app's own, by the id it was given.</summary>
    public static bool IsSelf(string fullId, string selfId) => fullId.StartsWith(selfId, StringComparison.Ordinal) || selfId.StartsWith(fullId, StringComparison.Ordinal);

    /// <summary>The names and the project of the app's own container among the containers shown (id, name, project); null when it is not among them (fail closed: <c>self_unknown</c>).</summary>
    public static IReadOnlySet<string>? OwnNames(IEnumerable<(string FullId, string Name, string? Stack)> shown, string? selfId)
    {
        if (selfId is null) return null;
        var found = new HashSet<string>();
        foreach (var (id, name, stack) in shown.Where(c => IsSelf(c.FullId, selfId)))
        {
            found.Add(name);
            if (stack is not null) found.Add(stack);
        }
        return found.Count == 0 ? null : found;
    }

    /// <summary>
    /// The containers of one project in the order they start: one after what it depends on (the Compose label), otherwise by name. A cycle or an unknown name changes nothing but the order. A restart stops them
    /// in the reverse order.
    /// </summary>
    public static List<ContainerFacts> StartOrder(IEnumerable<ContainerFacts> rows)
    {
        var all = rows.OrderBy(r => r.Name, StringComparer.Ordinal).ToList();
        var byService = all.Where(r => r.Service is not null).GroupBy(r => r.Service!).ToDictionary(g => g.Key, g => g.First());
        var done = new HashSet<string>();
        var order = new List<ContainerFacts>();

        void Visit(ContainerFacts row, HashSet<string> trail)
        {
            if (done.Contains(row.Name) || trail.Contains(row.Name)) return;
            foreach (var dep in (row.DependsOn ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(d => d.Split(':')[0]))
                if (byService.TryGetValue(dep, out var next)) Visit(next, [.. trail, row.Name]);
            if (done.Add(row.Name)) order.Add(row);
        }

        foreach (var row in all) Visit(row, []);
        return order;
    }
}

/// <summary>The one pattern a name must match before it goes into a request to Docker (a container, a Compose project, a volume).</summary>
public static partial class EngineNames
{
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_.-]{0,127}\z")] public static partial Regex Pattern();

    public static bool IsPlain(string? name) => name is not null && Pattern().IsMatch(name);
}
