using DockerApp.Events;
using DockerApp.Stacks;

namespace DockerApp.Machine;

/// <summary>One stack as a row of a table (<c>Own</c>: it is the app's own stack, which can be restarted but never stopped or taken down): its kind, tag, containers, what it takes, the newer version the catalog knows and the address, when known. All of it is read from memory and from the app's own table of stacks.</summary>
public sealed record StackLine(string Name, string Kind, StackTag Tag, int Running, int Total, double Cpu, long Mem, string? Update, string? Address, bool Adopted, bool Protected, IReadOnlyList<StackKid>? Kids = null, string? Hint = null, bool Own = false, StackFoot? Foot = null, bool TakeIn = false, bool Catalog = false, bool Uninstallable = false, bool Held = false)
{
    /// <summary>The restart, start and stop buttons of a row: not for the core's and the app's own stacks (their actions are refused) and not for the family's loose containers (they are no Compose project).</summary>
    public bool CanAct => !Protected && Name != StackMath.Apps;
}

/// <summary>What the foot line of an open stack says: the version of its file in the app's table (null when the app does not keep it), the volumes it has and how much they hold.</summary>
public sealed record StackFoot(int? Version, int Volumes, long VolumeBytes);

/// <summary>One container of a stack as a folded row of the stacks list: its state tag, its load (the CPU share is worked out against the host), and its one short note (a text key, or null when it is fine).</summary>
public sealed record StackKid(ContainerRow Row, StackTag Tag, ContainerLoad? Load, double Cpu, string? Hint, bool Own = false);


/// <summary>The numbers of the status strip. A number the app does not know (no load yet, no count of the stores) is null, and the strip leaves it out.</summary>
public sealed record StripView(string? Machine, string? DockerVersion, double? CpuPercent, long? MemUsed, long? MemTotal, long? DiskUsed, long? DiskTotal, int Running, int Total, int Unhealthy, int? Images, long? ImageBytes, int? Volumes, long? VolumeBytes);

/// <summary>What the first page and the page of the stacks show: the strip, the stacks, the briefing of the first page (what is to be done and what is risky, only when asked for), what needs a look (the containers that are not in order now, and in <paramref name="Needs"/> the open events of Docker and the failed updates that are held back), the day of the load.</summary>
public sealed record OverviewView(string? Error, DateTimeOffset? At, StripView Strip, IReadOnlyList<StackLine> Stacks, IReadOnlyList<LookItem> Look, IReadOnlyDictionary<LoadSeries, SeriesView> History, CatalogState Catalog, NeedList Needs, Briefing? Brief = null)
{
    /// <summary>The pictures of the stacks that have one (the family's own, else the stored icon), and the sign the catalog names; only when the read was asked for them.</summary>
    public IReadOnlyDictionary<string, string> Pictures { get; init; } = new Dictionary<string, string>();

    public IReadOnlyDictionary<string, string> Symbols { get; init; } = new Dictionary<string, string>();

    public static readonly OverviewView NotRead = new("not_read", null, new StripView(null, null, null, null, null, null, null, 0, 0, 0, null, null, null, null), [], [], new Dictionary<LoadSeries, SeriesView>(), CatalogState.Missing, NeedList.Empty);
}

/// <summary>The page of one stack: its row, its containers with their load, its volumes (by the name Compose gives them), and what it is in the app's table of stacks.</summary>
public sealed record StackDetail(string? Error, StackLine Line, StackView Stack, IReadOnlyDictionary<string, ContainerLoad> Load, HostLoad? Host, IReadOnlyList<VolumeSummary> Volumes, StackRow? Row, NeedList Needs);
