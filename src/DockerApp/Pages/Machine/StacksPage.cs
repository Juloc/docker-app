using System.Globalization;
using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// The stacks list, the first page of the app: base's one bar (search, state, whose, update) over base's explorer table (<see cref="StacksTable"/>). Everything lives in the address: <c>f</c> (running, problems, stopped), <c>tag</c> (core, app,
/// foreign), <c>u</c> (yes: an update is offered), <c>q</c> and the sort. Live by VALUES only (base decision 446).
/// </summary>
// the server writes the keys of every row (rule 30): 80 rows with them are about 200 kB
[Page("/stacks", "docker.read")]
[Budget(Kb = 210)]
public sealed class StacksPage(ReadOverview read, TextCatalog texts) : Page
{
    private OverviewView _all = OverviewView.NotRead;
    private IReadOnlyList<StackLine> _shown = [];
    private string _state = "", _tag = "", _update = "";
    private string? _query;
    private (string Key, bool Descending) _sort = ("name", false);
    private (string Verb, bool Ok, string? Job, string Name)? _ran;    // the note of an act of a stack's page that leads here (forget)
    private bool _canWrite;
    private string _host = "localhost";
    private FilterItem[] _filters = [];
    private string? _next;
    private int _count;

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

    /// <summary>Where an old sheet address (<c>?sheet=s:name</c> for a stack, <c>c:name</c> for a container) leads now: the page of that stack or container, or null for a word that names nothing.</summary>
    public static string? OldSheetTarget(string? key)
    {
        if (key is not { Length: > 2 } || key[1] != ':' || key[0] is not ('s' or 'c')) return null;
        var name = key[2..];
        if (!EngineNames.IsPlain(name)) return null;
        return (key[0] == 's' ? "/stacks/" : "/containers/") + Uri.EscapeDataString(name);
    }

    public static readonly string[] Verbs = ["restart", "stop", "start", "update", "pull", "down", "forget"];

    public override async ValueTask Load(PageContext c)
    {
        // the old address of a "..." sheet (?sheet=s:name or c:name) leads to the page of that stack or container
        if (OldSheetTarget(c.Query("sheet")) is { } target) { c.Redirect(target); return; }
        _canWrite = c.Allows("docker.write");
        var f = c.Query("f");
        _state = Lists.Pick(f, "running", "problems", "stopped");
        _tag = Lists.Pick(c.Query("tag"), "core", "app", "foreign");
        _update = f == "update" ? "yes" : Lists.Pick(c.Query("u"), "yes");
        _query = c.Query("q") is { Length: > 0 and <= 80 } q ? q : null;
        _sort = Explorer.ParseSort(c, StacksTable.SortKeys, "name");
        _ran = ReadNote(c);
        if (Uri.TryCreate(c.Origin, UriKind.Absolute, out var origin)) _host = origin.Host;
        // the choices count the stacks of the word searched, whatever is chosen; so one read serves both
        var result = await c.Run(read, new StackFilter(null, _query, Pictures: true));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _all = result.Value;
        _shown = Explorer.Sorted([.. _all.Stacks.Where(s => StackRules.Matches(s, _state, StackRules.ParseTag(_tag), _update == "yes")).OrderBy(s => s.Name, StringComparer.Ordinal)], _sort.Key, _sort.Descending, StacksTable.Sorts);
        _count = _shown.Count;
        (_shown, _next) = Lists.Cut(_shown, Lists.After(c), s => s.Name);
        var words = new Lists.Words(texts, c);
        var n = StackRules.Count(_all.Stacks);
        _filters =
        [
            FilterItem.Select("f", "filter.state", [words.Plain("", "chip.all"), words.Counted("running", "stk.filter.running", n.Running), words.Counted("problems", "stk.state.problem", _all.Stacks.Count(s => StackRules.Matches(s, "problems", null))), words.Counted("stopped", "stk.state.off", _all.Stacks.Count(s => StackRules.Matches(s, "stopped", null)))], _state),
            FilterItem.Select("tag", "filter.kind", [words.Plain("", "chip.all"), words.Counted("core", "sk.tag.core", n.Core), words.Counted("app", "sk.tag.app", n.App), words.Counted("foreign", "sk.tag.foreign", n.Foreign)], _tag),
            FilterItem.Select("u", "filter.update", [words.Plain("", "chip.all"), words.Counted("yes", "stk.filter.update", n.Updates)], _update).Sign(Signs.Update),
        ];
    }

    private string Here() => Lists.Address("/stacks", _sort, ("f", _state), ("tag", _tag), ("u", _update), ("q", _query));

    public override void Define(PageBody page)
    {
        page.Title("stacks.title").HeadUnseen().SearchInPage();
        if (_ran is { } r) page.Add(NoteView(r));
        foreach (var p in OverviewBodies.Problems(_all.Error, _all.Stacks.Count > 0, _all.Catalog)) page.Add(p);
        if (_canWrite) page.Add(RowKeys.Form(Here()));
        page.Add(StacksTable.Build(_shown, _all, _canWrite, _host, new EmptyState(Ic.Search, "stacks.none", "stacks.none.text"),
            Lists.Bar("stacks.search", "/stacks", _query, _filters, _sort), Lists.Foot(_count, _all.Stacks.Count, _next is null ? null : Lists.Address("/stacks", _sort, ("f", _state), ("tag", _tag), ("u", _update), ("q", _query), ("after", _next)), new EngineLine(_all.At, _all.Catalog)),
            new TableSort(_sort.Key, _sort.Descending, Lists.Address("/stacks", ("name", false), ("f", _state), ("tag", _tag), ("u", _update), ("q", _query)))));
        if (_canWrite) page.Add(new ActionBar(null, null, new LinkButton("/install", "stacks.install", ButtonKind.Primary) { IconName = "download" }, new LinkButton("/updates", "stacks.updates_all", ButtonKind.Quiet) { IconName = Signs.Update }, new LinkButton("/cleanup", "cleanup.link", ButtonKind.Quiet) { IconName = Signs.CleanUp }) { Pill = true });
        page.Add(new LiveRows(LiveNames.StreamStackCells, _all.Strip.Total, Here()));
    }
}
