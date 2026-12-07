using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// The pieces of the page of a container that follow the machine live. Each is ONE component made from the same data twice: by the page at load, and by the part that the live region asks for again when the numbers or states change
/// (DECISIONS 36). Words from the texts, values encoded, classes of the kit only. (The overview and the stack have their own, in <see cref="OverviewBodies"/>.)
/// </summary>
public static class MachineBodies
{
    private static IComponent Words(string key) => new T(key);

    private static IEnumerable<IComponent> Problems(MachineView view)
    {
        if (view.Error is { } error)
            yield return new Notice(view.Stacks.Count == 0 ? "danger" : "warn", new T(Display.ErrorKey(error)), new Text(" "), new T(view.Stacks.Count == 0 ? "engine.err.none_yet" : "engine.err.stale"));
        if (view.Catalog == CatalogState.Refused) yield return new Notice("warn", new T("machine.catalog_refused"));
    }

    // ------------------------------------------------------------------ a container

    /// <summary>The live load of one container (four bars and the last ten minutes of its CPU) and its details.</summary>
    public static IComponent Container(ContainerRow c, LoadView load, MachineView view)
    {
        var body = new Sequence();
        foreach (var p in Problems(view)) body.Add(p);
        var mine = load.Of(c.Name);
        var card = new List<IComponent> { KitParts.Title(Words("container.load")) };
        if (mine is null || !c.Running) card.Add(new El(Tag.P, new T(c.Running ? load.Error is null ? "load.none" : Display.ErrorKey(load.Error) : "container.not_running")).Class("muted"));
        else
        {
            var limit = mine.MemLimit > 0 ? mine.MemLimit : Math.Max(load.Host?.MemTotal ?? 0, mine.MemUsed);
            card.Add(LoadMeter.Percent("load.cpu", StackMath.CpuShare(mine, load.Host)));
            card.Add(LoadMeter.AmountOf("load.memory", mine.MemUsed, limit));
            card.Add(LoadMeter.Traffic("load.network", mine.NetIn, mine.NetOut));
            card.Add(LoadMeter.Disk("load.disk_io", mine.DiskRead, mine.DiskWrite));
            card.Add(KitParts.Title(Words("container.cpu_history")));
            card.Add(new Bars([.. mine.CpuMinutes.Select(v => load.Host is { Cpus: > 0 } x ? Math.Min(100, v / x.Cpus) : v)], "container.cpu_history"));
        }
        body.Add(new Card(null, [.. card]));
        var values = new List<El>
        {
            KitParts.Kv(Words("container.state"), new T(Display.StateKey(c.State))),
            KitParts.Kv(Words("container.health"), new T(Display.HealthKey(c.Health))),
            KitParts.Kv(Words("container.image"), new Text(Display.ShortImage(c.Image))),
            KitParts.Kv(Words("container.fingerprint"), c.Fingerprints.Count > 0 ? new Text(Display.ShortFingerprint(c.Fingerprints[0])) : new T("machine.no_fingerprint")),
            KitParts.Kv(Words("container.catalog"), new T(Display.CatalogKey(c.Catalog.Kind))),
        };
        if (c.StartedAt is { } at) values.Add(KitParts.Kv(Words("container.started"), new Moment(at)));
        if (c.Restarts > 0) values.Add(KitParts.Kv(Words("container.restarts"), new Text(c.Restarts.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        if (!c.Running && c.State == "exited") values.Add(KitParts.Kv(Words("container.exit"), new Text(c.ExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        body.Add(new Card(null, KitParts.Title(Words("container.details")), KitParts.Values([.. values])));
        return body;
    }

    /// <summary>The log of a container: the last lines, newest at the bottom, and whether they follow live.</summary>
    public static IComponent Logs(LogsView logs)
    {
        var head = new El(Tag.H2, new T("container.logs"), new Text(" "), logs.Live ? new Badge("container.live", "ok") : new Text("")).Class("ct");
        if (logs.Error is { } error) return new Card(null, head, new El(Tag.P, new T(Display.ErrorKey(error))).Class("muted"));
        if (logs.Lines.Count == 0) return new Card(null, head, new El(Tag.P, new T("container.logs_empty")).Class("muted"));
        return new Card(null, head, KitParts.Values([.. logs.Lines.TakeLast(60).Select(l => KitParts.Kv(new Text(Clock(l.Time)), l.Err ? new El(Tag.Strong, new Text(l.Text)) : new Text(l.Text)))]));
    }

    /// <summary>The time of day of a log line ("12:31:44"), cut from Docker's time stamp; a stamp that is not one shows nothing.</summary>
    public static string Clock(string stamp) => stamp.Length >= 19 && stamp[10] == 'T' ? stamp.Substring(11, 8) : "";
}
