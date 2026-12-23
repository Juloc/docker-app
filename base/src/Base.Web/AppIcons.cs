using System.Reflection;

namespace Base.Web;

/// <summary>
/// The designed app icons (<see cref="BaseAppOptions.AppIcon"/>): one folder per app id under <c>AppIcons/</c>, of which the build embeds only the id(s) named by the MSBuild property
/// <c>BaseAppIcon</c>, so an app carries its own set and no other. Opt-in: an app without the option never reads them.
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

    public static void Check(BaseAppOptions o)
    {
        if (o.AppIcon is not { } id) return;
        if (Home.GetManifestResourceStream(Resource(id, "/icon-512.png")) is null)
        {
            throw new InvalidOperationException($"AppIcon \"{id}\" is not an embedded icon set (embedded: {(Ids.Count == 0 ? "none" : string.Join(", ", Ids))}). Name the id of the app in its Directory.Build.props as <BaseAppIcon>{id}</BaseAppIcon> (ids: the folders of src/Base.Web/AppIcons).");
        }
    }

    public static byte[] Read(string id, string path)
    {
        using var s = Home.GetManifestResourceStream(Resource(id, path)) ?? throw new InvalidOperationException($"The icon set \"{id}\" has no {path}.");
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }
}
