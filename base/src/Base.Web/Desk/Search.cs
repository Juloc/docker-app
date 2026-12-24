using System.Net;
using System.Text;
using System.Text.Json;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Settings;
using Microsoft.Extensions.Logging;

namespace Base.Web.Desk;

/// <summary>
/// What a source is asked (decision 398): the words, the person and a few helpers so that a source needs no knowledge of the request. <see cref="RankOf"/> and <see cref="RankOfKey"/> are the comparison of the app search
/// (case and accents folded; 0 starts with it, 1 a word of it, 2 somewhere in it, -1 not). <see cref="RankOfKey"/> looks in every language of the texts, so a person who reads English finds a page by its German name too.
/// </summary>
public sealed class SearchQuery
{
    private readonly Permissions _permissions;
    private readonly TextCatalog _texts;

    internal SearchQuery(string text, Caller caller, int limit, Permissions permissions, TextCatalog texts)
    {
        Text = text;
        Folded = AppSearch.Fold(text);
        Caller = caller;
        Limit = limit;
        _permissions = permissions;
        _texts = texts;
    }

    /// <summary>The words as the person typed them, trimmed.</summary>
    public string Text { get; }

    /// <summary>The words folded (<see cref="AppSearch.Fold"/>): compare with <see cref="RankOf"/>.</summary>
    public string Folded { get; }

    public Caller Caller { get; }

    /// <summary>The most hits a source may give: it may give fewer; the search takes this many and no more.</summary>
    public int Limit { get; }

    /// <summary>Whether the person holds this permission.</summary>
    public bool Allows(string permission) => _permissions.Has(Caller.Role, permission);

    public int RankOf(string text) => AppSearch.Rank(AppSearch.Fold(text), Folded);

    public int RankOfKey(string textKey)
    {
        var best = -1;
        foreach (var language in _texts.Languages)
        {
            var set = _texts.For(language);
            if (!set.TryGet(textKey, out var bytes)) continue;
            var rank = RankOf(WebUtility.HtmlDecode(Encoding.UTF8.GetString(bytes)));
            if (rank >= 0 && (best < 0 || rank < best)) best = rank;
        }
        return best;
    }
}

/// <summary>
/// A source of the search of the desk (decision 398). The host registers it (<c>services.AddSingleton&lt;ISearchSource, MySource&gt;()</c>) and the person switches it on or off at the search page (the setting <c>desk.sources</c>).
/// The base has two: <c>apps</c> and <c>settings</c>; a later one (the contents of other apps, files) is the same interface. The search asks only the sources the person may use and has switched on.
/// </summary>
public interface ISearchSource
{
    /// <summary>The id of the source (the shape of an id of the desk: lower case, digits, dot, dash, underscore), the value of <c>desk.sources</c>.</summary>
    string Id { get; }

    /// <summary>The text key of its name: the title of its group and the label of its box.</summary>
    string NameKey { get; }

    /// <summary>The permission a person needs to use the source; a person without it never sees it.</summary>
    string Permission { get; }

    /// <summary>On for a person who has chosen nothing yet. The two of the base say yes; a source that reads other apps' contents or files says no, so nothing is searched that the person has not switched on.</summary>
    bool OnByDefault { get; }

    /// <summary>The hits for the words, best first; the search keeps the first <see cref="SearchQuery.Limit"/> that may be shown. A source that fails gives no group and breaks nothing.</summary>
    ValueTask<IReadOnlyList<SearchHit>> SearchAsync(SearchQuery query, CancellationToken ct);
}

/// <summary>The sources of the app in the order they are shown: the base's first, then the host's in the order it registered them. An id twice stops the start.</summary>
public sealed class SearchSources
{
    public SearchSources(IEnumerable<ISearchSource> all)
    {
        var list = all.OrderBy(s => s is AppsSource ? 0 : s is SettingsSource ? 1 : 2).ToList();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in list)
        {
            if (!DeskRules.IsId(s.Id)) throw new InvalidOperationException($"The search source '{s.Id}' has no id of the desk's shape (lower case, digits, dot, dash, underscore).");
            if (!seen.Add(s.Id)) throw new InvalidOperationException($"Two search sources have the id '{s.Id}'.");
        }
        All = list;
    }

    public IReadOnlyList<ISearchSource> All { get; }
}

/// <summary>The apps of the host (<see cref="DeskOptions.Apps"/>) that match the words, by name or by their keywords.</summary>
public sealed class AppsSource(BaseAppOptions options, IAppSymbols? symbols = null) : ISearchSource
{
    public string Id => "apps";
    public string NameKey => "search.source.apps";
    public string Permission => Permissions.Session;
    public bool OnByDefault => true;

    public ValueTask<IReadOnlyList<SearchHit>> SearchAsync(SearchQuery q, CancellationToken ct)
    {
        var apps = options.Desk?.Apps?.Invoke(q.Caller) ?? [];
        if (symbols is not null) apps = symbols.Fill(apps);
        IReadOnlyList<SearchHit> hits = [.. AppSearch.Filter(apps, q.Text).Select(a => new SearchHit(a.Name, a.Href) { Image = a.IconHref, Symbol = a.Symbol })];
        return ValueTask.FromResult(hits);
    }
}

/// <summary>
/// The pages of settings: the base's own pages the person may open and the app has (the account, the appearance, the connections, ...) and the places of the app's menu the person may open. A page is found by its title in
/// any language of the texts.
/// </summary>
public sealed class SettingsSource(BaseAppOptions options, ShellInfo shell) : ISearchSource
{
    public string Id => "settings";
    public string NameKey => "search.source.settings";
    public string Permission => Permissions.Session;
    public bool OnByDefault => true;

    // the pages of the base: where, the key of the title, the icon and who may open them (the page set an app leaves out is left out here too: BaseApp.ShownRoute)
    private static readonly (string Route, string Key, string Icon, string Permission)[] Pages =
    [
        ("/account", "account.title", Ic.User, Permissions.Session),
        ("/settings/appearance", "settings.appearance", Ic.Contrast, Permissions.Session),
        ("/settings/notifications", "quiet.title", Ic.Bell, Permissions.Session),
        ("/settings/ai", "ai.title", "spark", Permissions.Session),
        ("/settings/ai-tools", "aitools.title", Ic.Bot, Permissions.Session),
        ("/settings/ai-activity", "aiact.title", Ic.Activity, Permissions.Session),
        ("/settings/connections", "conn.title", "cloud", BasePermissions.Settings),
        ("/settings/connected-apps", "connect.apps_title", Ic.Grid, BasePermissions.Settings),
        ("/settings/outside", "outside.title", Ic.External, BasePermissions.Settings),
        ("/settings/installation", "install.title", "download", BasePermissions.Settings),
        ("/people", "people.title", Ic.Users, BasePermissions.People),
    ];

    public ValueTask<IReadOnlyList<SearchHit>> SearchAsync(SearchQuery q, CancellationToken ct)
    {
        var found = new List<(int Rank, SearchHit Hit)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var place in shell.Places)
        {
            var route = place.Path.Split('#')[0];
            if (!q.Allows(place.Permission) || !place.Passes(q.Caller) || q.RankOfKey(place.TextKey) is var rank && rank < 0 || !seen.Add(route)) continue;
            found.Add((rank, new SearchHit("", route) { TitleKey = place.TextKey, Icon = place.Icon }));
        }
        foreach (var (route, key, icon, permission) in Pages)
        {
            if (!q.Allows(permission) || !BaseApp.ShownRoute(route, options) || q.RankOfKey(key) is var rank && rank < 0 || !seen.Add(route)) continue;
            found.Add((rank, new SearchHit("", route) { TitleKey = key, Icon = icon }));
        }
        IReadOnlyList<SearchHit> hits = [.. found.OrderBy(f => f.Rank).Select(f => f.Hit)];
        return ValueTask.FromResult(hits);
    }
}

/// <summary>What the person typed (at most 100 characters; empty: no search, only the choice of sources).</summary>
public sealed record SearchInput(string? Q = null);

/// <summary>The groups found, in the order of the sources, and the sources the person may switch (with the state of each).</summary>
public sealed record SearchOutput(string Query, IReadOnlyList<SearchGroup> Groups, IReadOnlyList<SearchSourceChoice> Sources);

/// <summary>
/// The search of the desk (decision 398): asks every source that the person may use and has on (<c>desk.sources</c>; none chosen yet: those that are on by default), keeps the hits that may be shown, at most eight per source.
/// One read of the person's settings, then the sources; a source that fails gives no group. Any signed-in person.
/// </summary>
[NoTool("the search is the person's own on the desktop")]
[OnlyWithDesk]
public sealed class SearchDesk(SearchSources sources, SettingRules rules, Permissions permissions, TextCatalog texts, ILogger<SearchDesk> log) : Service<SearchInput, SearchOutput>
{
    public const int MaxQuery = 100, PerSource = 8;

    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override Error? Validate(SearchInput i)
    {
        var v = new Validator();
        v.OptionalText("q", i.Q, MaxQuery);
        return v.Error;
    }

    protected override async ValueTask<Result<SearchOutput>> Run(Call<SearchInput> c)
    {
        var stored = await c.Sql.PersonAsync(rules, c.UserId, c.Ct);
        HashSet<string>? chosen = null;
        if (stored.TryGetValue(DeskRules.Sources, out var json))
            try { chosen = JsonSerializer.Deserialize<List<string>>(json, DeskServices.Json)?.ToHashSet(StringComparer.Ordinal); } catch (JsonException) { }
        var query = new SearchQuery((c.In.Q ?? "").Trim(), c.Caller, PerSource, permissions, texts);
        var searching = AppSearch.Fold(query.Text).Length > 0;

        var choices = new List<SearchSourceChoice>();
        var groups = new List<SearchGroup>();
        foreach (var source in sources.All)
        {
            if (!permissions.Has(c.Caller.Role, source.Permission)) continue;
            var on = chosen?.Contains(source.Id) ?? source.OnByDefault;
            choices.Add(new SearchSourceChoice(source.Id, source.NameKey, on));
            if (!on || !searching) continue;
            try
            {
                var hits = (await source.SearchAsync(query, c.Ct)).Where(h => h.IsShown).Take(PerSource).ToList();
                if (hits.Count > 0) groups.Add(new SearchGroup(source.Id, source.NameKey, hits));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception e) { log.LogWarning(e, "The search source {Source} failed", source.Id); }
        }
        return new SearchOutput(query.Text, groups, choices);
    }
}
