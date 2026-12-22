using System.Globalization;
using Base.Ui;
using DockerApp.Machine;

namespace DockerApp.Images;

/// <summary>
/// The images as ONE table (decision 208, the owner's draft of 22 Dec): where each comes from, how it stands, size, the stacks that use it, date and source, sortable, with the search and the three filters; a row folds open to its facts. On a computer a row's
/// actions are icons in the row with the "⋮" behind them, on a phone they are in the "⋮" alone. Own images (a recipe) and pulled ones stand together; the ticked images are pulled or removed from the pill, and "Clean up" is behind its "⋮".
/// </summary>
[Page("/images", "docker.read")]
public sealed class ImagesPage(ReadImageTable read) : Page
{
    private ImageTableView _view = new("not_read", null, [], []);
    private string? _query;
    private string[] _origin = [], _state = [], _stack = [];
    private bool _canWrite;
    private (string Key, bool Descending) _sort = ("name", false);

    private static readonly Dictionary<string, string> SortKeys = ImageTable.SortKeys.ToDictionary(k => k, k => k);

    private static string[] Chosen(PageContext c, string name, params string[] allowed) =>
        [.. c.Request.Query[name].Where(v => v is { Length: > 0 and <= 80 } && (allowed.Length == 0 || allowed.Contains(v))).Select(v => v!).Distinct().Take(50)];

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        _query = c.Query("q") is { Length: > 0 and <= 80 } q ? q : null;
        _origin = Chosen(c, "origin", ImageWords.Own, ImageWords.Loaded);
        _state = Chosen(c, "state", ImageWords.Built, ImageWords.Building, ImageWords.Failed, ImageWords.Used, ImageWords.Unused);
        _stack = Chosen(c, "stack");
        _sort = Explorer.ParseSort(c, SortKeys, "name");
        var result = await c.Run(read, new ImageTableFilter(_query, _origin, _state, _stack));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _view = result.Value with { Rows = ImageTable.Sort(result.Value.Rows, _sort.Key, _sort.Descending) };
    }

    private bool Filtered => _query is not null || _origin.Length + _state.Length + _stack.Length > 0;

    private string Here(bool withSort = true)
    {
        var sorted = withSort && _sort != ("name", false);
        return Explorer.Address("/images", [("q", _query), .. _origin.Select(v => ("origin", (string?)v)), .. _state.Select(v => ("state", (string?)v)), .. _stack.Select(v => ("stack", (string?)v)),
            ("sort", sorted ? _sort.Key : null), ("dir", sorted ? (_sort.Descending ? "desc" : "asc") : null)]);
    }

    private FilterBar Bar()
    {
        static CheckRow Row(string[] on, string value, string key) => new(value, key, on.Contains(value));
        var stacks = _view.AllStacks.Union(_stack).Select(s => s == StackMath.Apps ? new CheckRow(s, "stack.apps", _stack.Contains(s)) : new CheckRow(s, null, _stack.Contains(s), s)).ToArray();
        List<FilterItem> filters =
        [
            FilterItem.Multi("origin", "img.origin", [Row(_origin, ImageWords.Own, "img.origin.own"), Row(_origin, ImageWords.Loaded, "img.origin.loaded")]),
            FilterItem.Multi("state", "img.state", [.. new[] { ImageWords.Built, ImageWords.Building, ImageWords.Failed, ImageWords.Used, ImageWords.Unused }.Select(s => Row(_state, s, "img.state." + s))]),
        ];
        if (stacks.Length > 0) filters.Add(FilterItem.Multi("stack", "img.stack", stacks));
        List<(string, string)> keep = [];
        if (_sort != ("name", false)) { keep.Add(("sort", _sort.Key)); keep.Add(("dir", _sort.Descending ? "desc" : "asc")); }
        return new FilterBar("images.label", "/images", [.. filters]) { SearchValue = _query ?? "", SearchPlaceholderKey = "images.search", Keep = keep };
    }

    public override void Define(PageBody page)
    {
        page.Title("images.title").Sub("images.sub");
        foreach (var p in OverviewBodies.Problems(_view.Error, _view.Rows.Count > 0, CatalogState.Ok)) page.Add(p);
        var selection = _canWrite ? ImageColumns.Selection() : null;
        var empty = Filtered ? new EmptyState(Ic.Search, "img.no_hits", null, "/images", "img.reset", Ic.X) : new EmptyState(Ic.Search, "images.none", "images.none.text");
        var here = Here();
        page.Add(new Table<ImageRow>(_view.Rows, ImageColumns.All, "images.none")
        {
            LabelKey = "images.label", Explorer = true, Key = "images", Head = Bar(), KeepHeadWhenEmpty = true, Sort = new TableSort(_sort.Key, _sort.Descending, Here(false)), Selection = selection, Empty = empty,
            Foot = Explorer.Foot(_view.Rows.Count, null, StoreBodies.Counted(_view.CountedAt)), Detail = ImageColumns.Detail,
            Actions = _canWrite ? (ref Html h, ImageRow r) => ImageColumns.Actions(ref h, r, here) : null,
        });
        if (_canWrite)
            page.Add(new ActionBar(null, null, new LinkButton("/images/recipes/new", "img.new", ButtonKind.Primary) { IconName = Ic.Plus }, new LinkButton("/cleanup", "cleanup.link", ButtonKind.Quiet) { IconName = Ic.Trash, InMenu = true })
            { Pill = true, InHeadWide = true, SelectionForm = selection!.FormId, SelectionActions = selection.PillActions() });
    }
}

/// <summary>The columns, the facts under a row and the actions of a row of the images table.</summary>
internal static class ImageColumns
{
    private static void Name(ref Html h, ImageRow r)
    {
        if (r.Name is null) { h.T("images.dangling_name"); return; }
        h.Text(r.Name);
        if (r.Tags.Count > 1) { h.Text(" +"); h.Num(r.Tags.Count - 1); }
    }

    private static void State(ref Html h, ImageRow r)
    {
        switch (r.State)
        {
            case ImageWords.Building: StateTag.Write(ref h, "waiting", "img.state.building", null, Ic.Refresh); break;
            case ImageWords.Failed: StateTag.Write(ref h, "blocked", "img.state.failed", null, Ic.XCircle); break;
            case ImageWords.Built: StateTag.Write(ref h, "ok", "img.state.built"); break;
            case ImageWords.NotBuilt: StateTag.Write(ref h, "hidden", "img.state.none", null, "pause"); break;
            case ImageWords.Used: StateTag.Write(ref h, "ok", "img.state.used"); break;
            default:
                if (r.Dangling) StateTag.Write(ref h, "warn", "images.dangling");
                else StateTag.Write(ref h, "hidden", "img.state.unused", null, "pause");
                break;
        }
    }

    private static void StackNames(ref Html h, IReadOnlyList<string> stacks, int most)
    {
        if (stacks.Count == 0) { h.Text("–"); return; }
        for (var i = 0; i < Math.Min(most, stacks.Count); i++)
        {
            if (i > 0) h.Text(", ");
            if (stacks[i] == StackMath.Apps) h.T("stack.apps"); else h.Text(stacks[i]);
        }
        if (stacks.Count > most) { h.Text(" +"); h.Num(stacks.Count - most); }
    }

    private static void Source(ref Html h, ImageRow r, bool full)
    {
        if (r.Repository is { } repository)
        {
            var folder = r.Folder is { Length: > 0 } f ? f : null;
            h.T(folder is null ? "img.source.github_root" : full ? "img.source.github_long" : "img.source.github", ("repo", repository), ("folder", folder ?? ""));
        }
        else if (r.Origin == ImageWords.Own && r.Recipe is not null) h.T(full ? "img.source.text_long" : "img.source.text");
        else if (r.Registry is { } registry) { if (full) h.T("img.source.registry", ("host", registry)); else h.Text(registry); }
        else h.Text("–");
    }

    public static readonly Column<ImageRow>[] All =
    [
        new("col.repository", static (ref Html h, ImageRow r) => Name(ref h, r)) { SortKey = "name" },
        new("img.origin", static (ref Html h, ImageRow r) => h.T("img.origin." + r.Origin)) { From = ColumnFrom.M, SortKey = "origin" },
        new("img.state", static (ref Html h, ImageRow r) => State(ref h, r)) { State = true, SortKey = "state" },
        new("col.size", static (ref Html h, ImageRow r) => { if (r.Size >= 0) h.Text(Fmt.Bytes(ref h, r.Size)); else h.Text("–"); }) { End = true, SortKey = "size" },
        new("img.used_by", static (ref Html h, ImageRow r) => StackNames(ref h, r.Stacks, 2)) { PhoneHide = true, SortKey = "used" },
        new("img.date", static (ref Html h, ImageRow r) => { if (r.Date is { } at) h.On(at); else h.Text("–"); }) { From = ColumnFrom.M, PhoneHide = true, SortKey = "date" },
        new("img.source", static (ref Html h, ImageRow r) => Source(ref h, r, false)) { From = ColumnFrom.M, PhoneHide = true, SortKey = "source" },
    ];

    /// <summary>The facts a row folds open to.</summary>
    public static void Detail(ref Html h, ImageRow r)
    {
        var facts = new List<(string, IComponent)>
        {
            ("img.full_name", new Raw((ref Html w) => { if (r.Tags.Count == 0) w.T("images.dangling_name"); else w.Text(string.Join(", ", r.Tags)); })),
            ("col.digest", new El(Tag.Code, new Text(r.Digest ?? "–"))),
            ("img.stacks", new Raw((ref Html w) => { if (r.Stacks.Count == 0) w.T("img.no_stack"); else StackNames(ref w, r.Stacks, 50); })),
        };
        if (r.Containers.Count > 0) facts.Add(("img.containers", new Text(string.Join(", ", r.Containers.Take(8)) + (r.Containers.Count > 8 ? " +" + (r.Containers.Count - 8).ToString(CultureInfo.InvariantCulture) : ""))));
        facts.Add(("img.source", new Raw((ref Html w) => Source(ref w, r, true))));
        if (r.Date is { } at) facts.Add((r.Origin == ImageWords.Own ? "img.built_at" : "img.created_at", new Moment(at)));
        new Facts([.. facts]).Write(ref h);
    }

    private const string Recipes = "/images/recipes/";

    // an image id is too long for base's row key, so the icons go through the app's row ids (ExplorerParts, GoPage)
    private static Guid Row(ImageRow r) => RowIds.Of("/images/" + r.Id);

    /// <summary>The icons of a row (on a computer; base hides them on a phone) and its "⋮" with the same actions. The places are fixed: build, edit, log or pull, remove.</summary>
    public static void Actions(ref Html h, ImageRow r, string here)
    {
        var items = new List<MenuItem>();
        var remove = r.Id is { } hex ? "/images/" + hex + "/remove" : null;
        if (r.Recipe is { } id)
        {
            var recipe = Recipes + id.ToString("D", CultureInfo.InvariantCulture);
            RowAction.Post(ref h, Recipes, id, "/build", "img.build", "play", RowKind.Quiet, "revision", r.Revision!, here);
            RowAction.Link(ref h, Recipes, id, "", "img.edit", Ic.Edit);
            RowAction.Link(ref h, Recipes, id, "/build", "img.log", Ic.List);
            items.Add(MenuItem.Post("img.build", recipe + "/build", "play", false, ("revision", r.Revision!), ("next", here)));
            items.Add(MenuItem.Link("img.edit", recipe, Ic.Edit));
            items.Add(MenuItem.Link("img.log", recipe + "/build", Ic.List));
            items.Add(MenuItem.Separator());
            if (remove is null)
            {
                // nothing was built: what there is to delete is the recipe, and that asks first
                RowAction.Link(ref h, Recipes, id, "/delete", "img.delete", Ic.Trash, RowKind.Danger);
                items.Add(MenuItem.Link("img.delete", recipe + "/delete", Ic.Trash, danger: true));
            }
        }
        else
        {
            RowAction.Gap(ref h);
            RowAction.Gap(ref h);
            if (!r.Dangling)
            {
                RowAction.Post(ref h, "/go/", Row(r), "/pull", "img.pull", Ic.Refresh, RowKind.Quiet, "do", "pull", here);
                items.Add(MenuItem.Post("img.pull", "/images/" + r.Id + "/pull", Ic.Refresh, false, ("next", here)));
            }
            else RowAction.Gap(ref h);
        }
        if (remove is not null)
        {
            RowAction.Post(ref h, "/go/", Row(r), "/remove", "img.delete", Ic.Trash, RowKind.Danger, "do", "remove", here);
            items.Add(MenuItem.Post("img.delete", remove, Ic.Trash, true, ("next", here)));
        }
        new Menu("table.row_menu", [.. items]) { IconName = Ic.More }.Write(ref h);
    }

    public static TableSelection<ImageRow> Selection() => new("/bulk/images/ask", "t", static (ref Html h, ImageRow r) => h.Set(Attr.Value, r.Id!),
        new BulkAction("act.remove", "remove", Ic.Trash, ButtonKind.QuietDanger), new BulkAction("act.pull", "pull", "download"))
    { Choosable = static r => r.Id is not null };
}
