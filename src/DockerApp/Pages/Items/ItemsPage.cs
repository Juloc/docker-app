using Base.Core;
using Base.Ui;

namespace DockerApp.Items;

/// <summary>
/// The list of the start app: a search in the title (a form that asks), the choice "open only" (two links), the entries newest first by cursor, the title of a row a link to its page, a tick that is a small
/// form per row, the empty state with the first step, and "New entry" in the action bar. The frame is a small tree; the rows are streamed by the table.
/// </summary>
[Page("/", "items.read")]
public sealed class ItemsPage(ReadItems read) : Page
{
    private ItemList _list = new(new Page<ItemRow>([], null), false);
    private string _query = "";
    private bool? _openParam;
    private bool _canWrite;
    private string _here = "/";

    private static readonly Column<ItemRow>[] Columns =
    [
        new("items.col.title", static (ref Html h, ItemRow r) => h.Text(r.Title)) { Link = static (ref Html h, ItemRow r) => h.SetUrl(Attr.Href, "/items/", r.Id) },
        new("items.col.state", static (ref Html h, ItemRow r) => Badge.Write(ref h, ItemWords.State(r.Done), ItemWords.BadgeKind(r.Done))),
        new("items.col.created", static (ref Html h, ItemRow r) => h.Moment(r.CreatedAt)) { From = ColumnFrom.M },     // only where the table itself is 800 px wide; on a phone it is in the second line
    ];

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("items.write");
        _query = (c.Query("q") ?? "").Trim();
        if (_query.Length > 100) _query = _query[..100];
        _openParam = c.QueryFlag("open");
        _here = c.Here;
        var after = Cursor.TryDecode(c.Query("after"), out var id) ? id : ReadItems.Start;
        var result = await c.Run(read, new ItemsQuery(after, PageRequest.DefaultLimit, _query.Length == 0 ? null : _query, _openParam));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _list = result.Value;
    }

    /// <summary>The address of this list with its search and filter kept (and a cursor, for the next page).</summary>
    private string Address(bool? open, string? after)
    {
        var parts = new List<string>(3);
        if (_query.Length > 0) parts.Add("q=" + Uri.EscapeDataString(_query));
        if (open is { } o) parts.Add("open=" + (o ? "1" : "0"));
        if (after is not null) parts.Add("after=" + after);
        return parts.Count == 0 ? "/" : "?" + string.Join('&', parts);
    }

    private string EmptyText() { if (_canWrite) return "items.empty.text"; return "items.empty.read_only"; }

    public override void Define(PageBody page)
    {
        page.Title("items.title").Sub("items.sub");
        var field = new FormControl("q", "common.search", Form, ControlKind.Search, maxLength: 100, start: _query).LabelHidden("items.search").Hints("off");
        // a search keeps the filter the person chose on the page (a filter that only comes from their setting is not repeated)
        var search = new Form("/", _openParam is { } p ? [field, new HiddenField("open", p ? "1" : "0")] : [field]) { Get = true, Layout = "" };
        var filter = new Capsule("items.filter",
            new NavLink(Address(false, null), "items.filter.all", Current: !_list.OpenOnly),
            new NavLink(Address(true, null), "items.filter.open", Current: _list.OpenOnly));
        page.Add(new El(Tag.Div, search, filter).Class("toolbar"));

        var filtered = _query.Length > 0 || _list.OpenOnly;
        // an empty list says what belongs here and offers the first step as a link (LIST-02); a person who may not write is told there is nothing yet, with no step to take
        IComponent empty = filtered
            ? new EmptyState(Ic.Search, "items.none.title", "items.none.text")
            : new EmptyState(Ic.Bookmark, "items.empty", EmptyText(), _canWrite ? "/items/new" : null, "items.new");
        var firstStepShown = !filtered && _list.Items.Items.Count == 0;
        var here = _here;
        // the numbers above the list arrive after the page: counting is what a list must not do in its own request. The numbers are one row of 40 px on a wide screen and on a phone (B2: text, no boxes).
        // the numbers follow the live stream: a write says "counts" and the region asks the part again (LiveRegion), so another tab or device shows the new numbers without a reload
        page.Add(new LiveRegion("counts", "/items/counts", "/api/live/items", new Deferred("/items/counts", 40, 40)));
        page.Add(new Table<ItemRow>(_list.Items.Items, Columns, "items.empty")
        {
            LabelKey = "items.title",
            // several entries can be chosen and deleted together; only a person who may write is offered it
            Selection = _canWrite ? new TableSelection<ItemRow>("/items/bulk", "id", static (ref Html h, ItemRow r) => h.SetValue(Attr.Value, r.Id),
                new BulkAction("common.delete", "delete", Ic.Trash, ButtonKind.QuietDanger)) : null,
            Empty = empty,
            Actions = _canWrite ? (ref Html h, ItemRow r) =>
            {
                if (r.Done) RowAction.Post(ref h, "/items/", r.Id, "/done", "items.mark_open", Ic.Check, RowKind.Done, "done", "0", here);
                else RowAction.Post(ref h, "/items/", r.Id, "/done", "items.tick", Ic.Check, RowKind.Main, "done", "1", here);
            } : null,
        });
        page.Add(new Pager(_list.Items.Next is { } next ? Address(_openParam, next) : null));
        // "New entry" stands in the bar, except where the empty state already offers it as the first step
        if (_canWrite && !firstStepShown) page.Add(new ActionBar(null, null, new LinkButton("/items/new", "items.new", ButtonKind.Primary) { IconName = Ic.Plus }));
    }
}
