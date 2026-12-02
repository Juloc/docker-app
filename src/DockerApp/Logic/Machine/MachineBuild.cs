using System.Globalization;
using System.Text.Json;

namespace DockerApp.Machine;

/// <summary>
/// Turns the filter's answers into what the page shows. Pure: no file, no socket, no clock of its own. The filter has already cut every field to a pattern; what is read here is read by name and by kind,
/// and a field of another kind counts as missing, so a wrong answer never becomes text on the page.
/// </summary>
public static class MachineBuild
{
    public static MachineView Build(FilterAnswer list, FilterAnswer? versions, CatalogData catalog, DateTimeOffset now)
    {
        var rows = new List<ContainerRow>();
        foreach (var c in Array(list.Data, "containers"))
        {
            if (Text(c, "name") is not { } name || Text(c, "id") is not { } id) continue;
            var fingerprints = Array(c, "fingerprints").Where(f => f.ValueKind == JsonValueKind.String).Select(f => f.GetString()!).ToList();
            var state = Text(c, "state") ?? "unknown";
            rows.Add(new ContainerRow(id, name, Text(c, "stack"), Text(c, "service"), Text(c, "app"), Text(c, "image"), state, Flag(c, "running"), Text(c, "health") ?? "none",
                Number(c, "exit_code"), Flag(c, "oom_killed"), Number(c, "restarts"), Time(c, "started_at"), fingerprints, Text(c, "version"), Hint(catalog, fingerprints, now)));
        }
        // a stack by its Compose project; what the family made itself (no project) stands under its app's id
        var stacks = rows.GroupBy(r => r.Stack ?? "apps").OrderBy(g => g.Key == "apps" ? 1 : 0).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new StackView(g.Key, [.. g.OrderBy(r => r.Service ?? r.Name, StringComparer.Ordinal).ThenBy(r => r.Name, StringComparer.Ordinal)])).ToList();
        EngineInfo? engine = null;
        if (versions is { Ok: true } && versions.Data.ValueKind == JsonValueKind.Object)
        {
            var docker = versions.Data.TryGetProperty("docker", out var d) ? d : default;
            engine = new EngineInfo(Text(docker, "version"), Text(docker, "api"), Text(versions.Data, "filter") ?? "?");
        }
        return new MachineView(null, now, engine, stacks, catalog.State);
    }

    /// <summary>What the catalog says about a container, by the fingerprints of its image: found (and newest, or a newer one is known) or not found. Without a catalog there is no hint at all.</summary>
    public static CatalogHint Hint(CatalogData catalog, IReadOnlyList<string> fingerprints, DateTimeOffset now)
    {
        if (catalog.State != CatalogState.Ok) return CatalogHint.None;
        var mine = catalog.Versions.FirstOrDefault(v => fingerprints.Contains(v.Fingerprint));
        if (mine is null) return new CatalogHint(CatalogKind.Unknown, null, null, null, null, false);
        var newest = catalog.Versions.Where(v => v.AppId == mine.AppId && !v.Vetoed).OrderByDescending(v => CatalogFile.Order(v.Version)).First();
        if (newest.Version == mine.Version || CatalogFile.Order(newest.Version) <= CatalogFile.Order(mine.Version)) return new CatalogHint(CatalogKind.Current, mine.AppId, mine.Version, mine.Version, null, false);
        var allowed = newest.AllowedNow || newest.MayRunFrom is { } from && from <= now;
        return new CatalogHint(CatalogKind.Newer, mine.AppId, mine.Version, newest.Version, newest.MayRunFrom, allowed);
    }

    private static IEnumerable<JsonElement> Array(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray() : [];

    private static string? Text(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
    private static bool Flag(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.True;
    private static int Number(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var n) ? n : 0;

    private static DateTimeOffset? Time(JsonElement o, string name) =>
        Text(o, name) is { } t && DateTimeOffset.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) && at.Year > 1 ? at : null;
}
