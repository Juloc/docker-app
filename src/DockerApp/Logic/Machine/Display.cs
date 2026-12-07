namespace DockerApp.Machine;

/// <summary>How the pages say a state, a health or an error: the texts are chosen from closed sets, a word of Docker is never used as a key.</summary>
public static class Display
{
    public static string StateKey(string s) => s switch { "running" => "state.running", "exited" => "state.exited", "restarting" => "state.restarting", "paused" => "state.paused", "created" => "state.created", "removing" => "state.removing", "dead" => "state.dead", _ => "state.unknown" };

    public static string HealthKey(string s) => s switch { "healthy" => "health.healthy", "unhealthy" => "health.unhealthy", "starting" => "health.starting", _ => "health.none" };

    public static string ErrorKey(string code) => code switch
    {
        "unreachable" => "engine.err.unreachable", "refused" => "engine.err.refused", "bad_answer" => "engine.err.bad_answer", "api_too_old" => "engine.err.api_too_old", "busy" => "engine.err.busy",
        "protected" => "engine.err.protected", "self_unknown" => "engine.err.self_unknown", "not_read" => "engine.err.not_read", _ => "engine.err.other",
    };

    /// <summary>The image without its fingerprint (that is shown on its own) and without a long registry path: the last two parts.</summary>
    public static string ShortImage(string? image)
    {
        if (image is null) return "–";
        var at = image.IndexOf('@');
        var name = at >= 0 ? image[..at] : image;
        var parts = name.Split('/');
        return parts.Length > 2 ? string.Join('/', parts[^2..]) : name;
    }

    /// <summary>"sha256:" and the first twelve characters, then "…" and the last four: the whole value is a hover away on a real page, but a row has no room for 71 characters.</summary>
    public static string ShortFingerprint(string f) => f.Length > 24 ? f[..19] + "…" + f[^4..] : f;

    public static string CatalogKey(CatalogKind k) => k switch { CatalogKind.Current => "catalog.newest", CatalogKind.Newer => "catalog.newer_tag", CatalogKind.Unknown => "catalog.unknown", _ => "catalog.none" };
}
