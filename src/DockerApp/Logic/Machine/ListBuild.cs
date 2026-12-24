namespace DockerApp.Machine;

/// <summary>Makes the rows of the lists of containers, images and volumes from the last look at the machine (pure: no socket, no clock, no database).</summary>
public static class ListBuild
{
    public static readonly string[] States = ["running", "stopped", "look"];

    /// <summary>The filter of the container list: one state, or all (anything else is all).</summary>
    public static string? ParseState(string? text) => text is "running" or "stopped" or "look" ? text : null;

    private static bool Matches(string text, string? query) => string.IsNullOrWhiteSpace(query) || text.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase);

    public static ContainersView Containers(MachineView view, LoadView load, IReadOnlySet<string> shielded, string? state, string? query, IReadOnlySet<string>? adopted = null)
    {
        var all = view.Stacks.SelectMany(s => s.Containers.Select(c => new ContainerLine(c, s.Name, Attention.TagOf(c), load.Of(c.Name), s.Name != StackMath.Apps && !Protection.Covers(shielded, c.Name, s.Name), adopted?.Contains(s.Name) == true)))
            .Where(l => Matches(l.Row.Name + " " + l.Stack + " " + l.Row.Image + " " + l.Row.Service, query))
            .OrderBy(l => l.Stack == StackMath.Apps ? 1 : 0).ThenBy(l => l.Stack, StringComparer.Ordinal).ThenBy(l => l.Row.Name, StringComparer.Ordinal).ToList();
        var counts = new ContainerCounts(all.Count(l => !l.Row.Finished), all.Count(l => l.Row.Running), all.Count(l => !l.Row.Running && !l.Row.Finished), all.Count(l => !l.Row.Fine));
        var shown = state switch
        {
            "running" => all.Where(l => l.Row.Running),
            "stopped" => all.Where(l => !l.Row.Running && !l.Row.Finished),
            "look" => all.Where(l => !l.Row.Fine),
            _ => all,
        };
        return new ContainersView(view.Error ?? (view.At is null ? "not_read" : null), view.At, [.. shown], counts, load.Host, view.Catalog);
    }

    public static ContainerPageView? Container(MachineView view, LoadView load, IReadOnlySet<string> shielded, string name)
    {
        if (StackMath.FindContainer(view, name) is not { } found) return null;
        var (stack, row) = found;
        var volumes = view.Storage is { } s ? [.. s.Volumes.Where(v => row.Volumes?.Contains(v.Name) == true).OrderBy(v => v.Name, StringComparer.Ordinal)] : new List<VolumeSummary>();
        return new ContainerPageView(view.Error, row, stack.Name, stack.Name != StackMath.Apps && !Protection.Covers(shielded, row.Name, stack.Name), Attention.TagOf(row), load.Of(name), load.Host,
            load.Error, null, null, volumes, null);
    }

    private static List<UserOf> UsersOfImage(MachineView view, string imageId) =>
        [.. view.Stacks.SelectMany(s => s.Containers.Where(c => c.ImageId == imageId).Select(c => new UserOf(c.Name, s.Name))).OrderBy(u => u.Container, StringComparer.Ordinal)];

    private static readonly StringComparer Natural = StringComparer.Create(System.Globalization.CultureInfo.InvariantCulture, System.Globalization.CompareOptions.NumericOrdering);

    public static ImagesView Images(MachineView view, string? query)
    {
        if (view.Storage?.ImageList is not { } images) return ImagesView.NotRead with { Error = view.Error ?? "not_read" };
        var lines = images.Select(i => new ImageLine(i, UsersOfImage(view, i.Id), i.Tags.Count == 0))
            .Where(l => Matches(string.Join(' ', l.Image.Tags) + " " + l.Image.Id + " " + string.Join(' ', l.Image.Fingerprints), query))
            .OrderBy(l => l.Dangling ? 1 : 0).ThenBy(l => l.Image.Tags.FirstOrDefault() ?? l.Image.Id, Natural).ToList();   // demo:2 before demo:10 (F21)
        return new ImagesView(view.Error, view.Storage.At, lines, images.Count, images.Sum(i => i.Size), images.Count(i => i.Tags.Count == 0));
    }

    /// <summary>The stack a volume belongs to: what Compose recorded on it; else, for a volume Compose named <c>project_name</c>, the project that has a container which mounts it.</summary>
    private static string? StackOfVolume(MachineView view, VolumeSummary v) =>
        v.Stack ?? view.Stacks.FirstOrDefault(s => s.Name != StackMath.Apps && s.Containers.Any(c => c.Volumes?.Contains(v.Name) == true))?.Name;

    public static VolumesView Volumes(MachineView view, string? query)
    {
        if (view.Storage is not { } storage) return VolumesView.NotRead with { Error = view.Error ?? "not_read" };
        var lines = storage.Volumes.Select(v =>
            {
                var users = view.Stacks.SelectMany(s => s.Containers.Where(c => c.Volumes?.Contains(v.Name) == true).Select(c => new UserOf(c.Name, s.Name))).OrderBy(u => u.Container, StringComparer.Ordinal).ToList();
                return new VolumeLine(v, StackOfVolume(view, v), users);
            })
            .Where(l => Matches(l.Volume.Name + " " + l.Stack, query))
            .OrderBy(l => l.Volume.Name, StringComparer.Ordinal).ToList();
        return new VolumesView(view.Error, storage.At, lines, storage.Volumes.Count, storage.VolumeBytes);
    }
}
