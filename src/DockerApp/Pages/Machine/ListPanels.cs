using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// The side panels of the explorer lists (UI-22, decision 424): the important facts of a row and the actions that fit its state. ONE builder for two ways in, as the start app's panel: the page of the list writes it when its address says
/// <c>?panel=&lt;id&gt;</c> (works without script), and the parts below answer it when a click on a row asks for it. The id of a row is made of its path (<see cref="RowIds"/>); a row that is not found shows no panel.
/// </summary>
public static class ListPanels
{
    private static IComponent Mono(string text) => new El(Tag.Span, new Text(text)).Class("mono");

    private static IComponent Size(long bytes) => new Written((ref Html h) => bytes >= 0 ? Fmt.Bytes(ref h, bytes) : "–");

    private static IComponent Link(string href, IComponent words) => new El(Tag.A, words).Set(Attr.Href, href);

    private static IComponent StackWords(string stack) => stack == StackMath.Apps ? new T("stack.apps") : new Text(stack);

    private static IComponent Users(IReadOnlyList<UserOf> users) => users.Count == 0 ? new T("store.unused")
        : new Sequence().Add(new Text(string.Join(", ", users.Take(5).Select(u => u.Container)) + (users.Count > 5 ? " +" + (users.Count - 5).ToString(System.Globalization.CultureInfo.InvariantCulture) : "")));

    private static IComponent Open(string href, ButtonKind kind = ButtonKind.Primary) => new LinkButton(href, "row.open", kind) { IconName = Ic.Eye };

    // ------------------------------------------------------------------ stacks

    public static string StackPath(string name) => "/stacks/" + name;

    public static SidePanel Stack(StackLine l, bool canWrite, string closeHref)
    {
        var path = StackPath(l.Name);
        var facts = new List<(string, IComponent)>
        {
            ("col.kind", new T(l.Kind switch { "family" => "kind.family", "core" => "kind.core", _ => "kind.foreign" })),
            ("col.state", StackTags.Of(l.Tag)),
            ("col.containers", new Text(l.Running + "/" + l.Total)),
            ("col.cpu", new Written((ref Html h) => Fmt.Percent(ref h, l.Cpu))),
            ("col.ram", Size(l.Mem)),
            ("col.update", new UpdateHint(l.Update)),
        };
        if (l.Address is { } address) facts.Add(("col.address", Mono(address)));
        var open = Open(path);
        var buttons = new List<IComponent>();
        var canAct = canWrite && l.CanAct;
        if (canAct && l.Running == 0) { buttons.Add(new PostButton(path, "act.start") { Kind = ButtonKind.Primary, Mini = false, IconName = "bolt", Fields = [("do", "start")] }); open = new LinkButton(path, "row.open", ButtonKind.Quiet) { IconName = Ic.Eye }; }
        buttons.Add(open);
        if (canAct && l.Running > 0)
        {
            buttons.Add(new LinkButton(path + "/confirm/restart", "act.restart", ButtonKind.Quiet) { IconName = Ic.Refresh });
            buttons.Add(new LinkButton(path + "/confirm/stop", "act.stop", ButtonKind.Quiet) { IconName = "power" });
        }
        return new SidePanel(closeHref, new FactList(facts)) { Title = l.Name == StackMath.Apps ? null : l.Name, TitleKey = l.Name == StackMath.Apps ? "stack.apps" : null, Foot = Explorer.PanelFoot([.. buttons]) };
    }

    // ------------------------------------------------------------------ containers

    public static string ContainerPath(string name) => "/containers/" + name;

    public static SidePanel Container(ContainerLine l, HostLoad? host, bool canWrite, string closeHref)
    {
        var c = l.Row;
        var path = ContainerPath(c.Name);
        var facts = new List<(string, IComponent)>
        {
            ("col.state", StackTags.Of(l.Tag)),
            ("col.health", new T(Display.HealthKey(c.Health))),
            ("col.stack", Link("/stacks/" + l.Stack, StackWords(l.Stack))),
            ("col.image", Mono(ContainerBodies.ImageText(c))),
        };
        if (ContainerBodies.PortsText(c.Ports) is { Length: > 0 } ports) facts.Add(("col.ports", Mono(ports)));
        if (c.Running) facts.Add(("col.uptime", new AgoText(c.StartedAt)));
        if (l.Load is { } load)
        {
            facts.Add(("col.cpu", new Written((ref Html h) => Fmt.Percent(ref h, StackMath.CpuShare(load, host)))));
            facts.Add(("col.ram", Size(load.MemUsed)));
        }
        // the action that fits comes first: a stopped container is started (and the page is the quiet one), a running one is opened, restarted or stopped
        var open = Open(path);
        var buttons = new List<IComponent>();
        var canAct = canWrite && l.CanAct;
        if (canAct && !c.Running) { buttons.Add(new PostButton(path, "act.start") { Kind = ButtonKind.Primary, Mini = false, IconName = "bolt", Fields = [("do", "start")] }); open = new LinkButton(path, "row.open", ButtonKind.Quiet) { IconName = Ic.Eye }; }
        buttons.Add(open);
        buttons.Add(new LinkButton(path + "?tab=logs", "container.tab_logs", ButtonKind.Quiet) { IconName = "list" });
        if (canAct && c.Running)
        {
            buttons.Add(new LinkButton(path + "/confirm/restart", "act.restart", ButtonKind.Quiet) { IconName = Ic.Refresh });
            buttons.Add(new LinkButton(path + "/confirm/stop", "act.stop", ButtonKind.Quiet) { IconName = "power" });
        }
        return new SidePanel(closeHref, new FactList(facts)) { Title = c.Name, Foot = Explorer.PanelFoot([.. buttons]) };
    }

    // ------------------------------------------------------------------ images

    public static string ImagePath(string hex) => "/images/" + hex;

    public static SidePanel Image(ImageLine l, bool canWrite, string closeHref)
    {
        var i = l.Image;
        var hex = Explorer.Hex(i.Id);
        var digest = Explorer.Hex(i.Fingerprints.Count > 0 ? i.Fingerprints[0] : i.Id);
        var facts = new List<(string, IComponent)>
        {
            ("col.size", Size(i.Size)),
            ("col.digest", Mono(digest[..Math.Min(12, digest.Length)])),
            ("col.created", MachineBuild.Time(i.Created) is { } at ? new Moment(at) : new Text("–")),
            ("col.used_by", Users(l.UsedBy)),
        };
        var buttons = new List<IComponent>();
        if (canWrite)
        {
            if (!l.Dangling) buttons.Add(new LinkButton(ImagePath(hex) + "/confirm/pull", "act.pull", ButtonKind.Primary) { IconName = "download" });
            buttons.Add(new LinkButton(ImagePath(hex) + "/confirm/remove", "act.remove", ButtonKind.QuietDanger) { IconName = Ic.Trash });
        }
        var panel = new SidePanel(closeHref, new FactList(facts)) { Foot = buttons.Count > 0 ? Explorer.PanelFoot([.. buttons]) : null };
        return l.Dangling ? new SidePanel(closeHref, new FactList(facts)) { TitleKey = "images.dangling_name", Foot = panel.Foot } : new SidePanel(closeHref, new FactList(facts)) { Title = i.Tags[0], Foot = panel.Foot };
    }

    // ------------------------------------------------------------------ volumes

    public static string VolumePath(string name) => "/volumes/" + name;

    public static SidePanel Volume(VolumeLine l, bool canWrite, string closeHref)
    {
        var v = l.Volume;
        var facts = new List<(string, IComponent)>
        {
            ("col.size", Size(v.Size)),
            ("col.stack", l.Stack is { } s ? Link("/stacks/" + s, StackWords(s)) : new Text("–")),
            ("col.used_by", Users(l.UsedBy)),
            ("col.last_copy", new AgoText(l.LastCopy)),
        };
        if (v.Driver is { } d) facts.Add(("col.driver", new Text(d)));
        if (v.Mountpoint is { } m) facts.Add(("col.mountpoint", Mono(m)));
        var buttons = new List<IComponent>();
        if (canWrite)
        {
            buttons.Add(new LinkButton(VolumePath(v.Name) + "/confirm/copy", "act.copy", ButtonKind.Primary) { IconName = "copy" });
            if (l.CanDelete) buttons.Add(new LinkButton(VolumePath(v.Name) + "/confirm/delete", "act.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash });
        }
        return new SidePanel(closeHref, new FactList(facts)) { Title = v.Name, Foot = buttons.Count > 0 ? Explorer.PanelFoot([.. buttons]) : null };
    }
}

/// <summary>The panel of a stack, as the answer to a click on a row (script). Reads the same service and permission as the list.</summary>
[Part("/panels/stacks/{id}", "docker.read")]
public sealed class StackPanelPart(ReadOverview read) : Part
{
    private StackLine? _line;
    private bool _canWrite;

    public override string? TitleKey => "stacks.title";

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        var result = await c.Run(read, new StackFilter());
        if (!result.Ok) { c.Fail(result.Error!); return; }
        if (!Guid.TryParse(c.Route("id"), out var id) || result.Value.Stacks.FirstOrDefault(s => RowIds.Of(ListPanels.StackPath(s.Name)) == id) is not { } line) { c.Fail(Base.Core.Error.NotFound()); return; }
        _line = line;
    }

    public override IComponent Define() => ListPanels.Stack(_line!, _canWrite, "/stacks");
}

[Part("/panels/containers/{id}", "docker.read")]
public sealed class ContainerPanelPart(ReadContainers read) : Part
{
    private ContainerLine? _line;
    private HostLoad? _host;
    private bool _canWrite;

    public override string? TitleKey => "containers.title";

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        var result = await c.Run(read, new ContainerFilter());
        if (!result.Ok) { c.Fail(result.Error!); return; }
        if (!Guid.TryParse(c.Route("id"), out var id) || result.Value.Lines.FirstOrDefault(l => RowIds.Of(ListPanels.ContainerPath(l.Row.Name)) == id) is not { } line) { c.Fail(Base.Core.Error.NotFound()); return; }
        _line = line; _host = result.Value.Host;
    }

    public override IComponent Define() => ListPanels.Container(_line!, _host, _canWrite, "/containers");
}

[Part("/panels/images/{id}", "docker.read")]
public sealed class ImagePanelPart(ReadImages read) : Part
{
    private ImageLine? _line;
    private bool _canWrite;

    public override string? TitleKey => "images.title";

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        var result = await c.Run(read, new ImageFilter());
        if (!result.Ok) { c.Fail(result.Error!); return; }
        if (!Guid.TryParse(c.Route("id"), out var id) || result.Value.Lines.FirstOrDefault(l => RowIds.Of(ListPanels.ImagePath(Explorer.Hex(l.Image.Id))) == id) is not { } line) { c.Fail(Base.Core.Error.NotFound()); return; }
        _line = line;
    }

    public override IComponent Define() => ListPanels.Image(_line!, _canWrite, "/images");
}

[Part("/panels/volumes/{id}", "docker.read")]
public sealed class VolumePanelPart(ReadVolumes read) : Part
{
    private VolumeLine? _line;
    private bool _canWrite;

    public override string? TitleKey => "volumes.title";

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        var result = await c.Run(read, new VolumeFilter());
        if (!result.Ok) { c.Fail(result.Error!); return; }
        if (!Guid.TryParse(c.Route("id"), out var id) || result.Value.Lines.FirstOrDefault(l => RowIds.Of(ListPanels.VolumePath(l.Volume.Name)) == id) is not { } line) { c.Fail(Base.Core.Error.NotFound()); return; }
        _line = line;
    }

    public override IComponent Define() => ListPanels.Volume(_line!, _canWrite, "/volumes");
}
