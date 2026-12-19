namespace DockerApp.Install;

/// <summary>
/// Whether an app would get access to the Docker socket (decision 196): the store shows it per app. An entry of a source: its stored Compose text mounts a Docker socket path (a volume whose source is
/// <c>/var/run/docker.sock</c> or <c>/run/docker.sock</c>, short or long syntax); a text that cannot be read counts as access (the warning side).
/// </summary>
public static class SocketAccess
{
    private static readonly string[] SocketPaths = ["/var/run/docker.sock", "/run/docker.sock"];

    public static bool OfCompose(string? compose)
    {
        if (compose is null) return true;
        try
        {
            if (MiniYaml.Parse(compose).Get("services") is not YMap services) return false;
            foreach (var svc in services.Entries.Select(e => e.Value).OfType<YMap>())
                if (svc.Get("volumes") is YSeq volumes)
                    foreach (var v in volumes.Items)
                    {
                        var source = v switch
                        {
                            YScalar { Text: { } t } => t.Split(':')[0],
                            YMap m when m.Get("source") is YScalar { Text: { } s } => s,
                            _ => null,
                        };
                        if (source is not null && SocketPaths.Contains(source.Trim().TrimEnd('/'))) return true;
                    }
            return false;
        }
        catch (YamlError) { return true; }
    }
}
