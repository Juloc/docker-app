using DockerApp.Machine;

namespace DockerApp.Cleanup;

/// <summary>An image nothing uses: its id, the name it is shown with (its first tag, else its short id), its size and whether it has no tag at all.</summary>
public sealed record CleanupImage(string Id, string Name, long Size, bool Dangling, IReadOnlyList<string>? Tags = null);

/// <summary>A stopped container: its name, the Compose project it belongs to (null: it belongs to none) and the size of what it wrote.</summary>
public sealed record CleanupContainer(string Name, string? Stack, long Size);

/// <summary>The stacks the app keeps (the preview cannot ask the database itself: it asks Docker, a page reads the stacks and hands their names over).</summary>
public sealed record CleanupIn(IReadOnlyList<string> Adopted);

/// <summary>
/// What a clean-up would remove, with sizes (slice 3b, decision 70): the images no container uses, the stopped containers that are loose (ticked by default) and those of a stack the app keeps (they come back from the stack's file; unticked by default),
/// and the build cache. Volumes are never here. <see cref="Error"/> is a fixed code when Docker could not be asked.
/// </summary>
public sealed record CleanupView(string? Error, IReadOnlyList<CleanupImage> Images, IReadOnlyList<CleanupContainer> Loose, IReadOnlyList<CleanupContainer> OfStacks, int CacheCount, long CacheBytes)
{
    public static readonly CleanupView NotRead = new("not_read", [], [], [], 0, 0);

    public long ImageBytes => Images.Sum(i => i.Size);
    public long LooseBytes => Loose.Sum(c => c.Size);
    public long StackBytes => OfStacks.Sum(c => c.Size);

    /// <summary>What the groups that are ticked at first would give back: the images, the loose containers and the build cache.</summary>
    public long DefaultBytes => ImageBytes + LooseBytes + CacheBytes;

    public bool Empty => Images.Count == 0 && Loose.Count == 0 && OfStacks.Count == 0 && CacheBytes == 0;
}

/// <summary>The groups a person ticked (<c>images</c>, <c>containers</c>, <c>stacked</c>, <c>cache</c>).</summary>
public sealed record CleanupStart(IReadOnlyList<string> Groups);

/// <summary>How a clean-up ended: <c>ok</c> or a fixed code, what was freed (layers, what the containers wrote, the cache) and how many things were removed and skipped (one that was used or protected by now).</summary>
public sealed record CleanupResult(string Code, long Freed, int Removed, int Skipped)
{
    public bool Ok => Code == "ok";
}
