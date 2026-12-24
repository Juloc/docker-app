using DockerApp.Events;

namespace DockerApp.Machine;

/// <summary>
/// What the first page tells about how it goes, what goes badly and where something is to be done (pure: no clock, no socket, no database). The owner's words: "an overview of how it runs and what runs badly and where something must be
/// done". "Must be done" is what is broken now or was and nobody has seen; "risky" is what works today and will hurt later. Each line has one reason in plain words and one place to go.
/// </summary>
public static class BriefingBuild
{
    /// <summary>The disk is called risky from this share on, and red from the second.</summary>
    public const double DiskWarn = 80, DiskDanger = 90;

    /// <summary>Images nobody uses are only worth a line from this size on (half a gigabyte).</summary>
    public const long UnusedImagesMin = 512L * 1024 * 1024;

    private const int NamesShown = 3;

    public static BriefCounts Counts(MachineView view, int? openUpdates)
    {
        var all = view.Stacks.SelectMany(s => s.Containers).ToList();
        return new BriefCounts(all.Count(c => c.Running), all.Count(c => !c.Running && !c.Finished), all.Count(c => !c.Fine), all.Sum(c => c.Restarts), openUpdates);
    }

    private static string Reason(LookReason r) => r switch
    {
        LookReason.Unhealthy => "look.unhealthy", LookReason.Crashed => "look.crashed", LookReason.OutOfMemory => "look.oom", LookReason.Restarting => "look.restarting", LookReason.Paused => "look.paused", _ => "look.other",
    };

    private static string? Where(string? stack) => stack is null or StackMath.Apps ? null : stack;

    private static string ContainerPage(string name, string tab = "") => "/containers/" + Uri.EscapeDataString(name) + tab;

    /// <summary>The names as a short list: the first three, then how many more.</summary>
    public static string Names(IReadOnlyList<string> names) =>
        string.Join(", ", names.Take(NamesShown)) + (names.Count > NamesShown ? " +" + (names.Count - NamesShown).ToString(System.Globalization.CultureInfo.InvariantCulture) : "");

    /// <summary>A container that was stopped on purpose (exit code 0) in a stack of which the others run: probably not meant, and a person should know.</summary>
    public static IReadOnlyList<(string Stack, ContainerRow Container)> StoppedBesideRunning(MachineView view) =>
        [.. view.Stacks.Where(s => s.Name != StackMath.Apps && s.Containers.Any(c => c.Running)).SelectMany(s => s.Containers.Where(c => !c.Running && c.Fine && !c.Finished).Select(c => (s.Name, c)))];

    /// <summary>
    /// What must be done, the worst first: containers that are not in order (the live look), things Docker told that nobody has marked as seen, failed updates the window holds back, stopped containers whose stack runs, and stacks that
    /// run without being kept by the app. <paramref name="needs"/> holds the open events and failed updates, <paramref name="notAdopted"/> the number of stacks the app does not keep.
    /// </summary>
    public static IReadOnlyList<BriefLine> Todo(MachineView view, NeedList needs, int notAdopted)
    {
        var lines = new List<BriefLine>();
        var look = Attention.Of(view);
        foreach (var i in look)
        {
            var danger = i.Reason is LookReason.Unhealthy or LookReason.Crashed;
            var tab = i.Reason is LookReason.Paused or LookReason.Other ? "" : "?tab=logs";
            lines.Add(new BriefLine(Reason(i.Reason), i.Reason switch { LookReason.OutOfMemory => "memory", LookReason.Restarting => "restart", LookReason.Paused => "pause", _ => "alert" }, danger,
                tab.Length > 0 ? "/logs?c=" + Uri.EscapeDataString(i.Container.Name) : ContainerPage(i.Container.Name, tab), tab.Length > 0 ? "brief.btn.logs" : "brief.btn.look", i.Container.Name, ContainerPage(i.Container.Name), Where(i.Stack)));
        }
        foreach (var e in EventRules.Shown(needs.Events, look))
            lines.Add(new BriefLine("look.ev." + EventRules.Word(e.Kind), e.Kind switch { EventKind.Oom => "memory", EventKind.RestartLoop => "restart", _ => "alert" }, EventRules.Severity(e.Kind) == "danger",
                "/events/" + e.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/seen", "look.seen", e.Container, ContainerPage(e.Container), Where(e.Stack), e.Times > 1 ? e.Times : 0, Post: true, At: e.At));
        foreach (var u in needs.Updates)
            lines.Add(new BriefLine("look.update_failed", "refresh", false, "/updates", "brief.btn.updates", u.Stack, "/stacks/" + Uri.EscapeDataString(u.Stack), null, At: u.At, Word: u.Result));
        foreach (var (stack, c) in StoppedBesideRunning(view))
            lines.Add(new BriefLine("brief.do.stopped", "pause", false, ContainerPage(c.Name), "brief.btn.look", c.Name, ContainerPage(c.Name), Where(stack)));
        if (notAdopted > 0)
            lines.Add(new BriefLine("brief.do.not_adopted", "alert", false, "/adopt", "brief.btn.adopt", N: notAdopted));
        return lines;
    }

    /// <summary>The bytes of the images no container uses (not even a stopped one): what a clean-up would give back.</summary>
    public static long UnusedImageBytes(MachineView view)
    {
        if (view.Storage?.ImageList is not { } images) return 0;
        var used = view.Stacks.SelectMany(s => s.Containers).Select(c => c.ImageId).Where(id => id is not null).ToHashSet();
        return images.Where(i => !used.Contains(i.Id)).Sum(i => i.Size);
    }

    /// <summary>
    /// What is risky: running containers with no fixed version, with no health check and with no memory limit, a disk that fills up and images nobody uses. Each kind is one line with the names, so a long list does not drown the page.
    /// </summary>
    public static IReadOnlyList<BriefLine> Risks(MachineView view, HostLoad? host)
    {
        var lines = new List<BriefLine>();
        var running = view.Stacks.SelectMany(s => s.Containers).Where(c => c.Running).ToList();
        void Group(string key, string icon, string href, string button, IReadOnlyList<ContainerRow> found)
        {
            if (found.Count > 0) lines.Add(new BriefLine(key, icon, false, href, button, N: found.Count, Detail: Names([.. found.Select(c => c.Name).Order(StringComparer.Ordinal)])));
        }
        if (host is { DiskTotal: > 0 } && host.DiskPercent >= DiskWarn)
            lines.Add(new BriefLine("brief.risk.disk", "disk", host.DiskPercent >= DiskDanger, "/cleanup", "brief.btn.cleanup", N: (int)Math.Round(host.DiskPercent)));
        Group("brief.risk.floating", "alert", "/stacks?f=hints", "brief.btn.stacks", [.. running.Where(c => StackHints.Floating(c.Image))]);
        Group("brief.risk.no_health", "alert", "/containers", "brief.btn.containers", [.. running.Where(c => c.Health == "none")]);
        Group("brief.risk.no_limit", "memory", "/containers", "brief.btn.containers", [.. running.Where(c => !ContainerCells.HasMemoryLimit(c))]);
        if (UnusedImageBytes(view) is var unused && unused >= UnusedImagesMin)
            lines.Add(new BriefLine("brief.risk.unused_images", "disk", false, "/cleanup", "brief.btn.cleanup", N: view.Storage!.ImageList!.Count(i => !view.Stacks.SelectMany(s => s.Containers).Any(c => c.ImageId == i.Id)), Bytes: unused));
        return lines;
    }

    /// <summary>The biggest users among the containers that run: by their share of the machine's CPU, or by the memory they hold.</summary>
    public static IReadOnlyList<TopUse> Top(LoadView load, bool byCpu, int n = 5) =>
        [.. load.Containers.Values.Select(c => new TopUse(c.Name, byCpu ? StackMath.CpuShare(c, load.Host) : c.MemUsed)).Where(t => t.Value > 0).OrderByDescending(t => t.Value).ThenBy(t => t.Name, StringComparer.Ordinal).Take(n)];

    /// <summary>The disk by kind; null when Docker's count has not been read yet.</summary>
    public static DiskSplit? Disk(StorageView? s) => s is null ? null : new DiskSplit(s.ImageBytes, s.ContainerBytes, s.VolumeBytes, s.CacheBytes);

    public static Briefing Make(MachineView view, LoadView load, NeedList needs, int? openUpdates, int notAdopted) =>
        new(Counts(view, openUpdates), Todo(view, needs, notAdopted), Risks(view, load.Host), Top(load, true), Top(load, false), Disk(view.Storage));
}
