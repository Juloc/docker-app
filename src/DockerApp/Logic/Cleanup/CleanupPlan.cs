using DockerApp.Machine;

namespace DockerApp.Cleanup;

/// <summary>
/// The rules of the clean-up, pure (slice 3b, decision 70). It offers three kinds of things and never a volume: images that no container (running or stopped, shown or not) was made from; stopped containers that the app shows and that are not protected,
/// told apart by whether their stack is kept by the app (such a container comes back from the stack's file, so it is listed apart and not ticked at first); and the build cache that no build uses now.
/// </summary>
public static class CleanupPlan
{
    public const string Images = "images", Containers = "containers", Stacked = "stacked", Cache = "cache";

    public static readonly string[] Groups = [Images, Containers, Stacked, Cache];

    /// <summary>The states of a container that is not on its way anywhere: it can be removed.</summary>
    private static bool Stopped(string state) => state is "exited" or "created" or "dead";

    /// <summary>The count a step of a group shows: how many of its <paramref name="total"/> things were dealt with, those that were skipped not counted (<c>3 / 4</c>).</summary>
    public static string Progress(int done, int total) => done + " / " + total;

    public static bool ValidGroups(IReadOnlyList<string>? groups) => groups is { Count: > 0 and <= 4 } && groups.All(Groups.Contains) && groups.Distinct().Count() == groups.Count;

    /// <summary>The image's short id (twelve characters), as <c>docker images</c> shows it.</summary>
    public static string ShortId(string id) => id.Replace("sha256:", "")[..Math.Min(12, id.Replace("sha256:", "").Length)];

    /// <summary>
    /// What a clean-up would remove. <paramref name="usedByMachine"/> is the images the containers of the last look at the machine use: when it is given, an image is unused by the SAME rule the Images page shows (no container uses it), so
    /// the two pages agree (user test F38); without it the engine's own count of the disk usage decides.
    /// </summary>
    public static CleanupView Preview(DiskUsage df, IReadOnlySet<string> visible, IReadOnlySet<string> adopted, IReadOnlySet<string> shielded, IReadOnlySet<string>? usedByMachine = null)
    {
        // used = what the engine's containers use plus what the last look at the machine says (the Images page's rule); an image either one uses is never offered
        var used = df.Containers.Select(c => c.ImageId).OfType<string>().ToHashSet();
        if (usedByMachine is not null) used.UnionWith(usedByMachine);
        var images = df.Images.Where(i => (usedByMachine is not null || i.Containers <= 0) && !used.Contains(i.Id))
            .Select(i => new CleanupImage(i.Id, i.Tags.Count > 0 ? i.Tags[0] : ShortId(i.Id), Math.Max(0, i.Size), i.Tags.Count == 0, i.Tags))
            .OrderByDescending(i => i.Size).ThenBy(i => i.Name, StringComparer.Ordinal).ToList();
        var stopped = df.Containers.Where(c => Stopped(c.State) && visible.Contains(c.Name) && !DockerApp.Machine.Protection.Covers(shielded, c.Name, c.Stack))
            .Select(c => new CleanupContainer(c.Name, c.Stack, Math.Max(0, c.SizeRw))).OrderBy(c => c.Name, StringComparer.Ordinal).ToList();
        return new CleanupView(null, images, [.. stopped.Where(c => c.Stack is null || !adopted.Contains(c.Stack))], [.. stopped.Where(c => c.Stack is not null && adopted.Contains(c.Stack))], df.CacheCount, df.CacheUnused);
    }

    /// <summary>What a run removes of a group, from a fresh count: the same rules as the preview, so what was shown is what is done.</summary>
    public static (IReadOnlyList<CleanupImage> Images, IReadOnlyList<CleanupContainer> Containers) Selected(CleanupView view, IReadOnlyList<string> groups) =>
        (groups.Contains(Images) ? view.Images : [], [.. (groups.Contains(Containers) ? view.Loose : []).Concat(groups.Contains(Stacked) ? view.OfStacks : [])]);
}
