using Base.Core;
using Base.Ui;
using DockerApp.Actions;
using DockerApp.Databases;
using DockerApp.Machine;

namespace DockerApp.Networks;

/// <summary>The explorer table of the networks (decision 87, owner's decision 11 of 9 Dec 2026): name, kind, address range, how many containers, which ones, and whether the network has a way out. A click on the name opens the page of the network.</summary>
public static class NetworkTable
{
    public static readonly IReadOnlyDictionary<string, Func<NetworkLine, IComparable>> Sorts = new Dictionary<string, Func<NetworkLine, IComparable>>
    {
        ["name"] = l => l.Network.Name, ["driver"] = l => l.Network.Driver ?? "", ["subnet"] = l => l.Network.Subnet ?? "~", ["count"] = l => l.Users.Count, ["access"] = l => l.Network.Internal ? 0 : 1,
    };

    public static readonly IReadOnlyDictionary<string, string> SortKeys = Sorts.Keys.ToDictionary(k => k, k => k);

    public static string Path(string name) => "/networks/" + name;

    private static Guid Id(NetworkLine l) => RowIds.Of(Path(l.Network.Name));

    /// <summary>The words of the access: internal (no way out) or open. Written by the table and by the page of a network.</summary>
    public static void Access(ref Html h, bool isInternal)
    {
        if (isInternal) StateTag.Write(ref h, "warn", "net.access.internal", null, "lock");
        else StateTag.Write(ref h, "hidden", "net.access.open", null, "globe");
    }

    /// <summary>The same tag as a component, for the facts of the page of a network.</summary>
    public static IComponent AccessTag(bool isInternal) => isInternal ? new StateTag("warn") { TextKey = "net.access.internal", Icon = "lock" } : new StateTag("hidden") { TextKey = "net.access.open", Icon = "globe" };

    private static void Users(ref Html h, NetworkLine l)
    {
        if (l.Users.Count == 0) { h.T("net.users.none"); return; }
        var (names, more) = NetworkRules.FirstUsers(l.Users);
        h.Open(Tag.Span); h.Set(Attr.Title, string.Join(", ", l.Users.Select(u => u.Name))); h.Text(string.Join(", ", names));
        if (more > 0) { h.Open(Tag.Span); h.Class("cl-more"u8); h.Text(" +"); h.Num(more); h.Close(Tag.Span); }
        h.Close(Tag.Span);
    }

    private static readonly Column<NetworkLine>[] Columns =
    [
        new("col.name", static (ref Html h, NetworkLine l) => h.Text(l.Network.Name)) { Link = static (ref Html h, NetworkLine l) => h.Set(Attr.Href, Path(l.Network.Name)), SortKey = "name" },
        new("col.kind", static (ref Html h, NetworkLine l) => h.Text(l.Network.Driver ?? "–")) { Hideable = true, PhoneHide = true, SortKey = "driver", From = ColumnFrom.M },
        new("col.subnet", static (ref Html h, NetworkLine l) => { if (l.Network.Subnet is { } s) { h.Open(Tag.Span); h.Class("mono"u8); h.Text(s); h.Close(Tag.Span); } else h.Text("–"); }) { Hideable = true, PhoneHide = true, SortKey = "subnet", From = ColumnFrom.M },
        new("col.containers", static (ref Html h, NetworkLine l) => { h.Num(l.Users.Count); h.Text(" "); h.Plural("net.containers", l.Users.Count); }) { End = true, SortKey = "count" },   // F22: "0 containers", not a bare number on the phone line
        new("col.which_containers", static (ref Html h, NetworkLine l) => Users(ref h, l)) { Hideable = true, PhoneHide = true, From = ColumnFrom.L },
        new("col.access", static (ref Html h, NetworkLine l) => Access(ref h, l.Network.Internal)) { State = true, SortKey = "access" },
    ];

    private static string Go(string what) => "/go/" + TableMenu<NetworkLine>.IdMark + "/" + what;

    private static readonly TableMenu<NetworkLine> MenuRead = new(Id, MenuItem.Link("row.open", Go("page"), Ic.Eye));

    private static readonly TableMenu<NetworkLine> MenuWrite = new(Id, MenuItem.Link("row.open", Go("page"), Ic.Eye), MenuItem.Separator(), MenuItem.Link("act.remove", Go("remove"), Ic.Trash, danger: true));

    /// <summary>The two fixed places of a row (UI-19): see it, and delete it when nothing is on it and it is not one of Docker's own.</summary>
    private static void Slots(ref Html h, NetworkLine l, bool canWrite)
    {
        var id = Id(l);
        RowAction.Link(ref h, "/go/", id, "/page", "row.open", Ic.Eye);
        if (canWrite && l.CanDelete) RowAction.Link(ref h, "/go/", id, "/remove", "act.remove", Ic.Trash, RowKind.Danger); else RowAction.Gap(ref h);
    }

    public static Table<NetworkLine> Build(IReadOnlyList<NetworkLine> lines, bool canWrite, IComponent empty, IComponent head, IComponent foot, TableSort sort) =>
        new(lines, Columns, "net.none")
        {
            LabelKey = "net.label", Explorer = true, Key = "networks", Head = head, Foot = foot, Sort = sort, Empty = empty,
            RowMenu = canWrite ? MenuWrite : MenuRead, Actions = (ref Html h, NetworkLine l) => Slots(ref h, l, canWrite),
        };
}

/// <summary>The words of the page that explain what a network is (the owner's wish: plain words with a short explanation on each page).</summary>
internal static class NetworkWords
{
    public static IComponent Help(string key) => new Notice("info", new El(Tag.B, new T("net.help.lead")), new Text(" "), new T(key));
}

/// <summary>
/// The networks (decision 87): every network of the machine as one explorer table with a search, and a button for a new one. Docker is asked at each visit (one list, one look at each network).
/// </summary>
[Page("/networks", "docker.read")]
public sealed class NetworksPage(ReadNetworks read) : Page
{
    private NetworksView _view = NetworksView.NotRead;
    private string? _query;
    private bool _canWrite;
    private (string Key, bool Descending) _sort = ("name", false);

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        _query = c.Query("q") is { Length: > 0 and <= 80 } q ? q : null;
        _sort = Explorer.ParseSort(c, NetworkTable.SortKeys, "name");
        var result = await c.Run(read, new NetworkFilter(_query));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value with { Lines = Explorer.Sorted(result.Value.Lines, _sort.Key, _sort.Descending, NetworkTable.Sorts) };
    }

    private string Here(bool withSort = true) => Explorer.Address("/networks", ("q", _query), ("sort", withSort && _sort != ("name", false) ? _sort.Key : null), ("dir", withSort && _sort != ("name", false) ? (_sort.Descending ? "desc" : "asc") : null));

    public override void Define(PageBody page)
    {
        page.Title("net.title").Sub("net.sub");
        page.Add(NetworkWords.Help("net.help"));
        if (_view.Error is { } error) { page.Add(new Notice("danger", new T(Display.ErrorKey(error)))); return; }
        List<(string, string)> keep = [];
        if (_sort != ("name", false)) { keep.Add(("sort", _sort.Key)); keep.Add(("dir", _sort.Descending ? "desc" : "asc")); }
        // "New network" is the action pill's, not the bar's (it stood twice)
        var head = Explorer.Head("net.search", "/networks", _query, "net.search", keep, null);
        page.Add(NetworkTable.Build(_view.Lines, _canWrite, new EmptyState(Ic.Search, "net.none", "net.none.text"), head, Explorer.Foot(_view.Lines.Count, null, new El(Tag.Span, new SayAt("net.read_at", "when", _view.At)).Class("muted")), new TableSort(_sort.Key, _sort.Descending, Here(false))));
        if (_canWrite) page.Add(new ActionBar(null, null, new LinkButton("/networks/new", "net.new", ButtonKind.Primary) { IconName = Ic.Plus }) { Pill = true });
    }
}

/// <summary>One network: what it is, what it means in plain words, and the containers on it (each a link to its page when the app shows it). A person who may write finds the way to delete it in the pill.</summary>
[Page("/networks/{name}", "docker.read", MaxBody = 4096)]
public sealed class NetworkPage(ReadNetworks read) : Page
{
    private NetworkLine _line = null!;
    private string? _error;      // Docker did not answer: the page says so in words instead of a bare failure
    private bool _canWrite;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        var result = await c.Run(read, new NetworkFilter(null, c.Route("name")));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        if (result.Value.Error is { } error) { _error = error; return; }
        _line = result.Value.Lines[0];
    }

    private static readonly Column<NetworkUser>[] UserColumns =
    [
        new("col.name", static (ref Html h, NetworkUser u) => h.Text(u.Name)) { Link = static (ref Html h, NetworkUser u) => { if (u.Shown) h.Set(Attr.Href, "/containers/" + Uri.EscapeDataString(u.Name)); } },
        new("col.ip", static (ref Html h, NetworkUser u) => { if (u.Address is { } a) { h.Open(Tag.Span); h.Class("mono"u8); h.Text(a); h.Close(Tag.Span); } else h.Text("–"); }),
    ];

    public override void Define(PageBody page)
    {
        if (_error is not null) { page.Title("net.title").Back("/networks"); page.Add(new Notice("warn", new T(Display.ErrorKey(_error)))); return; }
        var n = _line.Network;
        page.TitleOf(n.Name).Back("/networks");
        page.Sub(_line.Predefined ? "net.sub_predefined" : n.Stack is not null ? "net.sub_stack" : "net.sub_own");
        page.Add(NetworkWords.Help(n.Internal ? "net.help.internal" : "net.help.open"));
        if (_line.Predefined) page.Add(new Notice("info", new T("net.predefined")));
        var facts = new List<El>
        {
            KitParts.Kv(new T("col.access"), NetworkTable.AccessTag(n.Internal)),
            KitParts.Kv(new T("col.kind"), new Text(n.Driver ?? "–")),
            KitParts.Kv(new T("col.subnet"), n.Subnet is { } s ? new El(Tag.Span, new Text(s)).Class("mono") : new Text("–")),
            KitParts.Kv(new T("col.stack"), n.Stack is { } stack ? new El(Tag.A, new Text(stack)).Set(Attr.Href, "/stacks/" + Uri.EscapeDataString(stack)) : new T("net.no_stack")),
            KitParts.Kv(new T("col.containers"), new Text(_line.Users.Count.ToString(System.Globalization.CultureInfo.InvariantCulture))),
        };
        page.Add(new Card("net.facts", KitParts.Values([.. facts])));
        page.Add(new Table<NetworkUser>(_line.Users, UserColumns, "net.users.none") { LabelKey = "net.users.label", Empty = new EmptyState(Ic.Search, "net.users.none", "net.users.none.text") });
        if (_canWrite && _line.CanDelete) page.Add(new ActionBar(null, null, new LinkButton("/networks/" + n.Name + "/confirm/remove", "act.remove", ButtonKind.QuietDanger) { IconName = Ic.Trash }) { Pill = true });
    }
}

/// <summary>A new network: its name and whether it has no way out. The post starts a job and leads to its page.</summary>
[Page("/networks/new", "docker.write", MaxBody = 4096, KeepOnStepUp = ["name", "internal"])]
public sealed class NetworkNewPage(CreateNetwork create) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(create, new NewNetwork(form.Get("name").Trim(), form.Get("internal") is { Length: > 0 } and not "0" and not "false"));
        return result.Ok ? PageResult.Redirect("/actions/" + result.Value.Id) : Answers.Failed(result.Error!);
    }

    public override void Define(PageBody page)
    {
        page.Title("net.new").Back("/networks").Layout("narrow stack");
        page.Add(NetworkWords.Help("net.new.help"));
        page.Add(new Card(null,
            new ProblemNotice(Form.Problem),
            new Form("/networks/new",
                new FormControl("name", "net.field.name", Form, maxLength: 63, start: "").Required().Hint("net.field.name_hint").Hints("off").Raw(),
                new FormCheck("internal", "net.field.internal", Form)) { Id = "net-new" }));
        page.Add(new El(Tag.P, new T("net.field.internal_hint")).Class("muted"));
        page.Add(new ActionBar(null, null, new LinkButton("/networks", "common.cancel", ButtonKind.Quiet) { IconName = "x" }, new Button("net.make", ButtonKind.Primary) { FormId = "net-new", IconName = "check" }) { Pill = true });
    }
}

/// <summary>The question before a network is deleted (the same kind of page as the one before an image is removed): what is lost (nothing but the network), and why it cannot go when it is one of Docker's own, has a container on it or is the core's.</summary>
[Page("/networks/{name}/confirm/remove", "docker.write", MaxBody = 4096)]
public sealed class NetworkConfirmPage(ReadNetworks read, RemoveNetwork remove) : Page
{
    private NetworkLine _line = null!;
    private string? _error;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, new NetworkFilter(null, c.Route("name")));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        if (result.Value.Error is { } error) { _error = error; return; }
        _line = result.Value.Lines[0];
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(remove, new NetworkName(c.Route("name") ?? ""));
        return result.Ok ? PageResult.Redirect("/actions/" + result.Value.Id) : Answers.Failed(result.Error!);
    }

    public override void Define(PageBody page)
    {
        if (_error is not null) { page.Title("net.confirm.title").Back("/networks"); page.Add(new Notice("warn", new T(Display.ErrorKey(_error)))); return; }
        var n = _line.Network;
        var back = NetworkTable.Path(n.Name);
        var question = new List<IComponent> { new Muted(new TWith("net.confirm.text", "name", n.Name)) };
        var why = _line.Predefined ? "net.confirm.predefined" : _line.Users.Count > 0 ? "net.confirm.in_use" : !_line.CanDelete ? "net.confirm.protected" : null;
        if (why is not null)
        {
            question.Add(new Notice("warn", new T(why)));
            page.Title("net.confirm.title").AddDialog(new DialogCard("net.confirm.title", back, [.. question], [], [new LinkButton(back, "common.back", ButtonKind.Quiet) { IconName = Ic.Left }], size: 's'));
            return;
        }
        question.Add(new Muted("net.confirm.keeps"));
        page.Title("net.confirm.title").AddDialog(new ConfirmDialog("net.confirm.title", [.. question], "act.remove", "/networks/" + n.Name + "/confirm/remove", back, danger: true, icon: Ic.Trash));
    }
}
