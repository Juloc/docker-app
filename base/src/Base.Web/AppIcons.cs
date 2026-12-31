using System.Reflection;

namespace Base.Web;

/// <summary>
/// The designed app icons (<see cref="BaseAppOptions.AppIcon"/>): one folder per app id under <c>AppIcons/</c>, of which the build embeds only the id(s) named by the MSBuild property
/// <c>BaseAppIcon</c>, so an app carries its own set and no other. An app names nothing (decision 1173): the copy of the base brings the set that has the app's name (<c>scripts/lib.sh</c>, <c>AppIcons/names.txt</c>).
/// </summary>
internal static class AppIcons
{
    /// <summary>The files of a set: the path served and its content type.</summary>
    public static readonly IReadOnlyDictionary<string, string> Served = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["/icon.svg"] = "image/svg+xml", ["/icon-maskable.svg"] = "image/svg+xml", ["/icon-192.png"] = "image/png", ["/icon-512.png"] = "image/png",
        ["/icon-maskable-512.png"] = "image/png", ["/apple-touch-icon.png"] = "image/png",
        ["/favicon.svg"] = "image/svg+xml", ["/favicon-32.png"] = "image/png", ["/favicon.ico"] = "image/x-icon",
    };

    private static readonly Assembly Home = typeof(AppIcons).Assembly;

    private static string Resource(string id, string path) => $"appicons/{id}{path}";

    /// <summary>The ids of the sets this build embedded, in order.</summary>
    public static IReadOnlyList<string> Ids { get; } = [.. Home.GetManifestResourceNames().Where(n => n.StartsWith("appicons/", StringComparison.Ordinal)).Select(n => n.Split('/')[1]).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>The set of this app: the one its options name, else the only one this build carries, else null (its icons are drawn from its symbol).</summary>
    public static string? SetOf(BaseAppOptions o) => o.AppIcon ?? (Ids.Count == 1 ? Ids[0] : null);

    public static void Check(BaseAppOptions o)
    {
        if (o.AppIcon is not { } id) return;
        if (Home.GetManifestResourceStream(Resource(id, "/icon-512.png")) is null)
        {
            throw new InvalidOperationException($"AppIcon \"{id}\" is not an embedded icon set (embedded: {(Ids.Count == 0 ? "none" : string.Join(", ", Ids))}). Name the id of the app in its Directory.Build.props as <BaseAppIcon>{id}</BaseAppIcon> (ids: the folders of src/Base.Web/AppIcons).");
        }
    }

    /// <summary>The one-colour mark of a set for a notification's badge (<c>badge.svg</c>: the drawing on a 24 px grid, as a glyph of the icon file), or null when the set has none.</summary>
    public static string? Badge(string id) => Home.GetManifestResourceInfo(Resource(id, "/badge.svg")) is null ? null : System.Text.Encoding.UTF8.GetString(Read(id, "/badge.svg"));

    public static byte[] Read(string id, string path)
    {
        using var s = Home.GetManifestResourceStream(Resource(id, path)) ?? throw new InvalidOperationException($"The icon set \"{id}\" has no {path}.");
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    /// <summary>The route of the family's pictures (decision 843): GET, public like the app's own icon, an <c>img</c> source for <c>AppEntry.ImageHref</c> of this server.</summary>
    public const string FamilyPattern = "/base/app-icons/{name}.svg";

    /// <summary>The address of a family picture of THIS server, for <c>AppEntry.ImageHref</c>; the name is an id of <c>src/Base.Web/AppIcons</c>.</summary>
    /// None when this server has no such picture (an app's copy of an older base), so the entry keeps its symbol and no <c>img</c> points at a 404.
    public static string? FamilyPath(string name) => Family.Value.ContainsKey(name) ? "/base/app-icons/" + name + ".svg" : null;

    private static readonly Lazy<IReadOnlyDictionary<string, string>> Family = new(() => Home.GetManifestResourceNames()
        .Where(n => n.StartsWith("familyicons/", StringComparison.Ordinal))
        .ToDictionary(n => n["familyicons/".Length..].Replace('\\', '/').Split('/')[0], n => n, StringComparer.Ordinal));

    /// <summary>The names that exist (a request for any other name is a 404, never a read by a path).</summary>
    internal static IReadOnlyCollection<string> FamilyNames => Family.Value.Keys.ToArray();

    internal static void MapFamily(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder app)
    {
        app.MapGet(FamilyPattern, (string name, HttpContext ctx) =>
        {
            if (!Family.Value.TryGetValue(name, out var resource)) return Results.NotFound();
            using var s = Home.GetManifestResourceStream(resource)!;
            using var m = new MemoryStream();
            s.CopyTo(m);
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers.CacheControl = "public, max-age=86400";       // a day: the picture changes only with a new base
            return Results.Bytes(m.ToArray(), "image/svg+xml");
        }).ExcludeFromDescription();
    }
}
