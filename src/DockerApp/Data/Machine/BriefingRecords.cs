using DockerApp.History;

namespace DockerApp.Machine;

/// <summary>
/// One line of the two lists of the first page: what is wrong (a text key, the words of the page), with whom (a container or a stack, a link to it) and the ONE button that leads to the page where it is dealt with. <see cref="N"/> above zero says the
/// text counts (<c>key.one</c> and <c>key.other</c>); <see cref="Detail"/> is a short list of the names. <see cref="Post"/> makes the button a form (marking an event as seen); <see cref="Bytes"/> is a size the text names.
/// </summary>
public sealed record BriefLine(string Key, string Icon, bool Danger, string Href, string ButtonKey, string? Subject = null, string? SubjectHref = null, string? Stack = null, int N = 0, string? Detail = null, bool Post = false, DateTimeOffset? At = null, string? Word = null, long Bytes = 0);

/// <summary>The numbers over the lists: containers that run, that are stopped, that are not in order, the restarts since the containers were made, and the updates the check found (null: not checked yet).</summary>
public sealed record BriefCounts(int Running, int Stopped, int Broken, int Restarts, int? Updates);

/// <summary>One of the biggest users of CPU or memory: the container and its value (per cent of the machine, bytes).</summary>
public sealed record TopUse(string Name, double Value);

/// <summary>What the disk holds, by kind (from Docker's own count): images, the containers' own layers, volumes and the build cache, in bytes.</summary>
public sealed record DiskSplit(long Images, long Containers, long Volumes, long Cache)
{
    public long Total => Images + Containers + Volumes + Cache;
}

/// <summary>What the first page tells beyond the stacks: the counters, what must be done, what is risky, who uses the most, where the disk goes and the last things that happened.</summary>
public sealed record Briefing(BriefCounts Counts, IReadOnlyList<BriefLine> Todo, IReadOnlyList<BriefLine> Risks, IReadOnlyList<TopUse> TopCpu, IReadOnlyList<TopUse> TopRam, DiskSplit? Disk, IReadOnlyList<HistoryLine> Recent)
{
    public static readonly Briefing Empty = new(new BriefCounts(0, 0, 0, 0, null), [], [], [], [], null, []);
}
