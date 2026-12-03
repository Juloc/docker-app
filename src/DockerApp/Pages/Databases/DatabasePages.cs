using Base.Core;
using Base.Service;
using Base.Ui;
using static DockerApp.Databases.Answers;

namespace DockerApp.Databases;

/// <summary>The databases of the apps on the shared server: size, connections against the limit, the time limit of a statement. Reads one service, from memory. Whoever may write sees the row to make one and opens the question to remove one from its row.</summary>
[Page("/databases", "docker.read")]
public sealed class DatabasesPage(ReadDatabases read) : Page
{
    private DatabasesView _view = DatabasesView.NotRead;
    private bool _canWrite;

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
        if (_view.Error is { } error) page.Add(new Notice(_view.Databases.Count == 0 ? "danger" : "warn", new T(ErrorKey(error))));
        if (!_view.Configured && _view.Error is null)
        {
            page.Add(new EmptyState(Ic.Monitor, "db.none", "db.none.text"));
            return;
        }
        var rows = new List<IComponent>();
        foreach (var r in _view.Databases) rows.Add(new DatabaseRowPart(r, _canWrite));
        if (_canWrite && _view.Configured) rows.Add(new AddRow("/databases/new", "db.new"));
        if (rows.Count == 0) page.Add(new EmptyState(Ic.Monitor, "db.empty"));
        else page.Add(new Card(null, new RowList(rows)) { Flush = true });
        if (_view.Server is { } server) page.Add(new QuietLine("database", new TWith("db.server", "server", server)));
    }

    private sealed class DatabaseRowPart(DatabaseRow r, bool canWrite) : IComponent
    {
        public void Write(ref Html h)
        {
            IComponent limit = r.Statement is null ? new Badge("db.limit_none", "no") : new LimitBadge(r.Statement);
            new AppRow(new RowLead("database"), new Text(r.App), new Sub(r), canWrite ? "/databases/" + Uri.EscapeDataString(r.App) + "/remove" : null, limit).Write(ref h);
        }

        /// <summary>"app_notes_g1 · 148 MB · 4 / 6 connections": the second line of a row.</summary>
        private sealed class Sub(DatabaseRow r) : IComponent
        {
            public void Write(ref Html h)
            {
                h.Text(r.Database.Length == 0 ? "–" : r.Database);
                h.Text(" · "); h.Bytes(r.SizeBytes); h.Text(" · ");
                if (r.ConnectionLimit < 0) h.T("db.connections_free", ("n", r.Connections));
                else h.T("db.connections_of", ("n", r.Connections), ("limit", r.ConnectionLimit));
            }
        }

        private sealed class LimitBadge(string statement) : IComponent
        {
            public void Write(ref Html h)
            {
                h.Open(Tag.Span); h.Class("badge"u8); h.Class("ok"u8); h.T("db.limit", "time", statement); h.Close(Tag.Span);
            }
        }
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
        page.Title("db.new");
        if (_made is { } made)
        {
            // the result sheet: the password is in the box of values, with its copy button, and nowhere else
            page.AddDialog(new DialogCard("db.made_title", "/databases",
                [
                    new ResultBox(Ic.Check, new T("db.made_title"), new TWith("db.made_text", "database", made.Database)),
                    new Muted(new TWith("db.user_is", "user", made.Role)),
                    new ValuesBox(("db.password", new CopyText(made.Password, "db.password_copy"))),
                    new QuietLine(Ic.Alert, new T("db.password_once")),
                ],
                [], [new LinkButton("/databases", "db.done", ButtonKind.Primary)]));
            return;
        }
        page.Back("/databases").Layout("narrow stack");
        const string id = "new-db-form";
        page.Add(new Card(null,
            new ProblemNotice(Form.Problem),
            new Form("/databases/new",
                new FormControl("app", "db.app", Form, maxLength: 32, start: "").Required().Hint("db.app_hint").Hints("off").Raw(),
                new FormControl("connections", "db.connections", Form, ControlKind.Number, start: DbLimits.Default.Connections.ToString()).Range("2", "100").Hint("db.connections_hint"),
                new FormControl("statement", "db.statement", Form, ControlKind.Number, start: DbLimits.Default.StatementSeconds.ToString()).Range("1", "3600").Hint("db.statement_hint")) { Id = id },
            new QuietLine(Ic.Shield, new T("db.confirm_note"))));
        page.Add(new Button("db.make") { FormId = id, Wide = true });
    }
}

/// <summary>Removes an app's databases and user: the app's id typed again, a step with a step-up, refused while a container of the app still runs. A question in a sheet (DIALOG-01).</summary>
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
        const string id = "remove-db-form";
        page.Title("db.remove_title").AddDialog(new DialogCard("db.remove_title", "/databases",
            [
                new ProblemNotice(Form.Problem),
                new Muted(new TWith("db.remove_text", "database", _row is { Database.Length: > 0 } ? _row.Database : _row?.Role ?? _app)),
                new Form("/databases/" + _app + "/remove",
                    new FormControl("typed", "db.typed", Form, maxLength: 32, start: "").Required().Hint("db.typed_hint").Hints("off").Raw()) { Id = id },
            ],
            [], [new LinkButton("/databases", "common.cancel", ButtonKind.Quiet), new Button("db.remove", ButtonKind.Danger) { FormId = id, IconName = Ic.Trash }], size: 's'));
    }
}
