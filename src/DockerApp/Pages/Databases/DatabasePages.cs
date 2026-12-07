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

    private static readonly Column<DatabaseRow>[] Columns = Make(false), ColumnsWrite = Make(true);

    private static Column<DatabaseRow>[] Make(bool write)
    {
        var columns = new List<Column<DatabaseRow>>
        {
            new("db.col.app", static (ref Html h, DatabaseRow r) => h.Text(r.App)),
            new("db.col.database", static (ref Html h, DatabaseRow r) => { h.Open(Tag.Span); h.Class("mono"u8); h.Text(r.Database.Length == 0 ? "–" : r.Database); h.Close(Tag.Span); }) { From = ColumnFrom.M },
            new("db.col.size", static (ref Html h, DatabaseRow r) => h.Bytes(r.SizeBytes)) { End = true },
            new("db.col.connections", static (ref Html h, DatabaseRow r) =>
            {
                h.Num(r.Connections); h.Text(" / "); if (r.ConnectionLimit < 0) h.Text("∞"); else h.Num(r.ConnectionLimit);
            }) { End = true },
            new("db.col.statement", static (ref Html h, DatabaseRow r) => h.Text(r.Statement ?? "–")) { From = ColumnFrom.L, End = true },
        };
        if (write) columns.Add(new("db.col.remove", static (ref Html h, DatabaseRow r) => h.T("db.remove")) { Link = static (ref Html h, DatabaseRow r) => h.SetUrl(Attr.Href, "/databases/", r.App, "/remove"), PhoneHide = true });
        return [.. columns];
    }

    private static string ErrorKey(string code) => code switch { "unreachable" => "db.err.unreachable", "refused" => "db.err.refused", "setting" => "db.err.setting", _ => "db.err.not_read" };

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value;
    }

    public override void Define(PageBody page)
    {
        page.Title("db.title").Sub("db.sub");
        if (_canWrite && _view.Configured) page.Add(new ActionBar(null, null, new LinkButton("/databases/new", "db.new", ButtonKind.Primary)));
        if (_view.Error is { } error) page.Add(new Notice(_view.Databases.Count == 0 ? "danger" : "warn", new T(ErrorKey(error))));
        if (!_view.Configured && _view.Error is null)
        {
            page.Add(new EmptyState(Ic.Monitor, "db.none", "db.none.text"));
            return;
        }
        page.Add(new Card(null, new Table<DatabaseRow>(_view.Databases, _canWrite ? ColumnsWrite : Columns, "db.empty")) { Flush = true });
        if (_view.Server is { } server) page.Add(new El(Tag.P, new TWith("db.server", "server", server)).Class("muted"));
    }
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
                new El(Tag.P, new T("db.password_once")).Class("muted"),
                new El(Tag.Div, new LinkButton("/databases", "db.done", ButtonKind.Primary) { IconName = "check" }).Class("form-actions")));
            return;
        }
        page.Add(new Card("db.new",
            new ProblemNotice(Form.Problem),
            new Form("/databases/new",
                new FormControl("app", "db.app", Form, maxLength: 32, start: "").Required().Hint("db.app_hint").Hints("off").Raw(),
                new FormControl("connections", "db.connections", Form, ControlKind.Number, start: DbLimits.Default.Connections.ToString()).Range("2", "100").Hint("db.connections_hint"),
                new FormControl("statement", "db.statement", Form, ControlKind.Number, start: DbLimits.Default.StatementSeconds.ToString()).Range("1", "3600").Hint("db.statement_hint"),
                new El(Tag.Div, new Button("db.make", ButtonKind.Primary) { IconName = "check" }).Class("form-actions"))));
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
        page.Add(new Card("db.remove_title",
            new ProblemNotice(Form.Problem),
            new Notice("danger", new TWith("db.remove_text", "database", _row is { Database.Length: > 0 } ? _row.Database : _row?.Role ?? _app)),
            new Form("/databases/" + _app + "/remove",
                new FormControl("typed", "db.typed", Form, maxLength: 32, start: "").Required().Hint("db.typed_hint").Hints("off").Raw(),
                new El(Tag.Div, new LinkButton("/databases", "common.cancel", ButtonKind.Tonal) { IconName = "x" }, new Button("db.remove", ButtonKind.Danger)).Class("form-actions"))));
    }
}
