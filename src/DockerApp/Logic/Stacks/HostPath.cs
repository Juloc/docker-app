namespace DockerApp.Stacks;

/// <summary>
/// Paths of the host as the check compares them (decision 71). <see cref="Lexical"/> takes out <c>.</c>, <c>..</c>, double and trailing slashes without asking any file system. <see cref="Normalise"/> also follows symbolic links, but only
/// those that <paramref name="link"/> can see (<see cref="Local"/> asks this file system: a link of the HOST that the container cannot see is not followed, so a grant is for the path as written once its words are plain; the owner should
/// grant the real folder). A path that is not absolute, or that holds more than <see cref="MaxHops"/> links, has no normal form (null), and so no exception covers it.
/// </summary>
public static class HostPath
{
    public const int MaxHops = 40;

    /// <summary>The target of a symbolic link at that path, or null when it is none (or not there).</summary>
    public static string? Local(string path)
    {
        try { return new FileInfo(path).LinkTarget; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>An absolute path made plain without touching a file system; null when it is not absolute.</summary>
    public static string? Lexical(string path) => Normalise(path, null);

    public static string? Normalise(string path, Func<string, string?>? link = null)
    {
        if (path.Length == 0 || path[0] != '/') return null;
        var rest = new Stack<string>(path.Split('/').Reverse());     // the next component is on top
        var done = new List<string>();
        var hops = 0;
        while (rest.Count > 0)
        {
            var part = rest.Pop();
            if (part is "" or ".") continue;
            if (part == "..") { if (done.Count > 0) done.RemoveAt(done.Count - 1); continue; }
            done.Add(part);
            if (link?.Invoke("/" + string.Join('/', done)) is not { Length: > 0 } target) continue;
            if (++hops > MaxHops) return null;
            // the link replaces the component: an absolute target starts over, a relative one is read from the folder that holds the link
            done.RemoveAt(done.Count - 1);
            if (target[0] == '/') done.Clear();
            foreach (var p in target.Split('/').Reverse()) rest.Push(p);
        }
        return "/" + string.Join('/', done);
    }
}
