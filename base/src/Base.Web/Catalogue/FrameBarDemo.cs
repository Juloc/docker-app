using Base.Service;
using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>
/// The demo of the bar at the bottom of the frame (<c>BaseAppOptions.FrameBar</c>): two lines, a running number and one key. Its script shows the bar and keeps it alive (<c>data-keep-on</c>) while the number runs,
/// so the links of the demo page change the page around it and the number goes on. Made-up content; what stands in an app's bar is the app's.
/// </summary>
internal sealed class FrameBarDemo : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/FrameBarDemo.css"); h.Use("c/FrameBarDemo.js");
        h.Open(Tag.BBarDemo); h.Class("bar-demo"u8);
        h.Open(Tag.Div); h.Class("bar-demo-lines"u8);
        h.Open(Tag.Strong); h.T("catalog.bardemo.title"); h.Close(Tag.Strong);
        h.Open(Tag.Span); h.Class("muted"u8); h.T("catalog.bardemo.count"); h.Text(" "); h.Open(Tag.Span); h.Class("bar-demo-n"u8); h.Text("0"); h.Close(Tag.Span); h.Close(Tag.Span);
        h.Close(Tag.Div);
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("sm"u8); h.Set(Attr.Type, "button"); h.T("catalog.bardemo.key"); h.Close(Tag.Button);
        h.Close(Tag.BBarDemo);
    }
}

/// <summary>The page of the demo at <c>/base/catalog/bar</c>: a long list, a slider and the ways a soft page change can go (another page, a redirect, a page of another frame). <c>?p=2</c> is the second page, <c>?q=1</c> keeps the rows whose number holds that, <c>?go=1</c> redirects to it.</summary>
[Page("/base/catalog/bar", Permissions.Session)]
internal sealed class CatalogueBarPage : Page
{
    private const string Path = "/base/catalog/bar";
    private bool _second;
    private string _filter = "";

    public override ValueTask Load(PageContext c)
    {
        _second = c.Query("p") == "2";
        _filter = c.Query("q") ?? "";
        if (c.Query("go") == "1") c.Redirect(Path + "?p=2");
        return ValueTask.CompletedTask;
    }

    public override void Define(PageBody page)
    {
        var rows = new List<IComponent>();
        for (var i = 1; i <= 30; i++)
            if (_filter.Length == 0 || i.ToString(System.Globalization.CultureInfo.InvariantCulture).Contains(_filter, StringComparison.Ordinal))
                rows.Add(new ListRow(null, new Text((_second ? "Second list, row " : "First list, row ") + i), null));
        page.Title("catalog.bardemo.page").FrameBar(new FrameBarDemo());
        var other = _second ? "catalog.bardemo.first" : "catalog.bardemo.second";
        page.Add(new El(Tag.Div,
            new LinkButton(_second ? Path : Path + "?p=2", other, ButtonKind.Primary),
            new LinkButton(Path + "?go=1", "catalog.bardemo.redirect", ButtonKind.Quiet),
            new LinkButton("/sign-in", "catalog.bardemo.away", ButtonKind.Quiet)).Class("stack"));
        page.Add(new FormSlider("volume", "catalog.field.slider", FormState.New(), 0, 100, 70));
        page.Add(new Card(null, new El(Tag.Ul, [.. rows]).Class("list").Set(Attr.Id, "bar-list")));
        page.Add(new Pager("/base/catalog/more") { Part = "/base/catalog/more", Into = "bar-list" });        // more rows in place (the catalogue's own part)
    }
}
