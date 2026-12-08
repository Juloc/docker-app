using Base.Service;
using Base.Ui;

namespace Base.Web.Desk;

/// <summary>
/// The search of the desk as a page (decision 398, SHELL-03): a GET form with the words in <c>?q=</c>, the results grouped by source, and the form that switches the sources of the person (kind <c>sources</c> of
/// <c>ChangeDesk</c>). It works without script; the panel of the desk types live against <see cref="DeskSearchResultsPart"/>. Mapped only for an app that has a desk. Any signed-in person.
/// </summary>
[Page(DeskSearchPage.Address, Permissions.Session, MaxBody = 4096)]
internal sealed class DeskSearchPage(SearchDesk search, ChangeDesk change) : Page
{
    public const string Address = DeskPaths.Search;

    private SearchOutput _found = new("", [], []);

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(search, new SearchInput(c.Query("q")));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _found = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(change, DeskChange.FromForm(form));
        return result.Ok ? PageResult.Redirect(Address + (form.Get("q") is { Length: > 0 } q ? "?q=" + Uri.EscapeDataString(q) : ""), "settings.saved") : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page)
    {
        page.Title("search.title").Layout("narrow stack");
        page.Add(new SearchField(Address, _found.Query) { Focus = true });
        page.Add(new SearchResults(_found.Query, _found.Groups));
        page.Add(new SearchSourceForm(Address, _found.Query, _found.Sources));
    }
}

/// <summary>The groups of a search and nothing else: what the panel of the desk fetches while the person types (a part, PERF-01). Opened by its address, a small page.</summary>
[Part(DeskSearchPage.Address + "/results", Permissions.Session)]
internal sealed class DeskSearchResultsPart(SearchDesk search) : Part
{
    private SearchOutput _found = new("", [], []);

    public override string? TitleKey => "search.title";

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(search, new SearchInput(c.Query("q")));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _found = result.Value;
    }

    public override IComponent Define() => new SearchResults(_found.Query, _found.Groups);
}
