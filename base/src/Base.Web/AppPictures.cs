namespace Base.Web;

/// <summary>
/// The pictures of the family's apps for a page that lists OTHER apps (an updates page): with <see cref="BaseAppOptions.AppPictures"/> the base serves the <c>icon.svg</c> of every set the build embedded at
/// <c>/base/app-pictures/{id}.svg</c>. The app names the sets in the MSBuild property <c>BaseAppIcon</c> (";" separates ids). One address per embedded set is mapped, so nothing of a request ever names a file.
/// </summary>
public static class AppPictures
{
    private static readonly HashSet<string> Embedded = new(AppIcons.Ids, StringComparer.Ordinal);

    /// <summary>The path of the picture of the set <paramref name="id"/> (for <c>ImageHref</c>), or null when no set of that id is embedded. It answers only in an app with <see cref="BaseAppOptions.AppPictures"/>.</summary>
    public static string? Href(string id) => Embedded.Contains(id) ? PathOf(id) : null;

    internal static string PathOf(string id) => "/base/app-pictures/" + id + ".svg";
}
