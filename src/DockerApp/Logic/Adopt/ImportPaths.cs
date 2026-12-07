namespace DockerApp.Adopt;

/// <summary>A folder of the host, and where the stack file of the machine mounts it (read only) inside the app's container.</summary>
public sealed record ImportRoot(string Host, string Container);

/// <summary>Where a host path lands inside a root: the root, the path under it and the path in the container.</summary>
public sealed record ImportPath(ImportRoot Root, string Relative, string InContainer);

/// <summary>
/// The pure half of reading a found Compose file (DECISIONS 68): the list <c>DOCKER_IMPORT_ROOTS</c> (<c>host=container</c> pairs, comma separated, for example <c>/opt/stacks=/import/1</c>) and the mapping of a host path under one of those roots to
/// its path in the container. A path is taken only when it is absolute, has no <c>..</c>, no NUL and no backslash, and lies under a root by whole names (<c>/opt/stacks-x</c> is not under <c>/opt/stacks</c>). The symbolic links are the business of
/// <see cref="ImportFiles"/>, which knows the disk.
/// </summary>
public static class ImportPaths
{
    /// <summary>The roots of a setting; a pair that is not two clean absolute paths is left out (and named in <paramref name="ignored"/>), so half of it cannot widen what is read.</summary>
    public static IReadOnlyList<ImportRoot> Parse(string? setting, out IReadOnlyList<string> ignored)
    {
        var roots = new List<ImportRoot>();
        var bad = new List<string>();
        foreach (var pair in (setting ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            if (parts.Length == 2 && Clean(parts[0]) is { Length: > 1 } host && Clean(parts[1]) is { Length: > 1 } container) roots.Add(new ImportRoot(host, container));
            else bad.Add(pair.Length > 40 ? pair[..40] : pair);
        }
        ignored = bad;
        return roots;
    }

    /// <summary>The path without a trailing slash and without "." or empty parts; null when it is not an absolute path or holds "..", a NUL, a backslash or a control character.</summary>
    public static string? Clean(string? path)
    {
        if (path is not { Length: > 0 and <= 400 } || path[0] != '/' || path.Any(ch => ch is '\\' or '\0' || char.IsControl(ch))) return null;
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(p => p != ".").ToArray();
        return parts.Contains("..") ? null : "/" + string.Join('/', parts);
    }

    /// <summary>The place of a host path under a root, or null when it lies under none.</summary>
    public static ImportPath? Map(IReadOnlyList<ImportRoot> roots, string? hostPath)
    {
        if (Clean(hostPath) is not { } path) return null;
        foreach (var root in roots.OrderByDescending(r => r.Host.Length))
        {
            if (path == root.Host) return new ImportPath(root, "", root.Container);
            if (path.StartsWith(root.Host + "/", StringComparison.Ordinal))
            {
                var relative = path[(root.Host.Length + 1)..];
                return new ImportPath(root, relative, root.Container.TrimEnd('/') + "/" + relative);
            }
        }
        return null;
    }

    /// <summary>The file names Compose looks for in a project's folder, in its order.</summary>
    public static readonly string[] DefaultNames = ["compose.yaml", "compose.yml", "docker-compose.yaml", "docker-compose.yml"];

    /// <summary>The folder of a file path, or null.</summary>
    public static string? FolderOf(string path) => Clean(path) is { } p && p.LastIndexOf('/') is var i and > 0 ? p[..i] : null;
}
