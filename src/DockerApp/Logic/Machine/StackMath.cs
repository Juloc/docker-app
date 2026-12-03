namespace DockerApp.Machine;

/// <summary>Which containers a list shows: all, the running, the stopped, or the ones that need a look (the chips of the pages).</summary>
public enum Show { All, Running, Stopped, Look }

/// <summary>What a stack as a whole says: it needs a look, a newer image is known, nothing runs, or it is in order.</summary>
public enum StackState { Fine, Newer, Stopped, Look }

/// <summary>The rules the pages use to sum up what runs (pure: no clock, no socket).</summary>
public static class StackMath
{
    /// <summary>The name of the stack that holds what the family made itself (no Compose project).</summary>
    public const string Apps = "apps";

    public static Show ParseShow(string? text) => text switch { "running" => Show.Running, "stopped" => Show.Stopped, "look" => Show.Look, _ => Show.All };

    public static string Word(Show s) => s switch { Show.Running => "running", Show.Stopped => "stopped", Show.Look => "look", _ => "" };

    public static bool Matches(ContainerRow r, Show s) => s switch
    {
        Show.Running => r.Running,
        Show.Stopped => !r.Running,
        Show.Look => !r.Fine,
        _ => true,
    };

    public static (int All, int Running, int Stopped, int Look) Counts(IEnumerable<ContainerRow> rows)
    {
        int all = 0, running = 0, look = 0;
        foreach (var r in rows) { all++; if (r.Running) running++; if (!r.Fine) look++; }
        return (all, running, all - running, look);
    }

    public static StackState StateOf(StackView stack)
    {
        if (stack.Containers.Any(c => !c.Fine)) return StackState.Look;
        if (stack.Containers.Any(c => c.Catalog.Kind == CatalogKind.Newer)) return StackState.Newer;
        if (stack.Containers.Count > 0 && stack.Containers.All(c => !c.Running)) return StackState.Stopped;
        return StackState.Fine;
    }

    /// <summary>The newest word about the images of a stack: a newer one is known, all are the newest, or the catalog says nothing.</summary>
    public static CatalogKind CatalogOf(IEnumerable<ContainerRow> rows)
    {
        var kinds = rows.Select(r => r.Catalog.Kind).ToList();
        if (kinds.Contains(CatalogKind.Newer)) return CatalogKind.Newer;
        if (kinds.Count > 0 && kinds.All(k => k == CatalogKind.Current)) return CatalogKind.Current;
        return kinds.Contains(CatalogKind.Unknown) ? CatalogKind.Unknown : CatalogKind.None;
    }

    /// <summary>The containers that want attention: one that is not in order, or whose image has a newer version in the catalog (not-in-order first).</summary>
    public static IReadOnlyList<ContainerRow> NeedAttention(MachineView view) =>
        [.. view.Stacks.SelectMany(s => s.Containers).Where(c => !c.Fine || c.Catalog.Kind == CatalogKind.Newer).OrderBy(c => c.Fine ? 1 : 0).ThenBy(c => c.Name, StringComparer.Ordinal)];

    /// <summary>The icon of a container's tile: a database image gets the database, everything else the bolt.</summary>
    public static string IconOf(ContainerRow r)
    {
        var image = (r.Image ?? "").ToLowerInvariant();
        return DatabaseImages.Any(image.Contains) ? "database" : "bolt";
    }

    private static readonly string[] DatabaseImages = ["postgres", "mysql", "mariadb", "mongo", "redis", "valkey", "sqlite", "influx", "clickhouse"];

    /// <summary>The stack called <paramref name="name"/>, or null.</summary>
    public static StackView? Find(MachineView view, string name) => view.Stacks.FirstOrDefault(s => s.Name == name);

    /// <summary>The container called <paramref name="name"/> and the stack it is in, or null.</summary>
    public static (StackView Stack, ContainerRow Row)? FindContainer(MachineView view, string name)
    {
        foreach (var s in view.Stacks)
            foreach (var c in s.Containers)
                if (c.Name == name) return (s, c);
        return null;
    }

    /// <summary>The share of the machine's CPU a container takes (its load in per cent of one core over the machine's cores).</summary>
    public static double CpuShare(ContainerLoad load, HostLoad? host) => host is { Cpus: > 0 } h ? Math.Min(100, load.Cpu / h.Cpus) : Math.Min(100, load.Cpu);
}
