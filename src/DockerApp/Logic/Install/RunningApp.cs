using System.Text.RegularExpressions;
using DockerApp.Updates;

namespace DockerApp.Install;

/// <summary>An image that runs: the service of its container, the reference it was made with and the fingerprints behind it.</summary>
public sealed record RunningImage(string? Service, string? Image, IReadOnlyList<string> Fingerprints);

/// <summary>
/// Which version of an app runs (decision 227), pure: read from the container that runs (its fingerprints against the catalog, else a tag of its own reference that reads as a version), from the stored file only when nothing runs. A version that neither says
/// is not guessed (null).
/// </summary>
public static partial class RunningApp
{
    [GeneratedRegex(@"^v?([0-9]{1,6})(?:\.([0-9]{1,6}))?(?:\.([0-9]{1,6}))?(?:-(.*))?\z")] private static partial Regex Version();
    [GeneratedRegex(@"^dev\.([0-9]{1,9})\z")] private static partial Regex Dev();

    /// <summary>
    /// <paramref name="running"/> are the images of the running containers of the app's project, <paramref name="storedImage"/> the image of the main service in the stored version that runs. <c>Runs</c>: something of the project runs.
    /// </summary>
    public static (bool Runs, string? Version) Of(CatalogData data, string app, CatalogInstall entry, IReadOnlyList<RunningImage> running, string? storedImage)
    {
        if (running.Count == 0) return (false, VersionOf(data, app, storedImage, []));
        var main = running.FirstOrDefault(r => r.Service == entry.Service) ?? running.FirstOrDefault(r => r.Service == app)
            ?? running.FirstOrDefault(r => ImageRef.Parse(r.Image) is { } found && ImageRef.Parse(entry.Image) is { } wanted && found.Registry == wanted.Registry && found.Repository == wanted.Repository);
        return (true, main is null ? null : VersionOf(data, app, main.Image, main.Fingerprints));
    }

    private static string? VersionOf(CatalogData data, string app, string? image, IReadOnlyList<string> fingerprints)
    {
        if (image is null) return null;
        var at = image.IndexOf('@');
        var prints = at < 0 ? fingerprints : [.. fingerprints, image[(at + 1)..]];
        if (data.Versions.Where(v => v.AppId == app && prints.Contains(v.Fingerprint)).MaxBy(v => CatalogFile.Order(v.Version)) is { } known) return known.Version;
        return ImageRef.Parse(image)?.Tag is { } tag && Version().IsMatch(tag) ? tag : null;
    }

    /// <summary>
    /// Whether <paramref name="offered"/> (a version of the catalog) is older than <paramref name="running"/>. Only what both say is compared: a running tag <c>1.2</c> is not newer than <c>1.2.5</c>; a release stands above its own <c>-dev.N</c>.
    /// </summary>
    public static bool Older(string offered, string running)
    {
        if (Version().Match(offered) is not { Success: true } a || Version().Match(running) is not { Success: true } b) return false;
        for (var i = 1; i <= 3; i++)
        {
            if (!a.Groups[i].Success || !b.Groups[i].Success) return false;
            var (x, y) = (int.Parse(a.Groups[i].Value, System.Globalization.CultureInfo.InvariantCulture), int.Parse(b.Groups[i].Value, System.Globalization.CultureInfo.InvariantCulture));
            if (x != y) return x < y;
        }
        static long Rank(Match m) => Dev().Match(m.Groups[4].Value) is { Success: true } d ? long.Parse(d.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : long.MaxValue;
        return Rank(a) < Rank(b);
    }
}
