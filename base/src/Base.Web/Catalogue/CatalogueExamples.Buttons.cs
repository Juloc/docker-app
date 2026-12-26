using Base.Web.Settings;
using Base.Ui;

namespace Base.Web.Catalogue;

internal static partial class CatalogueExamples
{
    // ---- Buttons in every place: the proof that a button has ONE look (the walkthrough compares the computed style of the same kind and size across every place of this entry) ----

    private delegate void DrawnWrite(ref Html h);

    /// <summary>A part drawn by a few lines of the writer (the catalogue's proof of the button needs plain markup around the real parts).</summary>
    private sealed class Drawn(DrawnWrite write) : IComponent
    {
        public void Write(ref Html h) => write(ref h);
    }

    private static IComponent Place(string name, IComponent inner) => new Drawn((ref Html h) =>
    {
        h.Open(Tag.Div); h.Class("bp-place"u8); h.Set(Attr.Data("place"), name);
        inner.Write(ref h);
        h.Close(Tag.Div);
    });

    private static void MatrixKey(ref Html h, string classes, string state, bool icon, bool label)
    {
        h.Open(Tag.Button); h.Class("btn"u8); if (classes.Length > 0) h.Class(classes); if (state == "busy") h.Class("busy"u8);
        h.Set(Attr.Type, "button"); h.Set(Attr.Data("state"), state);
        if (state == "disabled") h.Flag(Attr.Disabled);
        if (!label) { h.AttrT(Attr.AriaLabel, "common.edit"); h.AttrT(Attr.Title, "common.edit"); }
        if (icon) { if (!label && !classes.Split(' ').Any(c => c is "sm" or "cmp" or "tbl")) Icon.Write(ref h, Ic.Check); else Icon.WriteSmall(ref h, Ic.Check); }
        if (label) h.T("catalog.btn.primary");
        h.Close(Tag.Button);
    }

    private static IComponent ButtonMatrix() => new Drawn(static (ref Html h) =>
    {
        (string Name, string Classes)[] kinds = [("white", ""), ("primary", "go"), ("danger", "dgo"), ("quiet", "ghost"), ("quiet-danger", "ghost dgo"), ("outline", "outline"), ("neutral", "neutral"), ("confirm", "dgo solid")];
        (string State, string Extra, bool Icon, bool Label)[] cells =
        [
            ("rest", "", false, true), ("disabled", "", false, true), ("busy", "", false, true), ("icon", "", true, true), ("icon-only", "icon-only", true, false),
            ("sm", "sm", false, true), ("lg", "lg", false, true), ("cmp", "cmp", false, true), ("tbl", "tbl", false, true), ("lg-icon-only", "lg icon-only", true, false),
        ];
        h.Open(Tag.Div); h.Class("bp-matrix"u8); h.Set(Attr.Data("place"), "matrix");
        foreach (var (name, classes) in kinds)
        {
            h.Open(Tag.Div); h.Class("bp-row"u8); h.Set(Attr.Data("kind"), name);
            foreach (var (state, extra, icon, label) in cells)
                MatrixKey(ref h, (classes + " " + extra).Trim(), state, icon, label);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    });

    private static IComponent TopKeys() => new Drawn(static (ref Html h) =>
    {
        // the keys of the phone's top bar and of the page's head: the name is for a screen reader on a phone
        h.Open(Tag.Div); h.Class("top-acts"u8);
        (string Kind, string Name)[] keys = [("go", "primary"), ("", "white"), ("dgo", "danger")];
        foreach (var (kind, name) in keys)
        {
            h.Open(Tag.Button); h.Class("btn"u8); if (kind.Length > 0) h.Class(kind); h.Class("top-act"u8); h.Class("round"u8); h.Set(Attr.Type, "button"); h.Set(Attr.Data("state"), "top-" + name);
            Icon.Write(ref h, Ic.Check);
            h.Open(Tag.Span); h.Class("act-label"u8); h.T("catalog.btn.primary"); h.Close(Tag.Span);
            h.Close(Tag.Button);
        }
        h.Close(Tag.Div);
    });

    [Example("Actions", "Buttons in every place", "The same primary, white and danger button in a page, a card, the foot of a form, the action pill, a split button with its menu, a table row, the filter strip, the foot of a dialog, a toast, the keys of the top bar and the card of the door, above the matrix of every kind in every state and size. There is one definition of a button (Button.css); the walkthrough compares the computed style of the same kind and size across all these places, at rest, hovered and pressed, light and dark, in every accent.", typeof(Button), typeof(LinkButton), typeof(SplitButton), typeof(ActionBar), Wide = true)]
    private static IComponent ButtonsEverywhereExample()
    {
        // show
        Column<Route>[] columns =
        [
            new("catalog.p7d.table.name", static (ref Html h, Route r) => h.Text(r.Name)) { Link = static (ref Html h, Route r) => h.SetUrl(Attr.Href, "/base/catalog#", r.Id) },
            new("catalog.p7d.table.target", static (ref Html h, Route r) => h.Text(r.Target)) { From = ColumnFrom.M },
        ];
        var table = new Table<Route>([Plain[0], Plain[1]], columns, "catalog.empty.title")
        {
            LabelKey = "catalog.p7d.table.label",
            Explorer = true,
            Head = new El(Tag.Div, new Toolbar("catalog.p7d.table.label", "/base/catalog") { SearchPlaceholderKey = "common.search" }).Class("table-bar-head"),
            Status = new TableStatus(new Say("catalog.p7d.table.changes", ("n", "26")), "/base/catalog", "catalog.p7d.table.review", 16),
            Actions = static (ref Html h, Route r) =>
            {
                RowAction.Post(ref h, "/base/catalog#", r.Id, "", "common.save", Ic.Check, RowKind.Main, "done", "1", "/base/catalog");
                RowAction.Link(ref h, "/base/catalog#", r.Id, "", "common.edit", Ic.Edit, RowKind.Main);
                RowAction.Link(ref h, "/base/catalog#", r.Id, "", "common.edit", Ic.Edit);
                RowAction.Link(ref h, "/base/catalog#", r.Id, "", "common.delete", Ic.Trash, RowKind.Danger);
            },
            RowMenu = new TableMenu<Route>(static r => r.Id, MenuItem.Link("common.edit", "/base/catalog#" + TableMenu<Route>.IdMark, Ic.Edit)),
        };
        IComponent[] three(string a, string b, string c) => [Button.Primary(a), Button.Tonal(b), Button.Danger(c)];
        return new El(Tag.Div,
            new Muted("catalog.btn.primary"),
            Place("page", new El(Tag.Div, three("catalog.btn.primary", "catalog.btn.tonal", "catalog.btn.danger")).Class("cluster")),
            Place("card", new Card("catalog.btn.primary", new El(Tag.Div, three("catalog.btn.primary", "catalog.btn.tonal", "catalog.btn.danger")).Class("cluster"))),
            Place("form-foot", new Form(Here, new FormControl("a", "catalog.p7d.dialog.name", FormState.Empty, start: "files.example"), new El(Tag.Div, three("catalog.btn.primary", "catalog.btn.tonal", "catalog.btn.danger")).Class("cluster"))),
            Place("action-pill", new ActionBar(null, null, Button.Primary("catalog.btn.primary"), Button.Tonal("catalog.btn.tonal"), Button.Danger("catalog.btn.danger")) { Pill = true }),
            Place("split", new Form(Here, new SplitButton(
                new SplitChoice("catalog.p7a.split.save_apply", Name: "do", Value: "apply", IconName: Ic.Check),
                new SplitChoice("catalog.p7a.split.save", Name: "do", Value: "save", IconName: Ic.Check),
                new SplitChoice("catalog.p7a.split.discard", Href: "/base/catalog", IconName: Ic.Trash, Danger: true)) { Below = true }) { Layout = "" }),
            Place("table", table),
            Place("sheet-foot", new DialogCard("catalog.p7d.dialog.title", "/base/catalog", [new Muted("catalog.btn.primary")], [new LinkButton("/base/catalog", "catalog.btn.danger", ButtonKind.QuietDanger)], [new LinkButton("/base/catalog", "catalog.btn.tonal", ButtonKind.Tonal), new Button("catalog.btn.primary", ButtonKind.Primary)])),
            Place("toast", new Toast(new T("catalog.kp2.saved"), new HintAction("/base/catalog", "catalog.kp2.undo", Post: true))),
            Place("top-bar", TopKeys()),
            Place("sign-in", new AuthCard(Glyph.Alert, "catalog.auth.title", new T("catalog.auth.line"), null, 0, 0, new Form(Here, Button.Primary("catalog.btn.primary"), Button.Tonal("catalog.btn.tonal")) { Layout = "auth-form" })),
            ButtonMatrix()).Class("stack");
        // end
    }
}
