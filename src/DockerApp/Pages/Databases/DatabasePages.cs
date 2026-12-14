using Base.Core;
using Base.Service;
using Base.Ui;
using static DockerApp.Databases.Answers;

namespace DockerApp.Databases;

/// <summary>The databases of the apps on the shared server: size, connections against the limit, the time limit of a statement. Reads one service, from memory. Whoever may write sees the links to make and to remove.</summary>
[Page("/databases", "docker.read")]
public sealed class DatabasesPage(ReadDatabases read) : Page
{
    private DatabasesView _view = DatabasesView.NotRead;
    private bool _canWrite;

    private static string Path(DatabaseRow r) => "/databases/" + r.App;

    private static readonly Column<DatabaseRow>[] Columns =
    [
        new("db.col.app", static (ref Html h, DatabaseRow r) => h.Text(r.App)) { Link = static (ref Html h, DatabaseRow r) => h.Set(Attr.Href, "/databases?" + TablePanel<DatabaseRow>.Query + "=" + RowIds.Of(Path(r))) },
        new("db.col.database", static (ref Html h, DatabaseRow r) => { h.Open(Tag.Span); h.Class("mono"u8); h.Text(r.Database.Length == 0 ? "–" : r.Database); h.Close(Tag.Span); }) { From = ColumnFrom.M, PhoneHide = true },
        new("db.col.size", static (ref Html h, DatabaseRow r) => h.Bytes(r.SizeBytes)) { End = true },
        new("db.col.connections", static (ref Html h, DatabaseRow r) => { h.Num(r.Connections); h.Text(" / "); if (r.ConnectionLimit < 0) h.Text("∞"); else h.Num(r.ConnectionLimit); }) { End = true },
        new("db.col.statement", static (ref Html h, DatabaseRow r) => h.Text(r.Statement ?? "–")) { From = ColumnFrom.L, PhoneHide = true, End = true },
    ];

    private static readonly TableMenu<DatabaseRow> Menu = new(static r => RowIds.Of(Path(r)), MenuItem.Link("db.limit", "/go/" + TableMenu<DatabaseRow>.IdMark + "/limit-db", Ic.Sliders), MenuItem.Separator(), MenuItem.Link("db.remove", "/go/" + TableMenu<DatabaseRow>.IdMark + "/remove-db", Ic.Trash, danger: true));

    private static string ErrorKey(string code) => code switch { "unreachable" => "db.err.unreachable", "refused" => "db.err.refused", "setting" => "db.err.setting", _ => "db.err.not_read" };

    private Guid? _open;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
        if (Guid.TryParse(c.Query(TablePanel<DatabaseRow>.Query), out var id)) _open = id;
    }

    /// <summary>The facts of a database and its way to be removed, in the side panel (UI-22).</summary>
    public static SidePanel Panel(DatabaseRow r, bool canWrite)
    {
        var facts = new List<(string, IComponent)>
        {
            ("db.col.database", new El(Tag.Span, new Text(r.Database.Length == 0 ? "–" : r.Database)).Class("mono")),
            ("db.col.size", new Written((ref Html h) => Fmt.Bytes(ref h, r.SizeBytes))),
            ("db.col.connections", new Text(r.Connections + " / " + (r.ConnectionLimit < 0 ? "∞" : r.ConnectionLimit.ToString(System.Globalization.CultureInfo.InvariantCulture)))),
            ("db.col.statement", new Text(r.Statement ?? "–")),
        };
        return new SidePanel("/databases", new FactList(facts)) { Title = r.App, Foot = canWrite ? Explorer.PanelFoot(new LinkButton("/databases/" + r.App + "/limit", "db.limit", ButtonKind.Quiet) { IconName = Ic.Sliders }, new LinkButton("/databases/" + r.App + "/remove", "db.remove", ButtonKind.QuietDanger) { IconName = Ic.Trash }) : null };
    }

    public override void Define(PageBody page)
    {
        page.Title("db.title").Sub("db.sub");
        if (_view.Error is { } error) page.Add(new Notice(_view.Databases.Count == 0 ? "danger" : "warn", new T(ErrorKey(error))));
        if (!_view.Configured && _view.Error is null)
        {
            page.Add(new EmptyState(Ic.Monitor, "db.none", "db.none.text"));
            return;
        }
        var foot = _view.Server is { } server ? new El(Tag.Div, new Say("table.shown", ("n", _view.Databases.Count.ToString(System.Globalization.CultureInfo.InvariantCulture))), new TWith("db.server", "server", server)).Class("table-foot-row") : null;
        var open = _open;
        page.Add(new Table<DatabaseRow>(_view.Databases, Columns, "db.empty")
        {
            LabelKey = "db.title", Explorer = true, Key = "databases", Foot = foot,
            Panel = new TablePanel<DatabaseRow>("/panels/databases/", "", static r => RowIds.Of(Path(r))) { IsOpen = r => RowIds.Of(Path(r)) == open },
            RowMenu = _canWrite ? Menu : null,
        });
        if (_open is { } id && _view.Databases.FirstOrDefault(r => RowIds.Of(Path(r)) == id) is { } row) page.Add(Panel(row, _canWrite));
        if (_canWrite && _view.Configured) page.Add(new ActionBar(null, null, new LinkButton("/databases/new", "db.new", ButtonKind.Primary) { IconName = Ic.Plus }) { Pill = true, InHeadWide = true });
    }
}

/// <summary>The panel of a database as the answer to a click on a row (script); the same service and permission as the list.</summary>
[Part("/panels/databases/{id}", "docker.read")]
public sealed class DatabasePanelPart(ReadDatabases read) : Part
{
    private DatabaseRow? _row;
    private bool _canWrite;

    public override string? TitleKey => "db.title";

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        if (!Guid.TryParse(c.Route("id"), out var id) || result.Value.Databases.FirstOrDefault(r => RowIds.Of("/databases/" + r.App) == id) is not { } row) { c.Fail(Error.NotFound()); return; }
        _row = row;
    }

    public override IComponent Define() => DatabasesPage.Panel(_row!, _canWrite);
}

internal static class Answers
{
    /// <summary>A wrong field is shown at its field; an error that belongs to no field (a refusal) at the top of the form, and the form keeps what was typed.</summary>
    public static PageResult Failed(Error error) => error.Fields is null ? PageResult.Again(error) : PageResult.From(error);
}

/// <summary>Makes an app's database. The password is shown ONCE, on the answer of the post (the page is rendered as the post left it; nothing is kept for a later visit). A step with a step-up (AUTH-15).</summary>
[Page("/databases/new", "docker.write", MaxBody = 4096, KeepOnStepUp = ["app", "connections", "statement"])]
public sealed class DatabaseNewPage(MakeDatabase make) : Page
{
    private MadeDatabase? _made;

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    private static int? Num(string s) => int.TryParse(s.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : s.Trim().Length == 0 ? null : -1;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(make, new MakeDatabaseInput(form.Get("app").Trim(), Num(form.Get("connections")), Num(form.Get("statement"))));
        if (!result.Ok) return Failed(result.Error!);
        _made = result.Value;
        return PageResult.Render();
    }

    public override void Define(PageBody page)
    {
        page.Title("db.new").Back("/databases").Layout("narrow stack");
        if (_made is { } made)
        {
            page.Add(new Card("db.made_title",
                new El(Tag.P, new TWith("db.made_text", "database", made.Database)).Class("muted"),
                new El(Tag.P, new TWith("db.user_is", "user", made.Role)).Class("muted"),
                new CopyText(made.Password, "db.password_copy"),
                new El(Tag.P, new T("db.password_once")).Class("muted")));
            page.Add(new ActionBar(null, null, new LinkButton("/databases", "db.done", ButtonKind.Primary) { IconName = "check" }) { Pill = true });
            return;
        }
        page.Add(new Card(null,
            new ProblemNotice(Form.Problem),
            new Form("/databases/new",
                new FormControl("app", "db.app", Form, maxLength: 32, start: "").Required().Hint("db.app_hint").Hints("off").Raw(),
                new FormControl("connections", "db.connections", Form, ControlKind.Number, start: DbLimits.Default.Connections.ToString()).Range("2", "100").Hint("db.connections_hint"),
                new FormControl("statement", "db.statement", Form, ControlKind.Number, start: DbLimits.Default.StatementSeconds.ToString()).Range("1", "3600").Hint("db.statement_hint")) { Id = "db-new" }));
        // the one main action is the pill's (UI-25, UI-26); its button names the form, so it works without script
        page.Add(new ActionBar(null, null, new LinkButton("/databases", "common.cancel", ButtonKind.Quiet) { IconName = "x" }, new Button("db.make", ButtonKind.Primary) { FormId = "db-new", IconName = "check" }) { Pill = true });
    }
}

/// <summary>Changes the connection limit of an app's role: one number and one button. When the app's pool size follows (a store app with a shared database) the button says that the app restarts.</summary>
[Page("/databases/{app}/limit", "docker.write", MaxBody = 4096)]
public sealed class DatabaseLimitPage(ReadDatabaseLimit read, SetDatabaseLimit set) : Page
{
    private string _app = "";
    private LimitView? _view;

    public override async ValueTask Load(PageContext c)
    {
        _app = c.Route("app") ?? "";
        var result = await c.Run(read, new ReadLimitInput(_app));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    private static int? Num(string s) => int.TryParse(s.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : s.Trim().Length == 0 ? null : -1;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(set, new SetLimitInput(c.Route("app") ?? "", Num(form.Get("connections"))));
        if (!result.Ok) return Failed(result.Error!);
        return PageResult.Redirect("/databases", result.Value.Follow switch { "restarting" => "db.limit_restarting", "kept" => "db.limit_kept", _ => "db.limit_set" });
    }

    public override void Define(PageBody page)
    {
        var restarts = _view?.Restarts == true;
        page.Title("db.limit_title").Back("/databases").Layout("narrow stack");
        page.Add(new Card(null,
            new ProblemNotice(Form.Problem),
            restarts ? new Notice("warn", new T("db.limit_restarts")) : new El(Tag.P, new T("db.limit_only")).Class("muted"),
            new Form("/databases/" + _app + "/limit",
                new FormControl("connections", "db.connections", Form, ControlKind.Number, start: (_view is { Limit: >= DbLimits.MinConnections } v ? v.Limit : DbLimits.Default.Connections).ToString(System.Globalization.CultureInfo.InvariantCulture))
                    .Range(DbLimits.MinConnections.ToString(System.Globalization.CultureInfo.InvariantCulture), DbLimits.MaxConnections.ToString(System.Globalization.CultureInfo.InvariantCulture)).Hint("db.connections_hint")) { Id = "db-limit" }));
        page.Add(new ActionBar(null, null, new LinkButton("/databases", "common.cancel", ButtonKind.Quiet) { IconName = "x" }, new Button(restarts ? "db.limit_go_restart" : "db.limit_go", ButtonKind.Primary) { FormId = "db-limit", IconName = "check" }) { Pill = true });
    }
}

/// <summary>Removes an app's databases and user: the app's id typed again, a step with a step-up, refused while a container of the app still runs.</summary>
[Page("/databases/{app}/remove", "docker.write", MaxBody = 4096, KeepOnStepUp = ["typed"])]
public sealed class DatabaseRemovePage(ReadDatabases read, RemoveDatabase remove) : Page
{
    private string _app = "";
    private DatabaseRow? _row;

    public override async ValueTask Load(PageContext c)
    {
        _app = c.Route("app") ?? "";
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _row = result.Value.Databases.FirstOrDefault(r => r.App == _app);
        if (_row is null) c.Fail(Error.NotFound());
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(remove, new RemoveDatabaseInput(c.Route("app") ?? "", form.Get("typed")));
        return result.Ok ? PageResult.Redirect("/databases", "db.removed") : Failed(result.Error!);
    }

    public override void Define(PageBody page)
    {
        page.Title("db.remove_title").Back("/databases").Layout("narrow stack");
        page.Add(new Card(null,
            new ProblemNotice(Form.Problem),
            new Notice("danger", new TWith("db.remove_text", "database", _row is { Database.Length: > 0 } ? _row.Database : _row?.Role ?? _app)),
            new Form("/databases/" + _app + "/remove",
                new FormControl("typed", "db.typed", Form, maxLength: 32, start: "").Required().Hint("db.typed_hint").Hints("off").Raw()) { Id = "db-remove" }));
        page.Add(new ActionBar(null, null, new LinkButton("/databases", "common.cancel", ButtonKind.Quiet) { IconName = "x" }, new Button("db.remove", ButtonKind.Danger) { FormId = "db-remove", IconName = Ic.Trash }) { Pill = true });
    }
}
