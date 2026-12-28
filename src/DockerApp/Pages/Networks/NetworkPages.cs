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
        if (l.Users.Count == 0) return;
        var (names, more) = NetworkRules.FirstUsers(l.Users);
        h.Open(Tag.Span); h.Set(Attr.Title, string.Join(", ", l.Users.Select(u => u.Name))); h.Text(string.Join(", ", names));
        if (more > 0) { h.Open(Tag.Span); h.Class("cl-more"u8); h.Text(" +"); h.Num(more); h.Close(Tag.Span); }
        h.Close(Tag.Span);
    }

    private static readonly Column<NetworkLine>[] Columns =
    [
        new("col.name", static (ref Html h, NetworkLine l) => Lists.Name(ref h, l.Network.Name)) { Link = static (ref Html h, NetworkLine l) => h.Set(Attr.Href, Path(l.Network.Name)), SortKey = "name" },
        new("col.access", static (ref Html h, NetworkLine l) => Access(ref h, l.Network.Internal)) { State = true, SortKey = "access" },
        new("col.containers", static (ref Html h, NetworkLine l) => { h.Num(l.Users.Count); h.Text(" "); h.Plural("net.containers", l.Users.Count); }) { End = true, SortKey = "count", Width = ColumnWidth.Narrow },   // F22: "0 containers", not a bare number on the phone line
        new("col.which_containers", static (ref Html h, NetworkLine l) => Users(ref h, l)) { PhoneHide = true, Wrap = true, Width = ColumnWidth.Narrow, Priority = ColumnPriority.Medium },
        new("col.subnet", static (ref Html h, NetworkLine l) => { if (l.Network.Subnet is { } s) new MonoText(s).Write(ref h); }) { PhoneHide = true, SortKey = "subnet", Width = ColumnWidth.Narrow, Priority = ColumnPriority.Medium },
        new("col.kind", static (ref Html h, NetworkLine l) => h.Text(l.Network.Driver ?? "")) { PhoneHide = true, SortKey = "driver", Priority = ColumnPriority.Low, Width = ColumnWidth.Small },
    ];

    private static string Go(string what) => "/go/" + TableMenu<NetworkLine>.IdMark + "/" + what;

    private static readonly TableMenu<NetworkLine> Menu = new(Id, MenuItem.Link("row.open", Go("page"), Ic.Eye), MenuItem.Post("act.remove", Go("remove"), Signs.Remove, true, ("next", TableMenu<NetworkLine>.HereMark)).Only("remove"))
    { PhoneOnly = true };

    private static readonly TableMenu<NetworkLine> ReadMenu = new(Id, MenuItem.Link("row.open", Go("page"), Ic.Eye)) { PhoneOnly = true };

    public static Table<NetworkLine> Build(IReadOnlyList<NetworkLine> lines, bool canWrite, string here, IComponent empty, IComponent head, IComponent foot, TableSort sort) =>
        new(lines, Columns, "net.none")
        {
            LabelKey = "net.label", Explorer = true, Key = "networks", Head = head, Foot = foot, Sort = sort, Empty = empty,
            RowMenu = canWrite ? Menu with { Flags = l => l.CanDelete ? "remove" : "" } : ReadMenu,
            Actions = canWrite ? (ref Html h, NetworkLine l) =>
            {
                if (l.CanDelete) RowAction.Post(ref h, "/go/", Id(l), "/remove", "act.remove", Signs.Remove, RowKind.Danger, "do", "remove", here); else RowAction.Gap(ref h);
            } : null,
        };
}

/// <summary>The words of the page that explain what a network is (the owner's wish: plain words with a short explanation on each page).</summary>
internal static class NetworkWords
{
    public static IComponent Help(string key) => new Notice("info", new El(Tag.B, new T("net.help.lead")), new Text(" "), new T(key));
}

/// <summary>
/// The networks (decision 87): every network of the machine as base's explorer table with a search, filters for the way out and the use, and a button for a new one. Docker is asked at each visit (one list, one look at each network).
/// </summary>
[Page("/networks", "docker.read")]
public sealed class NetworksPage(ReadNetworks read, TextCatalog texts) : Page
{
    private NetworksView _view = NetworksView.NotRead;
    private IReadOnlyList<NetworkLine> _shown = [];
    private string _access = "", _use = "";
    private string? _query;
    private bool _canWrite;
    private (string Key, bool Descending) _sort = ("name", false);
    private FilterItem[] _filters = [];

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        _access = Lists.Pick(c.Query("a"), "open", "internal");
        _use = Lists.Pick(c.Query("f"), "used", "unused");
        _query = c.Query("q") is { Length: > 0 and <= 80 } q ? q : null;
        _sort = Explorer.ParseSort(c, NetworkTable.SortKeys, "name");
        var result = await c.Run(read, new NetworkFilter(_query));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
        _shown = Explorer.Sorted([.. _view.Lines.Where(l => (_access.Length == 0 || l.Network.Internal == (_access == "internal")) && (_use.Length == 0 || (l.Users.Count > 0) == (_use == "used")))], _sort.Key, _sort.Descending, NetworkTable.Sorts);
        var words = new Lists.Words(texts, c);
        _filters =
        [
            FilterItem.Select("a", "col.access", [words.Plain("", "chip.all"), words.Counted("open", "net.access.open", _view.Lines.Count(l => !l.Network.Internal)), words.Counted("internal", "net.access.internal", _view.Lines.Count(l => l.Network.Internal))], _access),
            FilterItem.Select("f", "col.stand", [words.Plain("", "chip.all"), words.Counted("used", "store.in_use", _view.Lines.Count(l => l.Users.Count > 0)), words.Counted("unused", "store.unused", _view.Lines.Count(l => l.Users.Count == 0))], _use),
        ];
    }

    private (string, string?)[] Words() => [("a", _access), ("f", _use), ("q", _query)];

    public override void Define(PageBody page)
    {
        page.Title("net.title").HeadUnseen().SearchInPage();
        if (_view.Error is { } error) { page.Add(new Notice("danger", new T(Display.ErrorKey(error)))); return; }
        page.Add(NetworkTable.Build(_shown, _canWrite, Lists.Address("/networks", _sort, Words()), new EmptyState(Ic.Search, "net.none", "net.none.text"), Lists.Bar("net.search", "/networks", _query, _filters, _sort),
            Lists.Foot(_shown.Count, _view.Lines.Count, null, new EngineLine(_view.At)), new TableSort(_sort.Key, _sort.Descending, Lists.Address("/networks", ("name", false), Words()))));
        // "New network" is the action pill's, not the bar's (it stood twice)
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
        new("col.ip", static (ref Html h, NetworkUser u) => { if (u.Address is { } a) { new MonoText(a).Write(ref h); } else h.Text("–"); }),
    ];

    public override void Define(PageBody page)
    {
        if (_error is not null) { page.Title("net.title").Back("/networks"); page.Add(new Notice("warn", new T(Display.ErrorKey(_error)))); return; }
        var n = _line.Network;
        page.TitleOf(n.Name).Back("/networks");
        page.Sub(_line.Predefined ? "net.sub_predefined" : n.Stack is not null ? "net.sub_stack" : "net.sub_own");
        if (_line.Predefined) page.Add(new Notice("info", new T("net.predefined")));
        var facts = new List<ValueLine>
        {
            new ValueLine(new T("col.access"), NetworkTable.AccessTag(n.Internal)),
            new ValueLine(new T("col.kind"), new Text(n.Driver ?? "–")),
            new ValueLine(new T("col.subnet"), n.Subnet is { } s ? new MonoText(s) : new Text("–")),
            new ValueLine(new T("col.stack"), n.Stack is { } stack ? new El(Tag.A, new Text(stack)).Set(Attr.Href, "/stacks/" + Uri.EscapeDataString(stack)) : new T("net.no_stack")),
            new ValueLine(new T("col.containers"), new Text(_line.Users.Count.ToString(System.Globalization.CultureInfo.InvariantCulture))),
        };
        page.Add(new Card("net.facts", new ValuesBox([.. facts])));
        page.Add(new Table<NetworkUser>(_line.Users, UserColumns, "net.users.none") { LabelKey = "net.users.label", Empty = new EmptyState(Ic.Search, "net.users.none", "net.users.none.text") });
        if (_canWrite && _line.CanDelete) page.Add(new ActionBar(null, null, new PostButton("/networks/" + n.Name + "/remove", "act.remove") { Kind = ButtonKind.QuietDanger, Mini = false, IconName = Signs.Remove }) { Pill = true, InHeadWide = true });
    }
}

/// <summary>A new network: its name and whether it has no way out. The post starts a job and leads to its page.</summary>
[Page("/networks/new", "docker.write", MaxBody = 4096)]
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
        page.Add(new Muted("net.field.internal_hint"));
        page.Add(new ActionBar(null, null, new LinkButton("/networks", "common.cancel", ButtonKind.Quiet) { IconName = "x" }, new Button("net.make", ButtonKind.Primary) { FormId = "net-new", IconName = "check" }) { Pill = true });
    }
}

/// <summary>Deletes a network: a small post from the page of the network or the list, no question (decision 165; nothing but the network is lost, and the service refuses one of Docker's own, one with a container on it and the core's, with its reason). The address only leads to the network.</summary>
[Page("/networks/{name}/remove", "docker.write", MaxBody = 4096)]
public sealed class NetworkRemovePage(RemoveNetwork remove, ActionRunner runner) : Page
{
    private string _name = "";

    public override ValueTask Load(PageContext c)
    {
        _name = c.Route("name") ?? "";
        if (c.Request.Method == "GET") c.Redirect(NetworkTable.Path(_name));
        return ValueTask.CompletedTask;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(remove, new NetworkName(c.Route("name") ?? ""));
        return result.Ok ? await Stay.Came(c, runner, form, "/networks", result.Value.Id) : Answers.Failed(result.Error!);
    }

    public override void Define(PageBody page) => ActionFailed.Define(page, _name, NetworkTable.Path(_name), Form.Problem);
}
