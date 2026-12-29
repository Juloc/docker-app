using System.Reflection;
using Base.Service;
using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>
/// One living example of the catalogue: <paramref name="covers"/> are the types it shows (of Base.Ui, a type is covered when some example names it). An app marks a static method without parameters that returns a
/// component with it, and its part is drawn in the group "This app" (GUIDE, decision 1137); <paramref name="group"/> is then not read.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class ExampleAttribute(string group, string title, string note, params Type[] covers) : Attribute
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

    /// <summary>The same files around another thing of the same example.</summary>
    internal IComponent Around(IComponent other) => new WithFiles(other, files);
}

/// <summary>
/// The catalogue (KIT-02): the examples, found by their attribute in the order they are written, and the C# of each, cut out of the source file that is embedded in the assembly. Which public types of
/// Base.Ui need an example is <see cref="Required"/>.
/// </summary>
internal static class Catalogue
{
    internal sealed record Entry(string Group, string Id, string Title, string Note, Type[] Covers, Func<IComponent> Make, string Code, bool Wide = false);

    /// <summary>The groups, in the order the page shows them.</summary>
    public static readonly string[] Groups = ["Frame", "Actions", "Forms", "Lists", "Choose and tidy", "Calendar", "Messages", "Dialogs", "Icons and marks", "Charts", "Records and totals", "Parts with script", "Building blocks", "Media", "Updates"];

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

    /// <summary>A part as the page names it (<c>Table&lt;&gt;</c>).</summary>
    internal static string Name(Type t) => t.IsGenericTypeDefinition ? t.Name[..t.Name.IndexOf('`')] + "<>" : t.Name;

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
        return System.Text.RegularExpressions.Regex.Replace(string.Join('\n', code.Select(l => l.Length >= indent ? l[indent..] : l)), @"\bHere\b|Catalogue\.Here\(""(hint=[a-z]+)""\)|Catalogue\.Here\(\)", m => m.Groups[1].Success ? "\"/base/catalog?" + m.Groups[1].Value + "\"" : "\"/base/catalog\"");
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
internal sealed class CatalogueView(string baseVersion, string? only = null, string? group = null, Func<string, string?>? query = null, IComponent? app = null) : IComponent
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
            EveryForm(ref h, single);
            Preview(ref h, single.Id);
            return;
        }
        // one page per group (decision 816): the bar links to the group pages
        var current = app is not null && group == Catalogue.GroupSlug(CatalogueApp.Group) ? CatalogueApp.Group : Catalogue.GroupFor(group);
        var n = CatalogueForms.Count();
        h.Open(Tag.P); h.Class("muted"u8); h.Text($"base {baseVersion}: parts with a choice {n.Parts}, forms {n.Forms}, shown {n.Shown}, on the list {n.Listed}"); h.Close(Tag.P);
        h.Open(Tag.Nav); h.Class("cat-index"u8); h.Set(Attr.AriaLabel, "Groups");
        foreach (var g in app is null ? Catalogue.Groups : [.. Catalogue.Groups, CatalogueApp.Group])
        {
            h.Open(Tag.A); h.Class("btn"u8); h.Class("ghost"u8);
            h.Set(Attr.Href, Catalogue.Path + "?group=" + Catalogue.GroupSlug(g)); if (g == current) h.Set(Attr.AriaCurrent, "page");
            h.Text(g); h.Close(Tag.A);
        }
        h.Close(Tag.Nav);
        h.Open(Tag.Section); h.Class("cat-group"u8); h.Set(Attr.Id, GroupId(current));
        h.Open(Tag.H2); h.Class("cat-group-title"u8); h.Text(current); h.Close(Tag.H2);
        if (current == CatalogueApp.Group) app!.Write(ref h);
        var entries = Catalogue.Entries.Where(e => e.Group == current).ToList();
        var inline = FormsInline.Contains(current);
        foreach (var e in entries)
        {
            Entry(ref h, e, linked: true, linkForms: !inline);
            if (inline) EveryForm(ref h, e);
        }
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

    /// <summary>The groups whose page holds the forms itself. In every other group the page would pass its budget with them, so each example links to them on its own page; a new group does too.</summary>
    private static readonly string[] FormsInline = ["Actions", "Messages", "Dialogs", "Icons and marks"];

    /// <summary>"Every form" (decision 1134): each value of each choice of the parts this example stands for, drawn with its name.</summary>
    private static void EveryForm(ref Html h, Catalogue.Entry e)
    {
        var sets = CatalogueForms.Of(e.Id);
        if (sets.Count == 0) return;
        h.Open(Tag.Section); h.Class("cat-item"u8); h.Set(Attr.Id, "f-" + e.Id); h.Set(Attr.AriaLabel, "Every form of " + e.Title);
        h.Open(Tag.H3); h.Class("cat-preview-title"u8); h.Text("Every form"); h.Close(Tag.H3);
        Catalogue.Writing(e.Id, true);
        try
        {
            foreach (var set in sets)
            {
                h.Open(Tag.P); h.Class("cat-covers"u8); h.Open(Tag.Code); h.Text(Catalogue.Name(set.Choice.Part) + " " + set.Choice.Member); h.Close(Tag.Code); h.Close(Tag.P);
                var cards = set.Forms.Select(f => (IComponent)new Card(null, new El(Tag.Div, new El(Tag.P, new Text(f.Name)).Class("muted"), f.Make()).Class("cat-demo")) { Variant = CardVariant.Flat, Flush = true }).ToArray();
                // a part laid out by the width of its panel (a table) gets the whole width; on a phone everything stands one under another
                (e.Wide ? (IComponent)new El(Tag.Div, cards).Class("stack") : new PanelGrid(cards)).Write(ref h);
            }
        }
        finally { Catalogue.Writing(null, false); }
        h.Close(Tag.Section);
    }

    private static string GroupId(string group) => "g-" + Catalogue.GroupSlug(group);

    private static void Entry(ref Html h, Catalogue.Entry e, bool linked, bool linkForms = false)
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
            h.Open(Tag.Code); h.Text(Catalogue.Name(e.Covers[i])); h.Close(Tag.Code);
        }
        if (linkForms && CatalogueForms.Of(e.Id).Count > 0)
        {
            // short: the longest group pages are close to their size (decision 816)
            h.Text(" "); h.Open(Tag.A); h.Set(Attr.Href, Catalogue.Path + "?only=" + e.Id); h.Text("Every form"); h.Close(Tag.A);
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
}

/// <summary>
/// The catalogue of the base at <c>/base/catalog</c> (KIT-02): every component of <c>Base.Ui</c> with a living example and the C# that makes it, for the people and agents who build apps. It needs a session
/// (any role). English only. A sent form of the page comes back to it with a hint, so the forms and the hint can be tried.
/// </summary>
[Page("/base/catalog", Permissions.Session)]
[Budget(Kb = 220)]   // (220 for the largest group page, 192 kB, one page per group, decision 816; the whole catalogue on one page had 610 once for the whole first wave of page patterns, decision 814: the list and item page, the head field, the settings layout, the form dialog; 590 with the list and item page examples, decision 812; 580 with the four state examples and their code, decision 810; 570 with the step card and the time zone pick of the first start, decision 802; 560 for the parts the apps wait for, decision 690, and the examples of post and swap, the bottom sheet and the add bar, decisions 731 and 732, and the options of decisions 590 to 596: six icons, three parts; 490 with the bar charts, decision 471; 470 with the explorer table, the action pill and the settings areas, decisions 421 and 422) a developer's page: every component, both icon packs (about 190 symbols) and the code of each example; it is not a page of an app's people
internal sealed class CataloguePage(AppInfo info, CatalogueApp app) : Page
{
    private string? _only;
    private string? _scheme;
    private string? _group;
    private bool _bare;
    private Func<string, string?>? _query;
    private string? _sheet;
    private BlockTimes? _ask;
    private string _back = Catalogue.Path;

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
        if (c.Query("from") is { } from && Catalogue.Back(from, _only) is var back && back != Catalogue.Path)
        {
            // the row a press opened (?panel=, since 1091 a press loads the page) stays open; only an id is ever put into the address
            var cut = back.IndexOf('#', StringComparison.Ordinal);
            c.Redirect(c.QueryGuid(TablePanel<object>.Query) is { } open ? back[..cut] + "&panel=" + open.ToString("D") + back[cut..] : back);
        }
        // the made-up entry sheet as a dialog: from a row example (?sheet=1) and from a tap on an empty time (?slot=<date>&at=<time>); only a date and a time are echoed
        if (c.Query("sheet") == "1") _sheet = "Di, 22. Dezember, 18:00–19:00";
        else if (DateOnly.TryParseExact(c.Query("slot"), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day) && TimeOnly.TryParseExact(c.Query("at"), "HH:mm", out var at))
            _sheet = day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + ", " + at.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        return ValueTask.CompletedTask;
    }

    public override ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var back = Catalogue.Back(c.Query("from"), c.Query("only"));
        // a dragged block of the time grid: "no" is refused, "ask" is a question first, any other is taken
        if (c.Query("hint") == "move" && BlockMove.TryRead(form, out var times))
        {
            if (times.Id == "ask") { _ask = times; _back = back; return ValueTask.FromResult(PageResult.Render()); }
            return ValueTask.FromResult(PageResult.Redirect(back, times.Id == "no" ? "catalog.drag.no" : "catalog.drag.done"));
        }
        // the choice example: a new or changed category is only said to be saved
        if (c.Query("hint") == "pick") return ValueTask.FromResult(PageResult.Redirect(Catalogue.Path + "?pick=done&made=new", "catalog.hint"));
        if (c.Query("hint") == "moved") return ValueTask.FromResult(PageResult.Redirect(back, "catalog.drag.done"));
        // a tapped sign of the day marks: the set of tapped signs travels in the address, only names of the examples' own shape are taken
        if (c.Query("hint") == "marks" && Marks(form.Get("marks"), form.Get("key")) is { } marks)
        {
            var at = back.IndexOf('#');
            var (head, anchor) = at < 0 ? (back, "") : (back[..at], back[at..]);
            return ValueTask.FromResult(PageResult.Redirect(head + (head.Contains('?') ? "&" : "?") + "marks=" + marks + anchor, "catalog.hint"));
        }
        // the board example: what each device shows travels in the address
        if (c.Query("hint") == "board" && BoardChange.Read(form) is { } change)
        {
            var state = CatalogueBoard.Apply(CatalogueBoard.Read(c.Query("wb")), change);
            var device = change.Device == BoardDevice.Phone ? "phone" : "pc";
            var to = CatalogueBoard.Address(back, state);
            var cut = to.IndexOf('#') is var f && f >= 0 ? f : to.Length;
            return ValueTask.FromResult(PageResult.Redirect(to[..cut] + "&edit=1&device=" + device + (c.Query("bare") == "1" ? "&bare=1" : "") + to[cut..]));
        }
        return ValueTask.FromResult(c.Query("hint") switch
        {
            "counts" => PageResult.Redirect(back, "catalog.hint.counts", [("changed", 12), ("kept", 3)], new HintAction("/base/catalog", "catalog.hint.undo")),
            _ => PageResult.Redirect(back, "catalog.hint"),
        });
    }

    private static string? Marks(string? tapped, string? key)
    {
        static bool Ok(string k) => k.Length is > 2 and <= 20 && k.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '.');
        if (key is null || !Ok(key)) return null;
        var set = (tapped ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Where(Ok).Take(30).ToList();
        if (!set.Remove(key)) set.Add(key);
        return string.Join(',', set);
    }

    // the badges are the catalogue's own example of MenuBadge: a count on the first place and the small icon on "/timeline" (never a dot), whatever the app calls them
    public override void Define(PageBody page)
    {
        if (_ask is { } ask)
        {
            var from = _back.IndexOf("#c-", StringComparison.Ordinal) is var cut && cut >= 0 ? "&from=" + _back[(cut + 3)..] : "";
            page.Title("catalog.title").Add(new DialogCard("catalog.drag.ask", _back,
                [new El(Tag.P, new T("catalog.drag.ask_text")), new Form(Catalogue.Path + "?hint=moved" + from) { Id = "move-ask" }], [],
                [new LinkButton(_back, "common.cancel", ButtonKind.Neutral), new Button("catalog.drag.confirm", ButtonKind.Primary) { FormId = "move-ask" }], 's'));
            return;
        }
        // the pages of the tree example of the pick field: the card its keys lay over the window, and the rows read anew afterwards
        if (_query?.Invoke("pick") == "new")
        {
            page.Title("catalog.title").Add(new DialogCard("picker.new", Catalogue.Path,
                [new Form(Catalogue.Path + "?hint=pick", new FormControl("name", "catalog.pick.name", FormState.Empty).Required().Autofocus()) { Id = "pick-new" }], [],
                [new LinkButton(Catalogue.Path, "common.cancel", ButtonKind.Quiet), new Button("common.save", ButtonKind.Primary) { FormId = "pick-new", IconName = Ic.Check }], 's'));
            return;
        }
        if (_query?.Invoke("pick") == "rows")
        {
            page.Title("catalog.title").Add(new PickList("category", [.. CatalogueExamples.CategoryRows(), new PickRow("new", "Newly added") { Colour = 2 }]) { NoneKey = "picker.none", Source = Catalogue.Path + "?pick=rows" });
            return;
        }
        if (_query?.Invoke("pick") == "checks")
        {
            page.Title("catalog.title").Add(new CheckTree("rows", "catalog.pick.accounts", [.. CatalogueExamples.ManyRows(), new PickRow("new", "Newly added") { Colour = 2 }]));
            return;
        }
        if (_sheet is { } when)
        {
            page.Title("catalog.title").Add(new DialogCard("catalog.entry.entry", Catalogue.Path, CatalogueExamples.EntrySheet(Catalogue.Path, when), [],
                [new LinkButton(Catalogue.Path, "common.cancel", ButtonKind.Neutral), new Button("common.save", ButtonKind.Primary) { FormId = "entry-sheet", IconName = Ic.Check }], 'l'));
            return;
        }
        if (Catalogue.Entries.FirstOrDefault(e => e.Id == _only) is { } entry)
        {
            if (_bare) { page.Title("catalog.title").Alone(_scheme).Add(new ExampleAlone(entry, _query)); return; }
            page.FramesSelf();       // the single view frames its own bare answer, and only the single view (SEC-02)
        }
        Whole(page);
    }

    private void Whole(PageBody page) => page.Title("catalog.title").Sub("catalog.sub").Badge("/", MenuBadge.Of(3)).Badge("/timeline", MenuBadge.Dot).Add(new ActionBar(null, null, new LinkButton("/base/catalog", "catalog.btn.primary", ButtonKind.Primary) { IconName = Ic.Check }, new LinkButton("/base/catalog", "catalog.btn.quiet", ButtonKind.Quiet) { IconName = Ic.X })).Add(new CatalogueView(info.BaseVersion, _only, _group, _query, new CatalogueAppView(info, app)));     // the live example of the top bar's actions (decision of 2026-12-14)
}

/// <summary>
/// The demo desk of the catalogue at <c>/base/catalog/desk</c> (SHELL-03, decision 389): a whole desktop shell with two example apps (their addresses are under <c>example.com</c>; the host of the demo lists four of them as programs a window may show, the fifth opens in a tab), the widgets, two windows and the launcher of a phone.
/// It keeps no desk: the side of the dock is a form that comes back with the side in the address, and the other changes (a pin, a favourite) come back unchanged; a real desktop page hands the posted fields to
/// <c>ChangeDesk</c>. English only, like the catalogue.
/// </summary>
[Page("/base/catalog/desk", Permissions.Session, Workspace = Workspace.Desktop)]
[Budget(Kb = 185)]   // (185 kB since the Remote and Updates mock apps of 21 Dec: two more apps on the wall and in the start menu, two own windows as templates; 175 kB since the look fixes of 21 Dec: the demo windows of Files and To-Do like the reference, the wall of eight apps; 160 kB since decisions 850 and 852: two more demo apps, the demo windows and the phone's glance cards, 151 kB) the demo desk of an app that has a desk (search, saved layout) with the snap picker (decision 737), the six layouts, the window list and the key menus (decision 823) is a little over 110 kB
internal sealed class CatalogueDeskPage(BaseAppOptions options, TextCatalog texts, Base.Web.Desk.ReadDesk? read = null) : Page
{
    private const string Path = "/base/catalog/desk";
    /// <summary>The demo's apps: their names are texts (<c>deskdemo.app.*</c>), so the desk of a German person says Dateien, Kalender, Notizen (the language of the request is read in <see cref="Load"/>).</summary>
    private static AppEntry[] MakeApps(TextSet set)
    {
        string N(string id) => System.Text.Encoding.UTF8.GetString(set.Get("deskdemo.app." + id));
        return
        [
            new("todo", N("todo"), "/icon.svg", Path, "tasks", Frame: true, Symbol: "check", ImageHref: AppIcons.FamilyPath("to-do")), new("calendar", N("calendar"), "/icon.svg", "https://calendar.example.com/", "dates", Symbol: "calendar", ImageHref: AppIcons.FamilyPath("calendar")),
            new("files", N("files"), "/icon.svg", "https://files.example.com/", Symbol: "folder", ImageHref: AppIcons.FamilyPath("files")), new("mail", N("mail"), "/icon.svg", "https://mail.example.com/", Symbol: "inbox", ImageHref: AppIcons.FamilyPath("mail")),
            new("photos", N("photos"), "/icon.svg", "https://photos.example.com/", Symbol: "image", ImageHref: AppIcons.FamilyPath("photos")), new("finance", N("finance"), "/icon.svg", "https://finance.example.com/", Symbol: "coin", ImageHref: AppIcons.FamilyPath("finance")),
            new("nas", "NAS", "/icon.svg", "https://nas.example.com/", Symbol: "disk", ImageHref: AppIcons.FamilyPath("nas")), new("docker", "Docker", "/icon.svg", "https://docker.example.com/", Symbol: "cpu", ImageHref: AppIcons.FamilyPath("docker")),
            new("catalog", N("catalog"), "/icon.svg", "/base/catalog", Symbol: "folder", ImageHref: AppIcons.FamilyPath("pages")),
            new("remote", N("remote"), "/icon.svg", "https://remote.example.com/", "remote desktop session", Frame: true, Symbol: "monitor", ImageHref: AppIcons.FamilyPath("remote")),
            new("updates", N("updates"), "/icon.svg", DeskDemoWindows.UpdatesOrigin, "update upgrade", Frame: true, Symbol: "refresh"),       // no picture of the family exists yet
        ];
    }

    private TextSet _set = texts.For(null);
    private AppEntry[]? _apps;
    private AppEntry[] All => _apps ??= MakeApps(_set);

    /// <summary>The eight apps of the demo wall (the reference: Dateien, Mail, Kalender, To-Do, Fotos, Finanzen, NAS, Docker); the ninth, the Catalogue with the family picture "pages", is only the desk's own place.</summary>
    private AppEntry[] Apps => [.. All[..8], All[9], All[10]];       // then the two mock apps, Remote and Updates (they open as windows from templates, OwnApps)

    private string Word(string key) => System.Text.Encoding.UTF8.GetString(_set.Get(key));

    /// <summary>What this host knows of the apps a window may show (a real desktop takes it from <c>DeskFrames</c>): four of the example apps; Caddy is not on it and opens in its own tab.</summary>
    private static readonly string[] Framed = ["https://calendar.example.com", "https://notes.example.com", "https://files.example.com", "https://docker.example.com", "https://mail.example.com", "https://photos.example.com", "https://remote.example.com", "https://updates.example.com"];

    private string? _q;
    private bool _live;
    private bool _widgets;
    private bool _empty;
    private bool _many, _noNotices, _keys;
    private string? _open, _local;
    private bool _save;
    private IReadOnlyList<DeskIcon> _icons = [];

    /// <summary><c>?empty=1</c>: a desk with no favourites, pins or widgets (the phone's home then shows every app). <c>?live=1</c>: the two example windows show their programs in frames (the example addresses, so a walkthrough or a test routes them); by default they show their text, because the example hosts do not exist.</summary>
    public override async ValueTask Load(PageContext c)
    {
        _save = c.Query("save") == "1" && read is not null;       // ?save=1 (an app with a desk): the wall's icons keep their cells at the person's desk, for the walkthrough of decision 737
        if (_save && await c.Run(read!, new None()) is { Ok: true } r) _icons = r.Value.Icons ?? [];
        _set = texts.For(c.Caller?.Language, c.Request.Headers.AcceptLanguage);       // the demo speaks the person's language (decision 850)
        _noNotices = c.Caller is { Unread: 0 };      // the demo panel shows made-up notices only to a person who has none of their own
        Query(c);
    }

    private void Query(PageContext c) { _q = c.Query("q"); _live = c.Query("live") == "1"; _widgets = c.Query("widgets") == "1"; _empty = c.Query("empty") == "1"; _open = c.Query("open"); _many = c.Query("many") == "1"; _keys = c.Query("keys") == "1"; _local = DeskFrames.Normalize(c.Query("frame")) is { } o && o.StartsWith("http://", StringComparison.Ordinal) ? o : null; }

    public override ValueTask<PageResult> Post(PageContext c, FormData form) =>
        ValueTask.FromResult(PageResult.Redirect(Path));

    /// <summary><c>?many=1</c>: three more windows of Todo (a desk with several windows of one app, for the strokes and the window list)</summary>
    private IEnumerable<DeskWin> ManyMore(DeskWindow first)
    {
        if (!_many) yield break;
        string[] titles = ["Todo \u00b7 school", "Todo \u00b7 a list with a very long title that has to be cut somewhere", "Todo \u00b7 holidays"];
        for (var i = 0; i < titles.Length; i++)
            yield return new DeskWin(Apps[0], new DeskWindow("todo", Path + "?n=" + (i + 2), 0.28 + i * 0.03, 0.3 + i * 0.04, 0.5, 0.5, "normal"), new El(Tag.Div, new El(Tag.H2, new Text(titles[i])), new Text("A window of the same app.")).Class("d-demo")) { Title = titles[i] };
    }

    public override void Define(PageBody page)
    {
        var state = DeskState.Empty with
        {
            Machines = [new DeskMachine("remote", "/s/nas", "NAS", 2, "NA", "desktop")],       // a pinned machine that is closed: a pale mark
            Widgets = [new DeskWidget("todo", "today", "1x1"), new DeskWidget("calendar", "today", "1x1")], Pinned = ["files", "mail", "calendar", "todo", "finance", "photos", "docker"], Favourites = ["files", "mail", "calendar", "todo", "photos", "finance", "nas", "docker", "remote", "updates"],
            Windows = [new DeskWindow("files", "https://files.example.com/", 0.03, 0.17, 0.51, 0.8, "normal"), new DeskWindow("todo", Path, 0.56, 0.17, 0.41, 0.8, "normal")],
        };
        if (_empty) state = state with { Machines = [], Widgets = [], Pinned = [], Favourites = [], Folders = [] };
        if (_save) state = state with { Icons = _icons };         // ?empty=1: a desk nobody has set up yet (decision 467)
        page.Title("catalog.title").Desktop(new DeskFrame(state, _local is null ? Apps : [.. Apps, new AppEntry("local", Word("deskdemo.app.local"), "/icon.svg", _local + "/", Symbol: "cpu")], Path)
        {
            Query = _q,
            SaveTo = _save ? "/api/desk" : null,
            SearchAt = options.Desk is null ? null : Base.Web.Desk.DeskPaths.Search,       // an app with a desk has the search of every source (decision 398)
            Frames = _local is null ? Framed : [.. Framed, _local],       // ?frame=http://localhost:PORT: a program of this machine, for a look at windows of another origin (only this machine is taken)
            Places = All[8],       // decision 502: with DeskOptions.OwnPlaces its own pages open as windows
            Open = _open,
            OwnApps = [new DeskWin(Apps[8], new DeskWindow("remote", "https://remote.example.com/", 0.1, 0.1, 0.7, 0.75, "normal"), DeskDemoWindows.Remote()) { Own = true, Bar = DeskDemoWindows.RemoteBar() }, new DeskWin(Apps[9], new DeskWindow("updates", DeskDemoWindows.UpdatesOrigin, 0.2, 0.12, 0.45, 0.7, "normal"), DeskDemoWindows.Updates()) { Own = true }],
            Windows = [new DeskWin(Apps[2], state.Windows[0], DeskDemoWindows.Files()) { Live = _live, Own = !_live }, new DeskWin(Apps[0], state.Windows[1], DeskDemoWindows.Todo()) { Own = true, Focus = true, Title = _many ? "Todo \u00b7 shopping" : null }, .. ManyMore(state.Windows[1])],
            WidgetCatalog = _empty ? [] : WidgetsDemo.All, WidgetsOpen = _widgets,
            Status = new DeskDemoRemote(),       // the pretend remote host (no made-up battery or load: a real host shows what it has)
            Updates = new DeskUpdates("updates", DeskDemoWindows.UpdatesOrigin, 3) { Image = AppIcons.FamilyPath("julos") },
            StartImage = AppIcons.FamilyPath("julos"),       // the start button is the JulOS picture
            RemoteImage = AppIcons.FamilyPath("remote"),
            RemoteApp = "remote",       // the Remote key stands by itself and opens the app; a window with sessions belongs to their groups (decision 969)
            NoticeCount = _noNotices ? 4 : 0,       // the badge of the taskbar: the four made-up notices of the panel
            NoticeApps = [new TrayApp(Apps[1], 2), new TrayApp(Apps[3], 1)],       // the phone's status bar: one small icon per app with notices (decision 851)
            Remote = Word("deskdemo.remote"),       // the chip of the status bar (decision 852); the demo's fixed values, a real host gives the open session and the device its own battery and connection
            Battery = 78, Online = true,
            Quick = [new QuickTile(Word("deskdemo.q.dark"), Ic.Moon, Path, Word("deskdemo.q.off")), new QuickTile(Word("deskdemo.q.dnd"), Ic.Bell, Path, Word("deskdemo.q.off")), new QuickTile(Word("deskdemo.q.ai"), Ic.Spark, Path, Word("deskdemo.q.ask"))],
            Glance = new ByLanguage((l, now) => new GlanceCard(WidgetsDemo.Appointments(l, now))),
            OfferPush = true, NoticeKeys = _keys,       // ?keys=1: the base's own panel with the keys under its list (decision 1048), fed by the person's notifications
            Notices = _noNotices && !_keys ? new ByLanguage((l, now) => new NoticeList(WidgetsDemo.Notices(l, now), Path)) : null,
        });
    }
}

/// <summary>The widgets of the catalogue's demo desk: tiles written from the host's own markup (<see cref="WidgetEntry.Content"/>), one of each size; a real app's widget is a frame (decision 402).</summary>
internal static class WidgetsDemo
{
    public static IReadOnlyList<WidgetEntry> All { get; } =
    [
        new("todo", "Todo", "open", "Open tasks", [WidgetSize.Small, WidgetSize.Wide], "/base/catalog", Number("7", "tasks open")),
        new("todo", "Todo", "today", "Today", [WidgetSize.Small, WidgetSize.Wide], "/base/catalog", new ByLanguage((l, now) => new TasksCard(Pick(l, "Today", "Heute"), Tasks(l)))),
        new("calendar", "Calendar", "today", "Today", [WidgetSize.Small, WidgetSize.Wide, WidgetSize.Large], "/base/catalog", new ByLanguage((l, now) => new AgendaCard(DateOnly.FromDateTime(now.UtcDateTime), Appointments(l, now)))),
        new("calendar", "Calendar", "list", "Dates", [WidgetSize.Wide, WidgetSize.Large], "/base/catalog", Dates()),
        new("todo", "Todo", "list", "Task list", [WidgetSize.Large], "/base/catalog", Tasks()),
    ];

    /// <summary>The demo's words follow the page's language (German or English).</summary>
    public static string Pick(string language, string en, string de) => language == "de" ? de : en;

    public static List<TaskLine> Tasks(string l) => [new(Pick(l, "Tidy up", "Bad putzen")), new(Pick(l, "Take out trash", "M\u00fcll rausbringen")), new(Pick(l, "Gift for Olivia", "Geschenk f\u00fcr Olivia")), new(Pick(l, "Call the dentist", "Zahnarzt anrufen"))];

    /// <summary>Made-up appointments of the day for the glance and the calendar card: the first one is always still ahead, so "Up next" has one.</summary>
    public static List<AgendaEvent> Appointments(string l, DateTimeOffset now)
    {
        return [new(Pick(l, "Doctor's appointment", "Termin Hausarzt"), now.AddHours(2), "15:00", Pick(l, "Park Clinic", "Praxis am Park"), 0), new(Pick(l, "Weekly market", "Wochenmarkt"), now.AddHours(5), "17:30", Pick(l, "Market square", "Marktplatz"), 2), new(Pick(l, "Training", "Training"), now.AddHours(8), "20:00", Pick(l, "Sports hall", "Sporthalle"), 5)];
    }

    /// <summary>Three made-up notices for the phone's panel: the remote session, a calendar reminder and a task that is due.</summary>
    public static List<NoticeEntry> Notices(string l, DateTimeOffset now)
    {
        return [new(4, Pick(l, "Updates", "Updates"), Pick(l, "Update available \u00b7 JulOS 1.0.2", "Update verf\u00fcgbar \u00b7 JulOS 1.0.2"), Pick(l, "Back up, download, install", "Sichern, herunterladen, installieren"), null, "info", now.AddMinutes(-2), false),
            new(1, Pick(l, "Office PC", "B\u00fcro-PC"), Pick(l, "Office PC connected", "B\u00fcro-PC verbunden"), Pick(l, "Remote session running for 25 min", "Remote-Sitzung l\u00e4uft seit 25 Min"), null, "ok", now.AddMinutes(-1), false),
            new(2, Pick(l, "Calendar", "Kalender"), Pick(l, "Doctor's appointment \u00b7 15:00", "Termin Hausarzt \u00b7 15:00"), Pick(l, "Park Clinic", "Praxis am Park"), null, "info", now.AddMinutes(-5), false),
            new(3, "To-Do", Pick(l, "Tidy up", "Bad putzen"), Pick(l, "Due today \u00b7 home", "Heute f\u00e4llig \u00b7 Wohnung"), null, "info", now.AddMinutes(-20), false)];
    }

    public static IComponent Number(string value, string label) => new WidgetNumber(new Text(value), new Text(label));

    private static IComponent Dates() => new RowList(new ListRow(null, new Text("Dentist"), new Text("10:30")), new ListRow(null, new Text("Parents' evening"), new Text("14:00")), new ListRow(null, new Text("Training"), new Text("18:30"))) { Variant = ListVariant.Dense };

    private static IComponent Tasks() => new RowList(new ListRow(null, new Text("Call the dentist"), new Text("Today · 10:00")), new ListRow(null, new Text("Hand in the homework"), new Text("Today · 14:00")),
        new ListRow(null, new Text("Weekly shopping"), new Text("Today")), new ListRow(null, new Text("Check the electricity bill"), new Text("Yesterday")), new ListRow(null, new Text("Book the trip"), new Text("Friday"))) { Variant = ListVariant.Dense };
}

/// <summary>The pretend remote sessions of the demo desk (Remote app): an element whose script tells the desk two machines and a terminal with windows and answers its own asks the way a remote host would. It tells the desk its sessions only while a Remote window is open. Only for a look at the taskbar with a remote app.</summary>
internal sealed class DeskDemoRemote : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/DeskDemo.css");
        h.Use("c/DeskDemo.js");
        h.Open(Tag.BDeskDemo);
        h.Set(Attr.Data("sessions"), "{\"office\":{\"name\":\"Office PC\",\"path\":\"/s/office\",\"mark\":{\"colour\":0},\"programs\":[{\"app\":\"files\"},{\"app\":\"mail\"},{\"app\":\"calendar\"},{\"app\":\"todo\"},{\"app\":\"docker\"}],\"windows\":[{\"id\":\"1\",\"app\":\"mail\",\"title\":\"Inbox\"},{\"id\":\"2\",\"app\":\"mail\",\"title\":\"Draft: trip plan\"},{\"id\":\"3\",\"app\":\"files\",\"title\":\"Projects\"}]},\"laptop\":{\"name\":\"Laptop\",\"path\":\"/s/laptop\",\"mark\":{\"colour\":4},\"programs\":[{\"app\":\"files\"},{\"app\":\"mail\"},{\"app\":\"calendar\"}],\"windows\":[{\"id\":\"1\",\"app\":\"mail\",\"title\":\"Inbox (laptop)\"}]},\"server\":{\"name\":\"Server\",\"path\":\"/s/server\",\"mark\":{\"colour\":7,\"label\":\"SV\",\"kind\":\"terminal\"},\"programs\":[],\"windows\":[{\"id\":\"1\",\"app\":\"terminal\",\"title\":\"shell\"},{\"id\":\"2\",\"app\":\"terminal\",\"title\":\"htop\"}]}}");
        h.Close(Tag.BDeskDemo);
    }
}

/// <summary>A part of the demo whose made-up data follows the page's language (the demo desk shows German words for a German person).</summary>
internal sealed class ByLanguage(Func<string, DateTimeOffset, IComponent> make) : IComponent
{
    public void Write(ref Html h) => make(h.Texts.Language, h.Context.Now).Write(ref h);
}
