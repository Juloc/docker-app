using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// What runs on this machine: each stack and container with its state, health and image fingerprint, and (when the machine has a catalog file) what the catalog knows that is newer. Reads one service, from memory;
/// a worker keeps it fresh. Nothing on the page changes anything.
/// </summary>
[Page("/", "docker.read")]
public sealed class MachinePage(ReadMachine read) : Page
{
    private MachineView _view = MachineView.NotRead;

    private static readonly Column<ContainerRow>[] Columns = Make(withCatalog: false), ColumnsWithCatalog = Make(withCatalog: true);

    private static Column<ContainerRow>[] Make(bool withCatalog)
    {
        var columns = new List<Column<ContainerRow>>
        {
            new("machine.col.name", static (ref Html h, ContainerRow r) => h.Text(r.Name)) { Wrap = true },
            new("machine.col.state", static (ref Html h, ContainerRow r) => Badge.Write(ref h, StateKey(r.State), StateKind(r))),
            new("machine.col.health", static (ref Html h, ContainerRow r) => Badge.Write(ref h, HealthKey(r.Health), r.Health switch { "healthy" => "ok", "unhealthy" => "danger", "starting" => "warn", _ => "" })),
            new("machine.col.image", static (ref Html h, ContainerRow r) => { h.Open(Tag.Span); h.Class("mono"u8); h.Text(ShortImage(r.Image)); h.Close(Tag.Span); if (r.Version is { } v) { h.Text(" "); h.Text(v); } }) { From = ColumnFrom.M },
            new("machine.col.fingerprint", static (ref Html h, ContainerRow r) =>
            {
                if (r.Fingerprints.Count == 0) { h.T("machine.no_fingerprint"); return; }
                h.Open(Tag.Span); h.Class("mono"u8); h.Text(ShortFingerprint(r.Fingerprints[0])); h.Close(Tag.Span);
            }) { OwnLine = true },
        };
        if (withCatalog) columns.Add(new("machine.col.catalog", static (ref Html h, ContainerRow r) => CatalogCell(ref h, r.Catalog)) { OwnLine = true });
        columns.Add(new("machine.col.started", static (ref Html h, ContainerRow r) => { if (r.Running && r.StartedAt is { } at) h.Ago(at); else h.Text("–"); }) { From = ColumnFrom.L });
        return [.. columns];
    }

    // the texts of a state, a health and an error are chosen from closed sets: a word of Docker is never used as a key
    private static string StateKey(string s) => s switch { "running" => "state.running", "exited" => "state.exited", "restarting" => "state.restarting", "paused" => "state.paused", "created" => "state.created", "removing" => "state.removing", "dead" => "state.dead", _ => "state.unknown" };
    private static string StateKind(ContainerRow r) => r.State switch { "running" => "ok", "exited" => r.ExitCode == 0 ? "" : "danger", "restarting" or "paused" => "warn", "dead" => "danger", _ => "" };
    private static string HealthKey(string s) => s switch { "healthy" => "health.healthy", "unhealthy" => "health.unhealthy", "starting" => "health.starting", _ => "health.none" };

    private static string ErrorKey(string code) => code switch
    {
        "unreachable" => "filter.err.unreachable", "denied" => "filter.err.denied", "docker_unavailable" => "filter.err.docker_unavailable", "docker_refused" => "filter.err.docker_refused",
        "busy" => "filter.err.busy", "not_read" => "filter.err.not_read", _ => "filter.err.other",
    };

    /// <summary>The image without its fingerprint (that has its own column) and without a long registry path: the last two parts.</summary>
    internal static string ShortImage(string? image)
    {
        if (image is null) return "–";
        var at = image.IndexOf('@');
        var name = at >= 0 ? image[..at] : image;
        var parts = name.Split('/');
        return parts.Length > 2 ? string.Join('/', parts[^2..]) : name;
    }

    /// <summary>"sha256:" and the first twelve characters; the whole value is a hover away on a real page, but a table has no room for 71 characters.</summary>
    internal static string ShortFingerprint(string f) => f.Length > 19 ? f[..19] : f;

    private static void CatalogCell(ref Html h, CatalogHint hint)
    {
        switch (hint.Kind)
        {
            case CatalogKind.Current:
                Badge.Write(ref h, "catalog.current", "ok");
                break;
            case CatalogKind.Newer:
                Badge.Write(ref h, hint.AllowedNow ? "catalog.newer_now" : "catalog.newer_wait", "warn");
                h.Text(" "); h.Text(hint.Latest ?? "");
                if (!hint.AllowedNow && hint.MayRunFrom is { } from) { h.Text(" "); h.T("catalog.from"); h.Text(" "); h.On(from); }
                break;
            case CatalogKind.Unknown:
                Badge.Write(ref h, "catalog.unknown", "");
                break;
        }
    }

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override void Define(PageBody page)
    {
        page.Title("machine.title").Sub("machine.sub");
        if (_view.Error is { } error)
            page.Add(new Notice(_view.Stacks.Count == 0 ? "danger" : "warn", new T(ErrorKey(error)), new Text(" "), new T(_view.Stacks.Count == 0 ? "filter.err.none_yet" : "filter.err.stale")));
        if (_view.Catalog == CatalogState.Refused) page.Add(new Notice("warn", new T("machine.catalog_refused")));
        if (_view.Stacks.Count == 0)
        {
            if (_view.Error is null) page.Add(new EmptyState(Ic.Monitor, "machine.empty", "machine.empty.text"));
            page.Add(new EngineLine(_view));
            return;
        }
        var boxes = new List<NumberBox> { new(Ic.Monitor, _view.Count, "machine.n.all"), new(Ic.CheckCircle, _view.Healthy, "machine.n.fine"), new(Ic.Alert, _view.NeedLook, "machine.n.look") };
        if (_view.Catalog == CatalogState.Ok) boxes.Add(new NumberBox("download", _view.Newer, "machine.n.newer"));
        page.Add(new NumberStrip("machine.numbers", [.. boxes]));
        var columns = _view.Catalog == CatalogState.Ok ? ColumnsWithCatalog : Columns;
        var groups = _view.Stacks.Select(s => new TableGroup<ContainerRow>(s.Name, s.Containers) { Count = s.Containers.Count }).ToList();
        page.Add(new Card(null, new Table<ContainerRow>(new TableGroups<ContainerRow>(groups), columns, "machine.empty")) { Flush = true });
        page.Add(new EngineLine(_view));
    }
}
