using Base.Service;
using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>
/// "Dialog: everything at once" (decision 1121), the measure of the one look of a dialog: a card with facts, a notice, two columns, fields, a switch, a folded card, a list of thirty rows, a long title and every key of a foot.
/// <c>?size=s|m|l|w</c> picks the width, <c>?over=1</c> lays it over the page, <c>?short=1</c> leaves the content small, <c>?pick=1</c> is a line of words above an open calendar, <c>?ask=1</c> a search with its filter sheet inside the window, <c>?rows=1</c> rows with a key each that answers with the same window. The browser test measures it.
/// </summary>
[Page(CatalogueDialogPage.Path, Permissions.Session, Window = PageWindow.Never)]
[Budget(Kb = 150)]
internal sealed class CatalogueDialogPage : Page
{
    public const string Path = "/base/catalog/dialog";
    private char _size = 'l';
    private bool _over, _short, _pick, _ask, _rows;
    private int _pressed, _one;
    private string _asked = "", _kind = "";

    public override ValueTask Load(PageContext c)
    {
        _size = c.Query("size") is "s" ? 's' : c.Query("size") is "m" ? 'm' : c.Query("size") is "w" ? 'w' : 'l';
        _over = c.Query("over") == "1";
        _short = c.Query("short") == "1";
        _pick = c.Query("pick") == "1";
        _ask = c.Query("ask") == "1";
        _rows = c.Query("rows") == "1";
        _one = c.QueryInt("one") ?? 0;
        _asked = c.Query("q") is { Length: <= 60 } q ? q : "";
        _kind = c.Query("kind") is "b" ? "b" : "a";
        return ValueTask.CompletedTask;
    }

    // the rows of ?rows=1: nothing is kept, the same window comes back with the pressed row marked
    public override ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        _pressed = int.TryParse(form.Get("row"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var row) ? row : 0;
        (_rows, _size) = (c.Query("rows") == "1", 'w');          // a post loads nothing
        return ValueTask.FromResult(_rows ? PageResult.Render() : PageResult.Redirect(Path));
    }

    public override void Define(PageBody page)
    {
        var state = FormState.Empty;
        const string form = "dialog-all";
        var kinds = new Choice[] { new("a", "catalog.dlg.kind_a"), new("b", "catalog.dlg.kind_b") };
        IComponent[] body;
        if (_pick) body = [new El(Tag.P, new T("catalog.dlg.chosen")).Class("muted"), new Form(Path, new HiddenField("id", "1"), new CalendarPick("day", null, "catalog.dlg.day")) { Id = form, Layout = "stack" }];
        else if (_one > 0) body = [new El(Tag.P, new Text("Entry " + _one)), new LinkButton(Path + "?rows=1&size=w", "common.back", ButtonKind.Neutral) { IconName = Ic.Left, Dialog = true }];
        else if (_rows)
            body =
            [
                // a switch that saves at once holds a message that is not shown: it is no fault of the window
                new Form(Path + "?rows=1&size=w", new FormSwitch("on", "catalog.dlg.switch", state)) { Autosave = true },
                new RowList([.. Enumerable.Range(1, 40).Select(n => new ListRow(null, new Text("Entry " + n), new Text(n == _pressed ? "pressed" : "192.0.2." + n),
                    new LinkButton(Path + "?size=w&one=" + n.ToString(System.Globalization.CultureInfo.InvariantCulture), "catalog.media.details", ButtonKind.Quiet) { Dialog = true },
                    new PostButton(Path + "?rows=1&size=w", "common.save") { Name = "row", Value = n.ToString(System.Globalization.CultureInfo.InvariantCulture) }))]),
            ];
        else if (_ask)
            body =
            [
                new Form(Path, new HiddenField("ask", "1"), new HiddenField("size", "w"), new HiddenField("kind", _kind), new FormControl("q", "common.search", state, ControlKind.Search, 60, _asked)) { Id = form, Get = true },
                new LinkButton(BottomSheet.Opener("ask-filter"), "catalog.dlg.kind", ButtonKind.Neutral) { IconName = Ic.Filter },
                new El(Tag.P, new Text(_asked + " / " + _kind)).Class("muted"),
                new BottomSheet("ask-filter", "catalog.dlg.kind", new Form(Path, new HiddenField("ask", "1"), new HiddenField("size", "w"), new HiddenField("q", _asked), new FormSelect("kind", "catalog.dlg.kind", state, kinds, _kind), Button.Primary("common.search", Ic.Search)) { Id = "ask-kind", Get = true }),
            ];
        else if (_short) body = [new Form(Path) { Id = form }, new El(Tag.P, new T("catalog.dlg.short"))];
        else
        {
            var rows = new IComponent[30];
            for (var i = 0; i < rows.Length; i++) rows[i] = new ListRow(null, new Text("app-" + (i + 1) + ".example.com"), new Text("192.0.2." + (i + 10) + ":8080"));
            body =
            [
                new Card("catalog.dlg.facts", new Facts(("catalog.dlg.address", new Text("files.example.com")), ("catalog.dlg.target", new Text("192.0.2.10:8080")))),
                Notice.Warn("catalog.dlg.notice"),
                new Form(Path,
                    new DialogCols(
                        [new FormControl("name", "catalog.field.title", state), new FormSelect("kind", "catalog.dlg.kind", state, kinds)],
                        [new FormControl("note", "catalog.dlg.note", state, ControlKind.Multiline), new FormSwitch("on", "catalog.dlg.switch", state, true, "catalog.dlg.switch_hint")]),
                    new FormControl("host", "catalog.dlg.address", state).Hint("catalog.dlg.hint"),
                    new FoldCard("catalog.dlg.more",
                        new FormSwitch("tls", "catalog.dlg.switch", state),
                        new FormControl("port", "catalog.dlg.port", state, ControlKind.Number),
                        new FormSelect("mode", "catalog.dlg.kind", state, kinds),
                        new FormControl("day", "catalog.dlg.day", state, ControlKind.Date).Hint("catalog.dlg.hint"),
                        new FormSwitch("log", "catalog.dlg.switch", state, true)) { Open = true },
                    new Card("catalog.dlg.card_form", new FormControl("a", "catalog.field.title", state), new FormSwitch("b", "catalog.dlg.switch", state)))
                { Id = form, Layout = "stack" },
                new Card("catalog.dlg.list", new RowList(rows)) { Flush = true },
            ];
        }
        page.Title("catalog.dlg.title").AddDialog(new DialogCard("catalog.dlg.title", Catalogue.Path, body,
            [new PostButton(Path, "common.delete") { Kind = ButtonKind.QuietDanger, IconName = Ic.Trash, IconOnly = true }, new LinkButton(Path, "catalog.dlg.copy", ButtonKind.Quiet) { IconName = Ic.Copy }],
            [new LinkButton(Catalogue.Path, "common.cancel", ButtonKind.Neutral) { IconName = Ic.X }, new Button("common.save", ButtonKind.Primary) { FormId = form, IconName = Ic.Check }],
            _size) { Over = _over });
    }
}
