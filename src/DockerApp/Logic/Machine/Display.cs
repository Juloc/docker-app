namespace DockerApp.Machine;

/// <summary>How the pages say a state, a health or an error: the texts are chosen from closed sets, a word of Docker is never used as a key.</summary>
public static class Display
{
    public static string StateKey(string s) => s switch { "running" => "state.running", "exited" => "state.exited", "restarting" => "state.restarting", "paused" => "state.paused", "created" => "state.created", "removing" => "state.removing", "dead" => "state.dead", _ => "state.unknown" };

    public static string StateKind(ContainerRow r) => r.State switch { "running" => "ok", "exited" => r.ExitCode == 0 ? "" : "danger", "restarting" or "paused" => "warn", "dead" => "danger", _ => "" };

    public static string HealthKey(string s) => s switch { "healthy" => "health.healthy", "unhealthy" => "health.unhealthy", "starting" => "health.starting", _ => "health.none" };

    public static string HealthKind(string s) => s switch { "healthy" => "ok", "unhealthy" => "danger", "starting" => "warn", _ => "" };

    public static string ErrorKey(string code) => code switch
    {
        "unreachable" => "filter.err.unreachable", "denied" => "filter.err.denied", "docker_unavailable" => "filter.err.docker_unavailable", "docker_refused" => "filter.err.docker_refused",
        "busy" => "filter.err.busy", "protected" => "filter.err.protected", "self_unknown" => "filter.err.self_unknown", "not_read" => "filter.err.not_read", _ => "filter.err.other",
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

    /// <summary>The badge kind of a container's tag in a list that mixes states: danger when it needs a look, wait when a newer image is known, ok when all is well.</summary>
    public static (string Key, string Kind) Verdict(ContainerRow r) =>
        !r.Fine ? (r.Health == "unhealthy" ? "health.unhealthy" : Display.StateKey(r.State), "danger") : r.Catalog.Kind == CatalogKind.Newer ? ("catalog.newer_tag", "wait") : ("machine.fine", "ok");

    public static string StackKey(StackState s) => s switch { StackState.Look => "machine.tag.look", StackState.Newer => "machine.tag.newer", StackState.Stopped => "machine.tag.stopped", _ => "machine.tag.fine" };

    public static string StackKind(StackState s) => s switch { StackState.Look => "danger", StackState.Newer => "wait", StackState.Stopped => "no", _ => "ok" };

    public static string CatalogKey(CatalogKind k) => k switch { CatalogKind.Current => "catalog.newest", CatalogKind.Newer => "catalog.newer_tag", CatalogKind.Unknown => "catalog.unknown", _ => "catalog.none" };
}
