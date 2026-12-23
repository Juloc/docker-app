using System.Reflection;
using Base.Service;
using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>One living example of the catalogue: <paramref name="Covers"/> are the public types of Base.Ui it shows (a type is covered when some example names it).</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
internal sealed class ExampleAttribute(string group, string title, string note, params Type[] covers) : Attribute
{
    public string Group => group;
    public string Title => title;
    public string Note => note;
    public Type[] Covers => covers;

    /// <summary>The demo gets the whole width and the code stands under it: a part that is laid out by the width of its own panel (a table) must show its wide layout (decision 432).</summary>
    public bool Wide { get; set; }

    /// <summary>The files (<c>c/&lt;Name&gt;.css</c>) of a part the example writes as plain markup, so no component of its own names them: the page of the example links them.</summary>
    public string[] Files { get; set; } = [];

    /// <summary>The id of the example, which never changes (it is in <c>catalogue-ids.txt</c>). Left out, it is the slug of the title; a title that changes then needs <c>Id = "&lt;old id&gt;"</c>.</summary>
    public string? Id { get; set; }
}

/// <summary>Names the files of a part (<c>c/&lt;Name&gt;.css</c>) around the markup of an example that no component of its own writes, so the page of the example links them like those of any part.</summary>
internal sealed class WithFiles(IComponent inner, params string[] files) : IComponent
{
    public void Write(ref Html h)
    {
        foreach (var file in files) h.Use(file);
        inner.Write(ref h);
    }
}

/// <summary>
/// The catalogue (KIT-02): the examples, found by their attribute in the order they are written, and the C# of each, cut out of the source file that is embedded in the assembly. Which public types of
/// Base.Ui need an example is <see cref="Required"/>.
/// </summary>
internal static class Catalogue
{
    internal sealed record Entry(string Group, string Id, string Title, string Note, Type[] Covers, Func<IComponent> Make, string Code, bool Wide = false);

    /// <summary>The groups, in the order the page shows them.</summary>
    public static readonly string[] Groups = ["Frame", "Actions", "Forms", "Lists", "Calendar", "Messages", "Dialogs", "Icons and marks", "Charts", "Parts with script", "Building blocks", "Media", "Updates"];

    /// <summary>
    /// What needs an entry: every public type of Base.Ui that is a component (it implements <see cref="IComponent"/>), and the few public types that are not components but are part of what a page is
    /// built from: the row buttons, the icon names and the sprite, the QR matrix, the colour presets and the error pages. Everything else public in Base.Ui (the writer, the texts, the pipeline) is
    /// plumbing, not a thing a page is made of.
    /// </summary>
    public static IEnumerable<Type> Required(Assembly ui) =>
        ui.GetExportedTypes().Where(t => !t.IsInterface && (!t.IsAbstract || t.IsSealed) && (t.GetInterfaces().Contains(typeof(IComponent)) || Extra.Contains(t.Name)) && !t.IsAssignableTo(typeof(Attribute)));

    private static readonly HashSet<string> Extra = ["RowAction", "Ic", "IconSprite", "IconSet", "Qr", "AccentPresets", "ErrorPages", "ButtonKind", "ColumnFrom", "RowKind", "ControlKind", "Choice", "NavLink", "FormState", "TableSelection", "BulkAction", "TableSort", "TablePanel", "TableUnder", "TableMenu", "CardVariant", "ListVariant"];

    public const string Path = "/base/catalog";

    // the part that is being written (the page is written in one go on one thread): its actions say "from=<part>" so the answer goes back to its anchor, not to the top of the long page (K03, decision 545)
    [ThreadStatic] private static string? _from;
    [ThreadStatic] private static bool _single;

    // what the person chose under the charts of the page (?catalog-area-r=30d&catalog-area-s=10111): the query of the request, set while the page is written
    [ThreadStatic] internal static Func<string, string?>? PickQuery;

    internal static string? Pick(string key) => PickQuery?.Invoke(key);

    internal static void Writing(string? id, bool single) { _from = id; _single = single; }

    /// <summary>The address of the page as a demo action of the part being written names it, with <paramref name="more"/> (<c>hint=counts</c>) in its query.</summary>
    internal static string Here(string? more = null)
    {
        var query = new List<string>(3);
        if (_from is not null && _single) query.Add("only=" + _from);
        if (_from is not null) query.Add("from=" + _from);
        if (more is not null) query.Add(more);
        return query.Count == 0 ? Path : Path + "?" + string.Join('&', query);
    }

    /// <summary>The address a demo action returns to: the part's anchor when <paramref name="from"/> names a part that exists (nothing else is ever put into the address), else the page.</summary>
    internal static string Back(string? from, string? only)
    {
        if (from is null || Entries.All(e => e.Id != from)) return Path;
        return Path + (only == from ? "?only=" + from : "?group=" + GroupSlug(Entries.First(e => e.Id == from).Group)) + "#c-" + from;
    }

    /// <summary>The name of a group in an address (<c>?group=</c>): letters and digits, the rest a dash.</summary>
    internal static string GroupSlug(string group) => string.Concat(group.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-'));

    /// <summary>The group a <c>?group=</c> names; any other value (or none) is the first group, and nothing of it is echoed.</summary>
    internal static string GroupFor(string? slug) => Groups.FirstOrDefault(g => GroupSlug(g) == slug) ?? Groups[0];

    private static readonly Lazy<IReadOnlyList<Entry>> All = new(Build);

    public static IReadOnlyList<Entry> Entries => All.Value;

    /// <summary>The generic type a covered type stands for (<c>Table&lt;&gt;</c> for <c>Table&lt;Row&gt;</c>).</summary>
    public static Type Open(Type t) => t.IsGenericType ? t.GetGenericTypeDefinition() : t;

    private static IReadOnlyList<Entry> Build()
    {
        var source = Source();
        var found = typeof(CatalogueExamples)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
            .Select(m => (Method: m, Attr: m.GetCustomAttribute<ExampleAttribute>()))
            .Where(x => x.Attr is not null)
            .OrderBy(x => Array.IndexOf(Groups, x.Attr!.Group) is var g && g >= 0 ? g : throw new InvalidOperationException($"The group '{x.Attr.Group}' is not in the list of groups."))
            .ThenBy(x => x.Method.MetadataToken)
            .Select(x => new Entry(x.Attr!.Group, x.Attr.Id ?? Slug(x.Attr.Title), x.Attr.Title, x.Attr.Note, x.Attr.Covers,
                () => x.Attr.Files.Length == 0 ? (IComponent)x.Method.Invoke(null, null)! : new WithFiles((IComponent)x.Method.Invoke(null, null)!, x.Attr.Files), CodeOf(source, x.Method.Name), x.Attr.Wide))
            .ToArray();
        var twice = found.GroupBy(e => e.Id).FirstOrDefault(g => g.Count() > 1);
        return twice is null ? found : throw new InvalidOperationException($"Two examples have the title '{twice.First().Title}'.");
    }

    internal static string Slug(string title) => string.Concat(title.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')).Trim('-');

    private static string Source()
    {
        // the examples may lie in several files of the partial class (CatalogueExamples.cs, CatalogueExamples.Parts.cs, ...): each is embedded as catalogue/<file>
        var assembly = typeof(Catalogue).Assembly;
        var source = new System.Text.StringBuilder();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("catalogue/", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            source.Append(reader.ReadToEnd()).Append('\n');
        }
        return source.Length > 0 ? source.ToString() : throw new InvalidOperationException("The source of the examples is not in the assembly.");
    }

    /// <summary>The lines between <c>// show</c> and <c>// end</c> in the method of this name, without their common indent.</summary>
    internal static string CodeOf(string source, string method)
    {
        var lines = source.Replace("\r\n", "\n").Split('\n');
        var start = Array.FindIndex(lines, l => l.Contains(" IComponent " + method + "()", StringComparison.Ordinal));
        if (start < 0) throw new InvalidOperationException($"The example {method} is not in the source.");
        var from = Array.FindIndex(lines, start, l => l.Trim() == "// show");
        var to = from < 0 ? -1 : Array.FindIndex(lines, from, l => l.Trim() == "// end");
        if (from < 0 || to < 0) throw new InvalidOperationException($"The example {method} has no // show ... // end.");
        var code = lines[(from + 1)..to];
        var indent = code.Where(l => l.Trim().Length > 0).Min(l => l.Length - l.TrimStart().Length);
        return System.Text.RegularExpressions.Regex.Replace(string.Join('\n', code.Select(l => l.Length >= indent ? l[indent..] : l)), @"\bHere\b|Catalogue\.Here\(""(hint=counts)""\)|Catalogue\.Here\(\)", m => m.Groups[1].Success ? "\"/base/catalog?" + m.Groups[1].Value + "\"" : "\"/base/catalog\"");
    }
}

/// <summary>The files of the catalogue's own look: the stylesheet of the 0.x catalogue, linked from <c>ui/</c>.</summary>
internal static class CatalogueFiles
{
    public const string Style = "catalog.css";
}

/// <summary>One example alone, for the bare answer: no code, no heading, nothing around it.</summary>
internal sealed class ExampleAlone(Catalogue.Entry entry, Func<string, string?>? query = null) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("cat-bare"u8);
        Catalogue.Writing(entry.Id, true);
        Catalogue.PickQuery = query;
        try { entry.Make().Write(ref h); } finally { Catalogue.Writing(null, false); Catalogue.PickQuery = null; }
        h.Close(Tag.Div);
    }
}

/// <summary>Writes the examples with their code, grouped; the page's one component.</summary>
internal sealed class CatalogueView(string? only = null, string? group = null, Func<string, string?>? query = null) : IComponent
{
    public void Write(ref Html h)
    {
        Catalogue.PickQuery = query;
        try { WriteAll(ref h); } finally { Catalogue.PickQuery = null; }
    }

    private void WriteAll(ref Html h)
    {
        // ?only=<slug>: one example alone (to look at it, to picture it); a slug that is none shows the whole page
        if (only is not null && Catalogue.Entries.FirstOrDefault(e => e.Id == only) is { } single)
        {
            h.Open(Tag.Nav); h.Class("cat-index"u8); h.Set(Attr.AriaLabel, "Catalogue");
            h.Open(Tag.A); h.Class("btn"u8); h.Class("ghost"u8); h.Set(Attr.Href, Catalogue.Back(single.Id, null)); h.Text("The whole catalogue"); h.Close(Tag.A);
            h.Close(Tag.Nav);
            Entry(ref h, single, linked: false);
            Preview(ref h, single.Id);
            return;
        }
        // one page per group (decision 816): the bar links to the group pages
        var current = Catalogue.GroupFor(group);
        h.Open(Tag.Nav); h.Class("cat-index"u8); h.Set(Attr.AriaLabel, "Groups");
        foreach (var g in Catalogue.Groups)
        {
            h.Open(Tag.A); h.Class("btn"u8); h.Class("ghost"u8);
            h.Set(Attr.Href, Catalogue.Path + "?group=" + Catalogue.GroupSlug(g)); if (g == current) h.Set(Attr.AriaCurrent, "page");
            h.Text(g); h.Close(Tag.A);
        }
        h.Close(Tag.Nav);
        h.Open(Tag.Section); h.Class("cat-group"u8); h.Set(Attr.Id, GroupId(current));
        h.Open(Tag.H2); h.Class("cat-group-title"u8); h.Text(current); h.Close(Tag.H2);
        foreach (var e in Catalogue.Entries.Where(e => e.Group == current)) Entry(ref h, e, linked: true);
        h.Close(Tag.Section);
    }

    /// <summary>The four frames of the bare answer under a single example: 375 px and 1280 px (scaled down by CSS), light and dark. Same origin; without script the frames still load (PAGE-01).</summary>
    private static void Preview(ref Html h, string id)
    {
        h.Open(Tag.Section); h.Class("cat-preview"u8); h.Set(Attr.AriaLabel, "Preview");
        h.Open(Tag.H3); h.Class("cat-preview-title"u8); h.Text("Preview"); h.Close(Tag.H3);
        h.Open(Tag.Div); h.Class("cat-frames"u8);
        foreach (var (width, scheme) in new[] { ("375", "light"), ("375", "dark"), ("1280", "light"), ("1280", "dark") })
        {
            var narrow = width == "375";
            var caption = width + " px, " + scheme;
            h.Open(Tag.Figure); h.Class("cat-pv"u8); h.Class(narrow ? "narrow"u8 : "wide"u8);
            h.Open(Tag.Div); h.Class("cat-pv-box"u8);
            h.Open(Tag.Iframe); h.Class("cat-frame"u8); h.Set(Attr.Src, Catalogue.Path + "?only=" + id + "&bare=1&scheme=" + scheme); h.Set(Attr.Title, caption);
            h.Close(Tag.Iframe);
            h.Close(Tag.Div);
            h.Open(Tag.Figcaption); h.Class("muted"u8); h.Text(caption); h.Close(Tag.Figcaption);
            h.Close(Tag.Figure);
        }
        h.Close(Tag.Div);
        h.Close(Tag.Section);
    }

    private static string GroupId(string group) => "g-" + Catalogue.GroupSlug(group);

    private static void Entry(ref Html h, Catalogue.Entry e, bool linked)
    {
        h.Open(Tag.Section); h.Class("cat-item"u8); if (e.Wide) h.Class("wide"u8); h.Set(Attr.Id, "c-" + e.Id);
        h.Open(Tag.H3); h.Class("cat-title"u8);
        if (linked) { h.Open(Tag.A); h.Set(Attr.Href, "/base/catalog?only=" + e.Id); h.Text(e.Title); h.Close(Tag.A); } else h.Text(e.Title);
        h.Close(Tag.H3);
        h.Open(Tag.P); h.Class("muted"u8); h.Text(e.Note); h.Close(Tag.P);
        h.Open(Tag.P); h.Class("cat-covers"u8);
        for (var i = 0; i < e.Covers.Length; i++)
        {
            if (i > 0) h.Text(" ");
            h.Open(Tag.Code); h.Text(Name(e.Covers[i])); h.Close(Tag.Code);
        }
        h.Close(Tag.P);
        h.Open(Tag.Div); h.Class("cat-pair"u8);
        h.Open(Tag.Div); h.Class("cat-demo"u8);
        Catalogue.Writing(e.Id, !linked);
        try { e.Make().Write(ref h); } finally { Catalogue.Writing(null, false); }
        h.Close(Tag.Div);
        h.Open(Tag.Pre); h.Class("cat-code"u8); h.Text(e.Code); h.Close(Tag.Pre);
        h.Close(Tag.Div);
        h.Close(Tag.Section);
    }

    private static string Name(Type t) => t.IsGenericTypeDefinition ? t.Name[..t.Name.IndexOf('`')] + "<>" : t.Name;
}

/// <summary>
/// The catalogue of the base at <c>/base/catalog</c> (KIT-02): every component of <c>Base.Ui</c> with a living example and the C# that makes it, for the people and agents who build apps. It needs a session
/// (any role). English only. A sent form of the page comes back to it with a hint, so the forms and the hint can be tried.
/// </summary>
[Page("/base/catalog", Permissions.Session)]
[Budget(Kb = 220)]   // (220 for the largest group page, 192 kB, one page per group, decision 816; the whole catalogue on one page had 610 once for the whole first wave of page patterns, decision 814: the list and item page, the head field, the settings layout, the form dialog; 590 with the list and item page examples, decision 812; 580 with the four state examples and their code, decision 810; 570 with the step card and the time zone pick of the first start, decision 802; 560 for the parts the apps wait for, decision 690, and the examples of post and swap, the bottom sheet and the add bar, decisions 731 and 732, and the options of decisions 590 to 596: six icons, three parts; 490 with the bar charts, decision 471; 470 with the explorer table, the action pill and the settings areas, decisions 421 and 422) a developer's page: every component, both icon packs (about 190 symbols) and the code of each example; it is not a page of an app's people
internal sealed class CataloguePage : Page
{
    private string? _only;
    private string? _scheme;
    private string? _group;
    private bool _bare;
    private Func<string, string?>? _query;

    public override ValueTask Load(PageContext c)
    {
        _query = k => c.Query(k);
        // the made-up mail of the locked frame's example (decision 869): answered as locked HTML, the way an app's own endpoint answers its mails; the pictures only with images=1
        if (c.Query("locked") == "sample") { c.File(Base.Web.Files.LockedHtml.Answer(CatalogueExamples.LockedSample, c.Query(LockedFrame.ImagesParam) == "1")); return ValueTask.CompletedTask; }
        _only = c.Query("only");
        _group = c.Query("group");
        // ?bare=1 with an id that is an example: that example alone, for the frames of the single view; ?scheme= only light or dark, for that answer (anything else is dropped, nothing is echoed)
        _bare = c.Query("bare") == "1" && Catalogue.Entries.Any(e => e.Id == _only);
        _scheme = c.Query("scheme") is "light" or "dark" ? c.Query("scheme") : null;
        // a demo link of a part (a sort link) comes with from=<part>: it goes back to the part's anchor (decision 545)
        if (c.Query("from") is { } from && Catalogue.Back(from, _only) is var back && back != Catalogue.Path) c.Redirect(back);
        return ValueTask.CompletedTask;
    }

    public override ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var back = Catalogue.Back(c.Query("from"), c.Query("only"));
        return ValueTask.FromResult(c.Query("hint") switch
        {
            "counts" => PageResult.Redirect(back, "catalog.hint.counts", [("changed", 12), ("kept", 3)], new HintAction("/base/catalog", "catalog.hint.undo")),
            _ => PageResult.Redirect(back, "catalog.hint"),
        });
    }

    // the badges are the catalogue's own example of MenuBadge: a count on the first place and the small icon on "/timeline" (never a dot), whatever the app calls them
    public override void Define(PageBody page)
    {
        if (Catalogue.Entries.FirstOrDefault(e => e.Id == _only) is { } entry)
        {
            if (_bare) { page.Title("catalog.title").Alone(_scheme).Add(new ExampleAlone(entry, _query)); return; }
            page.FramesSelf();       // the single view frames its own bare answer, and only the single view (SEC-02)
        }
        Whole(page);
    }

    private void Whole(PageBody page) => page.Title("catalog.title").Sub("catalog.sub").Badge("/", MenuBadge.Of(3)).Badge("/timeline", MenuBadge.Dot).Add(new ActionBar(null, null, new LinkButton("/base/catalog", "catalog.btn.primary", ButtonKind.Primary) { IconName = Ic.Check }, new LinkButton("/base/catalog", "catalog.btn.quiet", ButtonKind.Quiet) { IconName = Ic.X })).Add(new CatalogueView(_only, _group, _query));     // the live example of the top bar's actions (decision of 2026-12-14)
}

/// <summary>
/// The demo desk of the catalogue at <c>/base/catalog/desk</c> (SHELL-03, decision 389): a whole desktop shell with two example apps (their addresses are under <c>example.com</c>; the host of the demo lists four of them as programs a window may show, the fifth opens in a tab), the widgets, two windows and the launcher of a phone.
/// It keeps no desk: the side of the dock is a form that comes back with the side in the address, and the other changes (a pin, a favourite) come back unchanged; a real desktop page hands the posted fields to
/// <c>ChangeDesk</c>. English only, like the catalogue.
/// </summary>
[Page("/base/catalog/desk", Permissions.Session, Workspace = Workspace.Desktop)]
[Budget(Kb = 105)]   // the demo desk of an app that has a desk (search, saved layout) with the snap picker is a little over 100 kB (decision 737)
internal sealed class CatalogueDeskPage(BaseAppOptions options, Base.Web.Desk.ReadDesk? read = null) : Page
{
    private const string Path = "/base/catalog/desk";
    private static readonly AppEntry[] Apps =
    [
        new("todo", "Todo", "/icon.svg", Path, "tasks", Symbol: "check"), new("calendar", "Calendar", "/icon.svg", "https://calendar.example.com/", "dates", Symbol: "calendar"),
        new("notes", "Notes", "/icon.svg", "https://notes.example.com/", "school", Symbol: "school"), new("files", "Files", "/icon.svg", "https://files.example.com/", Symbol: "folder"),
        new("docker", "Docker", "/icon.svg", "https://docker.example.com/", Symbol: "cpu"), new("caddy", "Caddy", "/icon.svg", "https://caddy.example.com/", Symbol: "shield"), new("catalog", "Catalogue", "/icon.svg", "/base/catalog", Symbol: "folder"),
    ];

    /// <summary>What this host knows of the apps a window may show (a real desktop takes it from <c>DeskFrames</c>): four of the example apps; Caddy is not on it and opens in its own tab.</summary>
    private static readonly string[] Framed = ["https://calendar.example.com", "https://notes.example.com", "https://files.example.com", "https://docker.example.com"];

    private string? _q;
    private bool _live;
    private bool _widgets;
    private bool _empty;
    private string? _open, _local;
    private bool _save;
    private IReadOnlyList<DeskIcon> _icons = [];

    /// <summary><c>?empty=1</c>: a desk with no favourites, pins or widgets (the phone's home then shows every app). <c>?live=1</c>: the two example windows show their programs in frames (the example addresses, so a walkthrough or a test routes them); by default they show their text, because the example hosts do not exist.</summary>
    public override async ValueTask Load(PageContext c)
    {
        _save = c.Query("save") == "1" && read is not null;       // ?save=1 (an app with a desk): the wall's icons keep their cells at the person's desk, for the walkthrough of decision 737
        if (_save && await c.Run(read!, new None()) is { Ok: true } r) _icons = r.Value.Icons ?? [];
        Query(c);
    }

    private void Query(PageContext c) { _q = c.Query("q"); _live = c.Query("live") == "1"; _widgets = c.Query("widgets") == "1"; _empty = c.Query("empty") == "1"; _open = c.Query("open"); _local = DeskFrames.Normalize(c.Query("frame")) is { } o && o.StartsWith("http://", StringComparison.Ordinal) ? o : null; }

    public override ValueTask<PageResult> Post(PageContext c, FormData form) =>
        ValueTask.FromResult(PageResult.Redirect(Path));

    public override void Define(PageBody page)
    {
        var state = DeskState.Empty with
        {
            Widgets = [new DeskWidget("todo", "open", "1x1"), new DeskWidget("calendar", "today", "2x1"), new DeskWidget("todo", "list", "2x2")], Pinned = ["todo", "calendar", "files"], Favourites = ["todo", "calendar", "notes", "files"], Folders = [new DeskFolder("System", ["docker", "caddy"])],
            Windows = [new DeskWindow("calendar", "https://calendar.example.com/", 0.06, 0.06, 0.42, 0.5, "normal"), new DeskWindow("notes", "https://notes.example.com/", 0.12, 0.14, 0.42, 0.5, "normal"), new DeskWindow("todo", Path, 0.2, 0.22, 0.5, 0.58, "normal")],
        };
        if (_empty) state = state with { Widgets = [], Pinned = [], Favourites = [], Folders = [] };
        if (_save) state = state with { Icons = _icons };         // ?empty=1: a desk nobody has set up yet (decision 467)
        var tasks = new RowList(new ListRow(null, new Text("Call the dentist"), new Text("Today · 10:00")), new ListRow(null, new Text("Hand in the homework"), new Text("Today · 14:00")),
            new ListRow(null, new Text("Weekly shopping"), new Text("Today")), new ListRow(null, new Text("Check the electricity bill"), new Text("Yesterday"))) { Variant = ListVariant.Dense };
        var dates = new RowList(new ListRow(null, new Text("Dentist"), new Text("10:30")), new ListRow(null, new Text("Parents' evening"), new Text("14:00")), new ListRow(null, new Text("Training"), new Text("18:30"))) { Variant = ListVariant.Dense };
        page.Title("catalog.title").Desktop(new DeskFrame(state, _local is null ? Apps : [.. Apps, new AppEntry("local", "Local app", "/icon.svg", _local + "/", Symbol: "cpu")], Path)
        {
            Query = _q,
            SaveTo = _save ? "/api/desk" : null,
            SearchAt = options.Desk is null ? null : Base.Web.Desk.DeskPaths.Search,       // an app with a desk has the search of every source (decision 398)
            Frames = _local is null ? Framed : [.. Framed, _local],       // ?frame=http://localhost:PORT: a program of this machine, for a look at windows of another origin (only this machine is taken)
            Places = new AppEntry("catalog", "Catalogue", "/icon.svg", "/base/catalog", Symbol: "folder"),       // decision 502: with DeskOptions.OwnPlaces its own pages open as windows
            Open = _open,
            Windows = [new DeskWin(Apps[1], state.Windows[0], new El(Tag.Div, new El(Tag.H2, new Text("Next up")), dates).Class("d-demo")) { Live = _live }, new DeskWin(Apps[2], state.Windows[1], new El(Tag.Div, new El(Tag.H2, new Text("Notes")), new Text("A note about the week.")).Class("d-demo")) { Live = _live }, new DeskWin(Apps[0], state.Windows[2], new El(Tag.Div, new El(Tag.H2, new Text("Today")), tasks).Class("d-demo")) { Focus = true }],
            WidgetCatalog = _empty ? [] : WidgetsDemo.All, WidgetsOpen = _widgets,
            Glance = new El(Tag.Div, new El(Tag.B, new Text("Mon, 7 Dec")), new El(Tag.Span, new Text("10:30 Dentist · 7 tasks open"))).Class("d-glance"),
        });
    }
}

/// <summary>The widgets of the catalogue's demo desk: tiles written from the host's own markup (<see cref="WidgetEntry.Content"/>), one of each size; a real app's widget is a frame (decision 402).</summary>
internal static class WidgetsDemo
{
    public static IReadOnlyList<WidgetEntry> All { get; } =
    [
        new("todo", "Todo", "open", "Open tasks", [WidgetSize.Small, WidgetSize.Wide], "/base/catalog", Number("7", "tasks open")),
        new("calendar", "Calendar", "today", "Today", [WidgetSize.Wide, WidgetSize.Large], "/base/catalog", Dates()),
        new("todo", "Todo", "list", "Task list", [WidgetSize.Large], "/base/catalog", Tasks()),
    ];

    public static IComponent Number(string value, string label) => new WidgetNumber(new Text(value), new Text(label));

    private static IComponent Dates() => new RowList(new ListRow(null, new Text("Dentist"), new Text("10:30")), new ListRow(null, new Text("Parents' evening"), new Text("14:00")), new ListRow(null, new Text("Training"), new Text("18:30"))) { Variant = ListVariant.Dense };

    private static IComponent Tasks() => new RowList(new ListRow(null, new Text("Call the dentist"), new Text("Today · 10:00")), new ListRow(null, new Text("Hand in the homework"), new Text("Today · 14:00")),
        new ListRow(null, new Text("Weekly shopping"), new Text("Today")), new ListRow(null, new Text("Check the electricity bill"), new Text("Yesterday")), new ListRow(null, new Text("Book the trip"), new Text("Friday"))) { Variant = ListVariant.Dense };
}
