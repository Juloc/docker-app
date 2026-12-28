using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using static DockerApp.Databases.Answers;

namespace DockerApp.Install;

/// <summary>
/// The sources of apps from elsewhere (decision 182), for an administrator only: the list with what each file came to, a form to add one (address, branch, folder, token), "Fetch now" and "Remove". The token is typed once into a password field and is
/// never shown again; a source only says that it has one. The entries are listed in the store, not installable yet. Works without script.
/// </summary>
[Page("/install/sources", BasePermissions.Settings, MaxBody = 4096)]
public sealed class SourcesPage(ListAppSources read, AddAppSource add, FetchAppSource fetch, RemoveAppSourceByPerson remove) : Page
{
    private SourceList _list = new([], []);
    private Guid? _confirm;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, default);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _list = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var go = form.Get("do");
        Guid.TryParse(form.Get("id"), out var id);
        switch (go)
        {
            case "add":
                var added = await c.Run(add, new SourceInput(form.Get("name"), form.Get("url"), form.Get("branch"), form.Get("folder"), form.Get("token")));
                if (!added.Ok) { await Load(c); return Failed(added.Error!); }
                return PageResult.Redirect("/install/sources", added.Value.State == "error" ? "install.src.added_error" : "install.src.added");
            case "fetch":
                var fetched = await c.Run(fetch, new SourceKey(id));
                return fetched.Ok ? PageResult.Redirect("/install/sources", fetched.Value.State == "error" ? "install.src.added_error" : fetched.Value.State == "behind" ? "install.src.behind" : "install.src.fetched_ok") : Failed(fetched.Error!);
            case "remove":
                var removed = await c.Run(remove, new SourceRemoval(id, form.Get("confirm") == "1"));
                if (removed.Ok) return PageResult.Redirect("/install/sources", "install.src.removed");
                if (removed.Error!.Code == "confirm_needed") { await Load(c); _confirm = id; return PageResult.Render(); }
                return Failed(removed.Error!);
        }
        return PageResult.Redirect("/install/sources");
    }

    public override void Define(PageBody page)
    {
        page.Title("install.src.title").Sub("install.src.sub").Back("/install");
        page.Add(new ProblemNotice(Form.Problem));
        page.Add(new Notice("warn", new T("install.src.warn")));
        if (_confirm is { } id)
            page.Add(new Notice("warn", new T("install.src.confirm"), new Text(" "), new PostButton("/install/sources", "install.src.remove_anyway") { Kind = ButtonKind.Danger, Mini = false, Fields = [("do", "remove"), ("id", id.ToString()), ("confirm", "1")] }));
        if (_list.Sources.Count == 0) page.Add(new EmptyState(Ic.Inbox, "install.src.none", "install.src.none.text"));
        foreach (var s in _list.Sources) page.Add(Source(s));
        page.Add(new Card("install.src.add",
            new Form("/install/sources",
                new FormControl("name", "install.src.name", Form, maxLength: 50, start: "").Required().Hints("off").Raw(),
                new FormControl("url", "install.src.url", Form, maxLength: 300, start: "").Required().Hint("install.src.url_hint").Hints("off").Raw(),
                new FormControl("branch", "install.src.branch", Form, maxLength: 100, start: "").Hint("install.src.branch_hint").Hints("off").Raw(),
                new FormControl("folder", "install.src.folder", Form, maxLength: 200, start: "").Hint("install.src.folder_hint").Hints("off").Raw(),
                new FormControl("token", "install.src.token", Form, ControlKind.Password, 500, "").Hint("install.src.token_hint").Hints("off"),
                new El(Tag.Div, new Button("install.src.add_go", ButtonKind.Primary) { IconName = "plus", Name = "do", Value = "add" }).Class("form-actions"))));
    }

    private IComponent Source(SourceRow s)
    {
        var rows = _list.Entries.Where(e => e.SourceId == s.Id).Select(Entry).ToList();
        var lines = new List<ValueLine>
        {
            new(new T("install.src.col_place"), new Text(s.Url + (s.Folder.Length > 0 ? "/" + s.Folder : "") + " · " + s.Branch)),
            new(new T("install.src.col_state"), s.State == "error" ? new Sequence().Add(new T("install.src.state.error")).Add(new Text(" · " + s.LastError)) : new T("install.src.state." + s.State)),
        };
        if (s.Authed) lines.Add(new(new T("install.src.col_access"), new T("install.src.authed")));
        if (s.LastFetchAt is { } at) lines.Add(new(new T("install.src.col_fetched"), new SayAt("install.src.fetched", "when", at)));
        return new Card(null,
            new BlockTitle(new Sequence().Add(new El(Tag.Span, new Text(s.Name))).Add(new El(Tag.Span, new Say("install.src.files", ("n", s.Entries.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("listed", s.Listed.ToString(System.Globalization.CultureInfo.InvariantCulture)))))),
            new El(Tag.Div, new ValuesBox([.. lines]), rows.Count > 0 ? new RowList(rows) : new Text(""),
                new El(Tag.Div,
                    new PostButton("/install/sources", "install.src.fetch") { Kind = ButtonKind.Tonal, Mini = false, IconName = Ic.Refresh, Fields = [("do", "fetch"), ("id", s.Id.ToString())] },
                    new PostButton("/install/sources", "install.src.remove") { Kind = ButtonKind.Quiet, Mini = false, IconName = "trash", Fields = [("do", "remove"), ("id", s.Id.ToString())] }).Class("form-actions")).Class("stack"));
    }

    private static ListRow Entry(SourceEntryRow e) =>
        ListRow.Of(e.State == "error" ? "alert" : "check-circle", e.State == "error" ? "d" : "", new Text(e.Name ?? e.AppId ?? e.Path),
            new Text(e.Path + (e.AppId is { } a ? " · " + a : "") + (e.Error is { } er ? " · " + er : "")), null, e.State == "error", null, [new Badge("install.src.entry." + e.State, e.State switch { "ok" => "ok", "needs_grant" => "wait", _ => "danger" })]);
}
