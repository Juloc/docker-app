using System.Globalization;
using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// The stacks list (owner's decision of 11 Dec 2026, the first page of the app): a title with the count, the search, "group by tag", the strip of the machine's numbers, the chips (state and the automatic tags) and the table whose rows open their
/// containers (<see cref="StacksMarkup"/>). Everything lives in the address, so it works without script: <c>f</c> (running, problems, update), <c>tag</c> (core, app, foreign), <c>group</c> (tag), <c>q</c>, <c>open</c> (the open stacks) and <c>sheet</c>
/// (the sheet of one row). Live by VALUES only (base decision 446): the cells that change are set in place, so no redraw loses what is open.
/// </summary>
[Page("/stacks", "docker.read")]
public sealed class StacksPage(ReadOverview read) : Page
{
    private OverviewView _all = OverviewView.NotRead;
    private IReadOnlyList<StackLine> _shown = [];
    private string? _chip, _query, _group;
    private (string Verb, bool Ok, string? Job, string Name)? _ran;    // the note of an action that came back to the list (F9, F15)
    private StackLabel? _tag;
    private bool _canWrite;
    private ListCtx _ctx = null!;
    private IReadOnlySet<string> _open = new HashSet<string>();

    /// <summary>The names in <c>?open=a,b</c>: the stacks that are open (at most 50).</summary>
    public static IReadOnlySet<string> ParseOpen(string? text) => (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(50).ToHashSet(StringComparer.Ordinal);

    /// <summary>An address of the list that a part was given back: only a path of this list passes (no scheme, no other page), else the plain list.</summary>
    public static string SafeHere(string? here)
    {
        if (here is { Length: > 0 and < 400 } && here.StartsWith("/containers", StringComparison.Ordinal) && (here.Length == 11 || here[11] == '?') && !here.Contains('\\') && !here.Contains("//")) return here;    // a container's sheet is also opened on the containers list (C3)
        if (here is not { Length: > 0 and < 400 } || !here.StartsWith("/stacks", StringComparison.Ordinal) || here.Contains('\\') || here.Contains("//")) return "/stacks";
        if (here.Length == 7 || here[7] == '?') return here;
        // a stack's own page ("/stacks/name", "/stacks/name?...") is a place that actions come back to as well (the overview, C11)
        var end = here.IndexOf('?');
        var path = here[8..(end < 0 ? here.Length : end)];
        return here[7] == '/' && path.Length > 0 && !path.Contains('/') && EngineNames.IsPlain(Uri.UnescapeDataString(path)) ? here : "/stacks";
    }

    /// <summary>The note of an action that came back (<c>ran</c>, <c>res</c>, <c>job</c>, <c>stack</c> in the address), or null.</summary>
    public static (string Verb, bool Ok, string? Job, string Name)? ReadNote(PageContext c) =>
        c.Query("ran") is { Length: > 0 and < 20 } ran && c.Query("stack") is { } named && EngineNames.IsPlain(named) && Verbs.Contains(ran)
            ? (ran, c.Query("res") == "ok", c.Query("job") is { Length: > 0 and < 40 } j && j.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '-') ? j : null, named) : null;

    /// <summary>The words of that note, as the list and a stack's page write them.</summary>
    public static IComponent NoteView((string Verb, bool Ok, string? Job, string Name) r) =>
        new El(Tag.Div, new Notice(r.Ok ? "ok" : "danger", new TWith(r.Ok ? "stk.note.ok." + r.Verb : "stk.note.failed", "name", r.Name),
            r.Job is { } ? new Text(" ") : new Text(""), r.Job is { } j2 ? new El(Tag.A, new T("stk.note.job")).Set(Attr.Href, "/actions/" + j2) : new Text(""))).Class("stk-note");

    public static ListCtx Ctx(PageContext c, string here, IReadOnlySet<string> open)
    {
        var host = Uri.TryCreate(c.Origin, UriKind.Absolute, out var origin) ? origin.Host : "localhost";
        return new ListCtx(c.Allows("docker.write"), host, here, name => FoldAddress(here, open, name));
    }

    /// <summary>The address of the list with one stack opened or closed: <c>open</c> is rewritten in <paramref name="here"/> (the other words stay).</summary>
    public static string FoldAddress(string here, IReadOnlySet<string> open, string name)
    {
        var next = open.Contains(name) ? open.Where(o => o != name) : open.Append(name);
        var list = string.Join(',', next.Order(StringComparer.Ordinal));
        var q = here.IndexOf('?');
        var pairs = q < 0 ? [] : here[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries).Where(p => !p.StartsWith("open=", StringComparison.Ordinal) && !p.StartsWith("sheet=", StringComparison.Ordinal)).ToList();
        if (list.Length > 0) pairs.Add("open=" + Uri.EscapeDataString(list));
        return "/stacks" + (pairs.Count > 0 ? "?" + string.Join('&', pairs) : "");
    }

    /// <summary>Where an old sheet address (<c>?sheet=s:name</c> for a stack, <c>c:name</c> for a container) leads now: the page of that stack or container, or null for a word that names nothing.</summary>
    public static string? OldSheetTarget(string? key)
    {
        if (key is not { Length: > 2 } || key[1] != ':' || key[0] is not ('s' or 'c')) return null;
        var name = key[2..];
        if (!EngineNames.IsPlain(name)) return null;
        return (key[0] == 's' ? "/stacks/" : "/containers/") + Uri.EscapeDataString(name);
    }

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("docker.write");
        _chip = StackRules.ParseChip(c.Query("f"));
        _tag = StackRules.ParseTag(c.Query("tag"));
        _group = StackRules.ParseGroup(c.Query("group"));
        _query = c.Query("q") is { Length: > 0 and <= 80 } q ? q : null;
        _open = ParseOpen(c.Query("open"));
        // the old address of a "..." sheet (?sheet=s:name or c:name) leads to the page of that stack or container: the row's menu replaced the sheet (C12)
        if (OldSheetTarget(c.Query("sheet")) is { } target) { c.Redirect(target); return; }
        _ran = ReadNote(c);
        // the chips count the stacks of the word searched, whatever the chip; so the list is the counted ones cut to the chips here, and one read serves both
        var result = await c.Run(read, new StackFilter(null, _query));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _all = result.Value;
        _shown = [.. _all.Stacks.Where(s => StackRules.Matches(s, _chip, _tag))];
        _ctx = Ctx(c, Here(), _open);
    }

    private string Here(string? chip = "\0", StackLabel? tag = null, bool setTag = false, string? group = "\0")
    {
        var f = chip == "\0" ? _chip : chip;
        var t = setTag ? tag : _tag;
        var g = group == "\0" ? _group : group;
        return Explorer.Address("/stacks", ("f", f), ("tag", t is { } l ? StackRules.TagWord(l) : null), ("group", g), ("q", _query), ("open", _open.Count > 0 ? string.Join(',', _open.Order(StringComparer.Ordinal)) : null));
    }

    public static readonly string[] Verbs = ["restart", "stop", "start", "update", "pull", "down"];

    public override void Define(PageBody page)
    {
        page.Title("stacks.title").WithoutHead();
        if (_ran is { } r) page.Add(NoteView(r));
        var counts = StackRules.Count(_all.Stacks);
        page.Add(new Raw((ref Html h) => Top(ref h, counts)));
        foreach (var p in OverviewBodies.Problems(_all.Error, _all.Stacks.Count > 0, _all.Catalog)) page.Add(p);
        page.Add(new Raw((ref Html h) => Strip(ref h, counts)));
        page.Add(new Raw((ref Html h) => Chips(ref h, counts)));
        if (_shown.Count == 0) page.Add(new EmptyState(Ic.Search, "stacks.none", "stacks.none.text"));
        else page.Add(new StacksListView(StackRules.Group(_shown, _group), _ctx, _open));
        page.Add(new Raw((ref Html h) => Foot(ref h)));
        if (_canWrite) page.Add(new ActionBar(null, null, new LinkButton("/install", "stacks.install", ButtonKind.Primary) { IconName = "download" }, new LinkButton("/updates/run", "stacks.updates_all", ButtonKind.Quiet) { IconName = "up" }, new LinkButton("/cleanup", "cleanup.link", ButtonKind.Quiet) { IconName = "trash" }) { Pill = true, InHeadWide = true });
        page.Add(new LiveRows(LiveNames.StreamStackCells, _all.Strip.Total, Here()));
    }

    private static string N(long n) => n.ToString(CultureInfo.InvariantCulture);

    private void Top(ref Html h, StackCounts counts)
    {
        h.Open(Tag.Div); h.Class("stk-top");
        h.Open(Tag.H1); h.Class("stk-h1"); h.T("stacks.title"); h.Close(Tag.H1);
        h.Open(Tag.Span); h.Class("stk-count"); h.Number(counts.All); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("grow"); h.Close(Tag.Span);
        // a phone: the search is an icon that opens the field (script); without script the field stays shown (F11)
        h.Open(Tag.Button); h.Class("stk-find-btn"); h.Set(Attr.Type, "button"); h.Set(Attr.Of("aria-expanded"), "false"); h.AttrT(Attr.AriaLabel, "stacks.search"); h.AttrT(Attr.Title, "stacks.search"); Icon.Write(ref h, Ic.Search); h.Close(Tag.Button);
        List<(string, string)> keep = [];
        if (_chip is not null) keep.Add(("f", _chip));
        if (_tag is { } t) keep.Add(("tag", StackRules.TagWord(t)));
        if (_group is not null) keep.Add(("group", _group));
        if (_open.Count > 0) keep.Add(("open", string.Join(',', _open.Order(StringComparer.Ordinal))));
        new Toolbar("stacks.search", "/stacks") { SearchValue = _query ?? "", SearchPlaceholderKey = "stacks.search", Keep = keep }.Write(ref h);
        GroupLinks(ref h, "stk-group");
        // the page's actions stand in the head on a computer (the base's bar hides itself there, ActionBar.InHeadWide); this page has a head of its own, so it writes them here
        if (_canWrite)
        {
            h.Open(Tag.Span); h.Class("stk-top-acts");
            new LinkButton("/install", "stacks.install", ButtonKind.Primary) { IconName = "download" }.Write(ref h);
            new LinkButton("/updates/run", "stacks.updates_all", ButtonKind.Quiet) { IconName = "up" }.Write(ref h);
            new LinkButton("/cleanup", "cleanup.link", ButtonKind.Quiet) { IconName = "trash" }.Write(ref h);
            h.Close(Tag.Span);
        }
        h.Close(Tag.Div);
        // a phone has no floating bar here: the same three places as one small row under the head (CSS shows it under 640 px only)
        if (_canWrite)
        {
            h.Open(Tag.Div); h.Class("stk-qa");
            new LinkButton("/install", "stacks.install", ButtonKind.Quiet) { IconName = "download" }.Write(ref h);
            new LinkButton("/updates/run", "stacks.updates_all", ButtonKind.Quiet) { IconName = "up" }.Write(ref h);
            new LinkButton("/cleanup", "cleanup.link", ButtonKind.Quiet) { IconName = "trash" }.Write(ref h);
            h.Close(Tag.Div);
        }
    }

    /// <summary>"Group by": none or tag. Written twice: in the head (wide screens) and in the row of the chips (a phone, one scrolling row, F11); the style shows one of them.</summary>
    private void GroupLinks(ref Html h, string cls)
    {
        h.Open(Tag.Span); foreach (var c in cls.Split(' ')) h.Class(c); h.Set(Attr.Data("group"), ""); h.T("sk.group"); h.Text(" ");
        foreach (var (word, key) in new (string?, string)[] { (null, "sk.group.none"), ("tag", "sk.group.tag") })
        {
            h.Open(Tag.A); h.Set(Attr.Href, Here(group: word)); if (word == _group) { h.Class("on"); h.Set(Attr.AriaCurrent, "true"); } h.Set(Attr.Data("group-set"), word ?? ""); h.T(key); h.Close(Tag.A);
        }
        h.Close(Tag.Span);
    }

    private void Strip(ref Html h, StackCounts counts)
    {
        var s = _all.Strip;
        h.Open(Tag.Div); h.Class("stk-strip");
        NumCell(ref h, "", N(counts.Running), "sk.strip.running");
        NumCell(ref h, counts.Partly > 0 ? "warn" : "", N(counts.Partly), "sk.strip.partly");
        NumCell(ref h, counts.Stopped > 0 ? "bad" : "", N(counts.Stopped), "sk.strip.stopped");
        NumCell(ref h, "", N(counts.Containers), "sk.strip.containers");
        if (s.CpuPercent is { } cpu) NumCell(ref h, "", Fmt.Percent(ref h, cpu), "col.cpu");
        if (s.MemUsed is { } used)
        {
            h.Open(Tag.Span); h.Open(Tag.B); h.Text(Fmt.Bytes(ref h, used)); h.Close(Tag.B);
            if (s.MemTotal is { } total) { h.Text(" "); h.T("sk.strip.of", "total", Fmt.Bytes(ref h, total)); }
            h.Close(Tag.Span);
        }
        h.Open(Tag.Span); h.Open(Tag.B); if (counts.Updates > 0) h.Class("warn"); h.Number(counts.Updates); h.Close(Tag.B); h.Text(" "); h.Plural("sk.strip.updates", counts.Updates); h.Close(Tag.Span);
        h.Close(Tag.Div);
    }

    private static void NumCell(ref Html h, string cls, string number, string key) { h.Open(Tag.Span); h.Open(Tag.B); if (cls.Length > 0) h.Class(cls); h.Text(number); h.Close(Tag.B); h.Text(" "); h.T(key); h.Close(Tag.Span); }

    private static void ChipCell(ref Html h, string href, bool on, string? key, int n, StackLabel? label)
    {
        h.Open(Tag.A); h.Class("stk-chip"); if (on) { h.Class("on"); h.Set(Attr.AriaCurrent, "true"); } h.Set(Attr.Href, href);
        if (label is { } l) StacksMarkup.TagLabel(ref h, l); else { h.T(key!); h.Text(" "); }
        h.Number(n); h.Close(Tag.A);
    }

    private void Chips(ref Html h, StackCounts counts)
    {
        h.Open(Tag.Div); h.Class("stk-chips"); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "stacks.filter");
        GroupLinks(ref h, "stk-group stk-group-p");
        ChipCell(ref h, Here(null, null, true), _chip is null && _tag is null, "chip.all", counts.All, null);
        ChipCell(ref h, Here("running", _tag, true), _chip == "running", "sk.chip.running", counts.Running, null);
        ChipCell(ref h, Here("problems", _tag, true), _chip == "problems", "sk.chip.problems", counts.Problems, null);
        ChipCell(ref h, Here("update", _tag, true), _chip == "update", "sk.chip.update", counts.Updates, null);
        h.Open(Tag.Span); h.Class("vs"); h.Close(Tag.Span);
        ChipCell(ref h, Here(_chip, StackLabel.Core, true), _tag == StackLabel.Core, null, counts.Core, StackLabel.Core);
        ChipCell(ref h, Here(_chip, StackLabel.App, true), _tag == StackLabel.App, null, counts.App, StackLabel.App);
        ChipCell(ref h, Here(_chip, StackLabel.Foreign, true), _tag == StackLabel.Foreign, null, counts.Foreign, StackLabel.Foreign);
        h.Close(Tag.Div);
    }

    private void Foot(ref Html h)
    {
        h.Open(Tag.Div); h.Class("stk-foot-line");
        h.Open(Tag.P); h.Class("muted"); h.T("sk.hint"); h.Close(Tag.P);
        new EngineLine(_all.At, _all.Catalog).Write(ref h);
        h.Close(Tag.Div);
    }
}
