using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// The live cells of the stacks list (base decision 446): the words of one cell, made ONLY here. The list writes them into its rows and the watcher (<see cref="DockerApp.CellWatcher"/>) publishes the same value, so the first paint and the update
/// are the same words by construction. A stack row has <c>state</c>, <c>ready</c>, <c>runtime</c>, <c>cpu</c>, <c>ram</c>, <c>net</c>; a container row has <c>state</c>, <c>health</c>, <c>healthw</c>, <c>runtime</c>, <c>cpu</c>, <c>ram</c>, <c>net</c>.
/// </summary>
public static class StackCells
{
    public static readonly string[] StackKeys = ["state", "trouble", "ready", "runtime", "cpu", "ram", "net"];
    public static readonly string[] KidKeys = ["state", "trouble", "health", "healthw", "runtime", "cpu", "ram", "net"];

    public static string[] Keys(StackEntry e) => e.Kid is null ? StackKeys : KidKeys;

    /// <summary>The id of a row in the live stream: what the list writes as <c>data-id</c>.</summary>
    public static string LiveId(StackEntry e) => RowIds.Of(e.Kid is { } k ? ListPanels.ContainerPath(k.Row.Name) : ListPanels.StackPath(e.Stack.Name)).ToString();

    private static string Size(ref Html h, double bytes, bool perSecond = false)
    {
        var (value, unit) = ContainerCells.Scale(bytes);
        return Fmt.Number(ref h, value, unit != "B" && value < 10 ? 1 : 0) + " " + unit + (perSecond ? "/s" : "");
    }

    private static LiveText Health(ref Html h, string health) => health switch
    {
        "healthy" => new(LiveText.Words(ref h, "health.healthy"), "ok"),
        "unhealthy" => new(LiveText.Words(ref h, "health.unhealthy"), "blocked"),
        "starting" => new(LiveText.Words(ref h, "health.starting"), "warn"),
        _ => new(LiveText.Words(ref h, "health.none"), "hidden"),
    };

    /// <summary>The oldest start among the running containers of a stack: how long the stack has run.</summary>
    public static DateTimeOffset? StartedAt(StackLine s) => (s.Kids ?? []).Where(k => k.Row.Running && k.Row.StartedAt is not null).Select(k => k.Row.StartedAt!.Value).DefaultIfEmpty().Min() is var m && m == default ? null : m;

    private static LiveText Runtime(ref Html h, bool running, DateTimeOffset? startedAt) =>
        ContainerCells.Uptime(running, startedAt, h.Context.Now) is { } up ? new(LiveText.Words(ref h, up.Key, up.N)) : LiveText.None;

    /// <summary>A stopped stack or container is red in this list (the approved mockup), not grey.</summary>
    private static LiveText Tag(ref Html h, StackTag tag) => tag.TextKey == "state.tag.stopped" ? new(LiveText.Words(ref h, tag.TextKey, tag.Count), "blocked") : LiveText.Tag(ref h, tag);

    /// <summary>The start of a phone card's second line: the state in words where a stack or a container does not simply run, else nothing (a wide row has the state in its own column).</summary>
    private static LiveText Trouble(ref Html h, StackTag tag) => new(tag.Kind == "ok" ? "" : LiveText.Words(ref h, tag.TextKey, tag.Count) + " · ");

    public static LiveText Cell(ref Html h, string key, StackEntry e)
    {
        if (e.Kid is { } k)
        {
            switch (key)
            {
                case "state": return Tag(ref h, k.Tag);
                case "trouble": return Trouble(ref h, k.Tag);
                case "health": return Health(ref h, k.Row.Health);
                case "healthw": return new(LiveText.Words(ref h, Display.HealthKey(k.Row.Health)));
                case "runtime": return Runtime(ref h, k.Row.Running, k.Row.StartedAt);
                case "cpu": return k.Load is null ? LiveText.None : new(Fmt.Percent(ref h, k.Cpu));
                case "ram": return k.Load is null ? LiveText.None : new(Size(ref h, k.Load.MemUsed));
                case "net": return k.Load is null ? LiveText.None : new(Size(ref h, k.Load.NetIn + k.Load.NetOut, true));
                // the sheet only (not a live column): the limit of the memory and the two directions of the network
                case "ramfull": return k.Load is null ? LiveText.None : new(k.Row.MemLimit > 0 ? Size(ref h, k.Load.MemUsed) + " / " + Size(ref h, k.Row.MemLimit) : Size(ref h, k.Load.MemUsed));
                case "netfull": return k.Load is null ? LiveText.None : new("↓ " + Size(ref h, k.Load.NetIn, true) + " ↑ " + Size(ref h, k.Load.NetOut, true));
            }
        }
        else
        {
            var s = e.Stack;
            var loaded = (s.Kids ?? []).Where(x => x.Load is not null).ToList();
            switch (key)
            {
                case "state": return Tag(ref h, s.Tag);
                case "trouble": return Trouble(ref h, s.Tag);
                case "ready": return new(Fmt.Number(ref h, s.Running, 0) + "/" + Fmt.Number(ref h, s.Total, 0));
                case "runtime": return Runtime(ref h, s.Running > 0, StartedAt(s));
                case "cpu": return s.Running == 0 ? LiveText.None : new(Fmt.Percent(ref h, s.Cpu));
                case "ram": return s.Running == 0 ? LiveText.None : new(Fmt.Bytes(ref h, s.Mem));
                case "net" or "netfull": return loaded.Count == 0 || s.Running == 0 ? LiveText.None : new(Size(ref h, loaded.Sum(x => x.Load!.NetIn + x.Load.NetOut), true));
                case "ramfull": goto case "ram";
            }
        }
        throw new ArgumentOutOfRangeException(nameof(key), key, "not a live column");
    }

    /// <summary>The words of a cell as plain text, for a place that is not live (the sheet).</summary>
    public static string Words(ref Html h, string key, StackEntry e) => Cell(ref h, key, e).Text;
}
