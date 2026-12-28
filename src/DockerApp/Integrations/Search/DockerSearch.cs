using System.Net;
using System.Text;
using Base.Accounts;
using Base.Data;
using Base.Ui;
using Base.Web;
using Base.Web.Desk;
using DockerApp.Install;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Search;

/// <summary>
/// The app's source of the base's search (decision 211): stacks, containers, the apps of the store (installed and offered) and the app's own pages. Names only: no file, no setting, no log line can be a hit.
/// The containers and what runs come from the last look in memory (no call to Docker); the kept stacks and the entries of other sources are one statement each. Every hit leads to a page the person may open.
/// </summary>
public sealed class DockerSearch(MachineSnapshot machine, CatalogFile catalog, StackStore stacks, SourceStore sources, NpgsqlDataSource db, BaseAppOptions options, TextCatalog texts) : ISearchSource
{
    public string Id => "docker";
    public string NameKey => "search.source.docker";
    public string Permission => "docker.read";
    public bool OnByDefault => true;

    /// <summary>The pages that are no place of the menu: the address, the title's key and who may open it.</summary>
    private static readonly (string Route, string Key, string Icon, string Permission)[] More =
    [
        ("/install", "install.heading", "download", "docker.read"),
        ("/settings/updates", "upd.settings.card", "refresh", "docker.read"),
        ("/cleanup", "cleanup.title", Signs.CleanUp, "docker.write"),
        ("/foreign/add", "foreign.title", "download", "docker.write"),
        ("/install/sources", "install.src.title", "globe", Base.Accounts.BasePermissions.Settings),
    ];

    private readonly record struct Found(int Rank, int Group, string Name, SearchHit Hit);

    public async ValueTask<IReadOnlyList<SearchHit>> SearchAsync(SearchQuery q, CancellationToken ct)
    {
        if (!q.Allows(Permission)) return [];
        var language = texts.For(q.Caller.Language);
        string Say(string key) => language.TryGet(key, out var bytes) ? WebUtility.HtmlDecode(Encoding.UTF8.GetString(bytes)) : "";

        List<string> kept;
        List<(string App, string Label)> foreign;
        await using (var tx = await SqlTx.BeginAsync(db, ct))
        {
            kept = await stacks.NamesAsync(tx, ct);
            foreign = await sources.NamesAsync(tx, ct);
        }
        var view = machine.Current;
        var found = new List<Found>();
        void Add(int group, int rank, string name, SearchHit hit) { if (rank >= 0) found.Add(new Found(rank, group, name, hit)); }
        static string Part(string name) => Uri.EscapeDataString(name);

        var live = view.Stacks.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        var all = live.Union(kept).ToHashSet(StringComparer.Ordinal);
        foreach (var name in all)
            Add(0, q.RankOf(name), name, new SearchHit(name, "/stacks/" + Part(name)) { Sub = Say("search.kind.stack"), Icon = "list" });
        foreach (var c in view.Stacks.SelectMany(s => s.Containers))
            Add(1, q.RankOf(c.Name), c.Name, new SearchHit(c.Name, "/containers/" + Part(c.Name)) { Sub = Say("search.kind.container"), Icon = "cpu" });

        var data = catalog.Read();
        var apps = data.Installs.Select(i => (App: i.AppId, i.Label)).ToList();
        apps.AddRange(foreign.Where(f => apps.All(a => a.App != f.App)));
        foreach (var (app, label) in apps)
        {
            var installed = all.Contains(app);
            var href = installed ? "/stacks/" + Part(app) : q.Allows("docker.write") ? "/install/" + Part(app) : "/install";
            var rank = Best(q.RankOf(label), q.RankOf(app));
            // an installed app whose stack is found by its name anyway is one hit, not two
            if (installed && q.RankOf(app) >= 0) continue;
            Add(2, rank, label, new SearchHit(label, href) { Sub = Say(installed ? "search.kind.app_installed" : "search.kind.app_offered"), Icon = "grid" });
        }

        var routes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var place in options.Places)
            if (q.Allows(place.Permission) && routes.Add(place.Path))
                Add(3, q.RankOfKey(place.TextKey), Say(place.TextKey), new SearchHit("", place.Path) { TitleKey = place.TextKey, Sub = Say("search.kind.page"), Icon = place.Icon });
        foreach (var (route, key, icon, permission) in More)
            if (q.Allows(permission) && routes.Add(route))
                Add(3, q.RankOfKey(key), Say(key), new SearchHit("", route) { TitleKey = key, Sub = Say("search.kind.page"), Icon = icon });

        return [.. found.OrderBy(f => f.Rank).ThenBy(f => f.Group).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Select(f => f.Hit).Take(q.Limit)];
    }

    private static int Best(int a, int b) => a < 0 ? b : b < 0 ? a : Math.Min(a, b);
}
