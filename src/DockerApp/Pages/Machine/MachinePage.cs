using Base.Core;
using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// What runs on this machine: each stack with its state, and (when the machine has a catalog file) what the catalog knows that is newer. Reads one service, from memory;
/// a worker keeps it fresh. Nothing on the page changes anything. A stack opens its own page (<see cref="StackPage"/>).
/// </summary>
[Page("/", "docker.read")]
public sealed class MachinePage(ReadMachine read) : Page
{
    private MachineView _view = MachineView.NotRead;

    private static string ErrorKey(string code) => code switch
    {
        "unreachable" => "filter.err.unreachable", "denied" => "filter.err.denied", "docker_unavailable" => "filter.err.docker_unavailable", "docker_refused" => "filter.err.docker_refused",
        "busy" => "filter.err.busy", "not_read" => "filter.err.not_read", _ => "filter.err.other",
    };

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
        page.Add(new HeroCard("machine.numbers", new NumberStrip("machine.numbers", [.. boxes])));
        var withCatalog = _view.Catalog == CatalogState.Ok;
        page.Add(new Card(null, new RowList([.. _view.Stacks.Select(s => (IComponent)new StackRow(s, withCatalog))])) { Flush = true });
        page.Add(new EngineLine(_view));
    }

    /// <summary>The state of a stack for its row: something to look at, a newer image in the catalog, or in order.</summary>
    private static (string Key, string Kind) StackBadge(StackView s) =>
        s.Containers.Any(c => !c.Fine) ? ("machine.badge.look", "danger") : s.Containers.Any(c => c.Catalog.Kind == CatalogKind.Newer) ? ("machine.badge.newer", "wait") : ("machine.badge.fine", "ok");

    private sealed class StackRow(StackView stack, bool withCatalog) : IComponent
    {
        public void Write(ref Html h)
        {
            var (key, kind) = StackBadge(stack);
            new AppRow(new RowLead("grid"), new Text(stack.Name), new StackSub(stack, withCatalog), "/stacks/" + Uri.EscapeDataString(stack.Name), new Badge(key, kind)).Write(ref h);
        }
    }

    /// <summary>"3 containers · image status: newest · 1 needs a look": the second line of a stack's row; the catalog part only when the machine has a catalog.</summary>
    private sealed class StackSub(StackView stack, bool withCatalog) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Plural("machine.stack.containers", stack.Containers.Count);
            if (withCatalog)
            {
                h.Text(" · ");
                h.T(stack.Containers.Any(c => c.Catalog.Kind == CatalogKind.Newer) ? "machine.stack.cat_newer" : stack.Containers.Any(c => c.Catalog.Kind == CatalogKind.Unknown) ? "machine.stack.cat_unknown" : "machine.stack.cat_current");
            }
            var look = stack.Containers.Count(c => !c.Fine);
            if (look > 0) { h.Text(" · "); h.Plural("machine.stack.look", look); }
        }
    }
}

/// <summary>
/// One stack: its containers, and the details of one of them (the one named in the address, else the first that needs a look, else the first). Reads the same service as the machine page;
/// nothing here changes anything.
/// </summary>
[Page("/stacks/{name}", "docker.read")]
public sealed class StackPage(ReadMachine read) : Page
{
    private StackView? _stack;
    private MachineView _view = MachineView.NotRead;
    private string? _picked;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
        var name = c.Route("name") ?? "";
        _stack = _view.Stacks.FirstOrDefault(s => s.Name == name);
        if (_stack is null) { c.Fail(Error.NotFound()); return; }
        _picked = c.Query("c");
    }

    // the texts of a state and a health are chosen from closed sets: a word of Docker is never used as a key
    private static string StateKey(string s) => s switch { "running" => "state.running", "exited" => "state.exited", "restarting" => "state.restarting", "paused" => "state.paused", "created" => "state.created", "removing" => "state.removing", "dead" => "state.dead", _ => "state.unknown" };
    private static string StateKind(ContainerRow r) => r.State switch { "running" => "ok", "exited" => r.ExitCode == 0 ? "" : "danger", "restarting" or "paused" => "warn", "dead" => "danger", _ => "" };
    private static string HealthKey(string s) => s switch { "healthy" => "health.healthy", "unhealthy" => "health.unhealthy", "starting" => "health.starting", _ => "health.none" };

    /// <summary>The image without its fingerprint (that has its own line) and without a long registry path: the last two parts.</summary>
    internal static string ShortImage(string? image)
    {
        if (image is null) return "–";
        var at = image.IndexOf('@');
        var name = at >= 0 ? image[..at] : image;
        var parts = name.Split('/');
        return parts.Length > 2 ? string.Join('/', parts[^2..]) : name;
    }

    /// <summary>"sha256:" and the first twelve characters; the whole value is too long for a line of values.</summary>
    internal static string ShortFingerprint(string f) => f.Length > 19 ? f[..19] : f;

    public override void Define(PageBody page)
    {
        var stack = _stack!;
        var family = stack.Name == "apps";
        page.TitleOf(stack.Name).Sub(family ? "stack.apps_sub" : "stack.compose_sub").Back("/");
        var shown = stack.Containers.FirstOrDefault(c => c.Name == _picked) ?? stack.Containers.FirstOrDefault(c => !c.Fine) ?? stack.Containers[0];
        var withCatalog = _view.Catalog == CatalogState.Ok;
        page.Add(new Card(null, new RowList([.. stack.Containers.Select(c => (IComponent)new ContainerRowPart(stack.Name, c))])) { Flush = true });
        page.Add(new El(Tag.Section,
            new El(Tag.Div, new Text(shown.Name)).Class("ct"),
            new ValuesBox(
                ("machine.col.state", new T(StateKey(shown.State))),
                ("machine.col.health", new T(HealthKey(shown.Health))),
                ("machine.col.image", new Text(ShortImage(shown.Image))),
                ("machine.col.fingerprint", shown.Fingerprints.Count == 0 ? new T("machine.no_fingerprint") : new Text(ShortFingerprint(shown.Fingerprints[0]))),
                ("machine.col.catalog", new CatalogPart(shown.Catalog, withCatalog)),
                ("machine.col.started", new StartedPart(shown)))).Class("card").Class("pad").Class("stack"));
        page.Add(new QuietLine(Ic.Info, new T("stack.readonly")));
    }

    private sealed class ContainerRowPart(string stack, ContainerRow c) : IComponent
    {
        public void Write(ref Html h)
        {
            var (key, kind) = c.Health switch { "unhealthy" => ("health.unhealthy", "danger"), "starting" => ("health.starting", "warn"), _ => (StateKey(c.State), StateKind(c)) };
            new AppRow(new RowLead("bolt"), new Text(c.Name), new Sub(c), "/stacks/" + Uri.EscapeDataString(stack) + "?c=" + Uri.EscapeDataString(c.Name), new Badge(key, kind)).Write(ref h);
        }

        private sealed class Sub(ContainerRow c) : IComponent
        {
            public void Write(ref Html h)
            {
                h.Text(ShortImage(c.Image));
                if (c.Running && c.StartedAt is { } at) { h.Text(" · "); h.T("machine.col.started"); h.Text(" "); h.Ago(at); }
            }
        }
    }

    private sealed class CatalogPart(CatalogHint hint, bool withCatalog) : IComponent
    {
        public void Write(ref Html h)
        {
            if (!withCatalog) { h.Text("–"); return; }
            switch (hint.Kind)
            {
                case CatalogKind.Current:
                    h.T("catalog.current");
                    break;
                case CatalogKind.Newer:
                    h.T(hint.AllowedNow ? "catalog.newer_now" : "catalog.newer_wait");
                    h.Text(" "); h.Text(hint.Latest ?? "");
                    if (!hint.AllowedNow && hint.MayRunFrom is { } from) { h.Text(" "); h.T("catalog.from"); h.Text(" "); h.On(from); }
                    break;
                default:
                    h.T("catalog.unknown");
                    break;
            }
        }
    }

    private sealed class StartedPart(ContainerRow c) : IComponent
    {
        public void Write(ref Html h)
        {
            if (c.Running && c.StartedAt is { } at) h.At(at); else h.Text("–");
        }
    }
}
