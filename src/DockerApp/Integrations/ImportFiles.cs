using System.Text;
using DockerApp.Adopt;

namespace DockerApp;

/// <summary>What reading a found file gave: <see cref="Code"/> is <c>ok</c>, <c>no_roots</c> (the machine mounts no folder for this), <c>root_missing</c> (the root is named but not mounted), <c>outside</c> (the path lies under no root, or its real place does not), <c>missing</c>, <c>not_a_file</c>, <c>too_large</c> or <c>unreadable</c>.</summary>
public sealed record ImportRead(string Code, string? Text = null, string? Root = null, string? Relative = null)
{
    public bool Ok => Code == "ok";
}

/// <summary>
/// Reads the files of the Compose projects that run on the machine (decision 68). The app cannot read a path of the host; the stack file of the machine mounts the host's stack folders READ ONLY at <c>/import/&lt;n&gt;</c> and names them in
/// <c>DOCKER_IMPORT_ROOTS</c> (<c>host=container</c> pairs). A host path is mapped under a root (<see cref="ImportPaths"/>), then its REAL place is found by following every symbolic link by hand and must lie under the REAL place of the root: a link
/// that leads out of the folder (to <c>/etc</c>, to another root's neighbour) ends in <c>outside</c>, as does a path with <c>..</c>. Only a regular file is read, up to the limit asked for, as text.
/// </summary>
public sealed class ImportFiles(IConfiguration configuration, ILogger<ImportFiles> log)
{
    private IReadOnlyList<ImportRoot>? _roots;

    public IReadOnlyList<ImportRoot> Roots
    {
        get
        {
            if (_roots is not null) return _roots;
            var roots = ImportPaths.Parse(configuration["DOCKER_IMPORT_ROOTS"], out var ignored);
            foreach (var name in ignored) log.LogWarning("DOCKER_IMPORT_ROOTS: the entry {Entry} is not a pair of two clean absolute paths and is ignored", name);
            return _roots = roots;
        }
    }

    /// <summary>
    /// Whether a path that is the SAME on the host and in the container (an import root of the form <c>/x=/x</c>) is really there under its root: its real place, after every symbolic link, lies under the real place of the root (decision 101).
    /// A file or a folder that is missing, or a link that leads out, is not reachable.
    /// </summary>
    public bool Reachable(string? path)
    {
        if (Roots.Count == 0 || ImportPaths.Map(Roots, path) is not { } place || place.InContainer != ImportPaths.Clean(path)) return false;
        if (RealPath(place.Root.Container) is not { } root || RealPath(place.InContainer) is not { } real) return false;
        return real == root || real.StartsWith(root.TrimEnd('/') + "/", StringComparison.Ordinal);
    }

    public ImportRead Read(string? hostPath, int maxBytes)
    {
        if (Roots.Count == 0) return new ImportRead("no_roots");
        if (ImportPaths.Map(Roots, hostPath) is not { } place) return new ImportRead("outside");
        if (RealPath(place.Root.Container) is not { } root) return new ImportRead("root_missing");
        if (RealPath(place.InContainer) is not { } real) return new ImportRead("missing", Root: place.Root.Host, Relative: place.Relative);
        if (real != root && !real.StartsWith(root.TrimEnd('/') + "/", StringComparison.Ordinal)) return new ImportRead("outside");
        try
        {
            var info = new FileInfo(real);
            if (!info.Exists) return Directory.Exists(real) ? new ImportRead("not_a_file") : new ImportRead("missing", Root: place.Root.Host, Relative: place.Relative);
            using var stream = new FileStream(real, new FileStreamOptions { Mode = FileMode.Open, Access = FileAccess.Read, Share = FileShare.ReadWrite });
            // the open follows links by name again: a swap on the host between the check above and this open is caught by asking the open handle where it really is (ADOPT-4)
            if (!IsUnder(stream, root)) return new ImportRead("outside");
            if (stream.Length > maxBytes) return new ImportRead("too_large");
            var buffer = new byte[maxBytes + 1];
            var read = 0;
            int n;
            while (read < buffer.Length && (n = stream.Read(buffer, read, buffer.Length - read)) > 0) read += n;
            return read > maxBytes ? new ImportRead("too_large") : new ImportRead("ok", new UTF8Encoding(false).GetString(buffer, 0, read), place.Root.Host, place.Relative);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("A found file could not be read: {Reason}", e.GetType().Name);
            return new ImportRead("unreadable");
        }
    }

    /// <summary>
    /// A file a stack needs beside its Compose file (decision 246): <paramref name="relative"/> under the project's own <paramref name="folder"/> on the host. Read only when its real place, after every link, lies under the real place of that folder,
    /// and when it is a file of at most <paramref name="maxBytes"/>; null otherwise. The content goes nowhere but into the app's own folder.
    /// </summary>
    public byte[]? ReadBeside(string folder, string relative, int maxBytes)
    {
        var names = relative.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(p => p != ".").ToArray();
        if (Roots.Count == 0 || relative.StartsWith('/') || names.Length == 0 || names.Contains("..") || ImportPaths.Clean(folder) is not { } home) return null;
        if (ImportPaths.Map(Roots, home) is not { } place || ImportPaths.Map(Roots, home + "/" + string.Join('/', names)) is not { } file) return null;
        if (RealPath(place.InContainer) is not { } mine || RealPath(file.InContainer) is not { } real || !real.StartsWith(mine.TrimEnd('/') + "/", StringComparison.Ordinal)) return null;
        if (RealPath(place.Root.Container) is not { } root || mine != root && !mine.StartsWith(root.TrimEnd('/') + "/", StringComparison.Ordinal)) return null;
        try
        {
            if (new FileInfo(real) is not { Exists: true } info || info.Length > maxBytes) return null;
            using var stream = new FileStream(real, new FileStreamOptions { Mode = FileMode.Open, Access = FileAccess.Read, Share = FileShare.ReadWrite });
            if (!IsUnder(stream, mine)) return null;
            var buffer = new byte[maxBytes + 1];
            var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            return read > maxBytes ? null : buffer[..read];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("A file beside a Compose file could not be read: {Reason}", e.GetType().Name);
            return null;
        }
    }

    /// <summary>Whether an open file really lies under the real place of the root: the kernel's own answer for the handle (<c>/proc/self/fd/N</c>), not a name that could have been swapped since. False when it cannot be told.</summary>
    public static bool IsUnder(FileStream stream, string root)
    {
        string? target;
        try { target = new FileInfo("/proc/self/fd/" + stream.SafeFileHandle.DangerousGetHandle()).LinkTarget; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        return target is not null && (target == root || target.StartsWith(root.TrimEnd('/') + "/", StringComparison.Ordinal));
    }

    /// <summary>
    /// The real place of an absolute path: every name is followed one by one, a symbolic link is replaced by its target (an absolute one starts again from the top, a relative one from where the link stands), a <c>..</c> goes up. Null when a name
    /// is not there, or after 40 links (a loop).
    /// </summary>
    public static string? RealPath(string path)
    {
        var todo = new LinkedList<string>(path.Split('/', StringSplitOptions.RemoveEmptyEntries));
        var done = new List<string>();
        var hops = 0;
        while (todo.First is { } first)
        {
            todo.RemoveFirst();
            var name = first.Value;
            if (name == ".") continue;
            if (name == "..") { if (done.Count > 0) done.RemoveAt(done.Count - 1); continue; }
            var candidate = "/" + string.Join('/', done.Append(name));
            FileSystemInfo info = Directory.Exists(candidate) ? new DirectoryInfo(candidate) : new FileInfo(candidate);
            string? target;
            try { target = info.LinkTarget; }
            catch (IOException) { return null; }
            if (target is null)
            {
                if (!info.Exists) return null;
                done.Add(name);
                continue;
            }
            if (++hops > 40) return null;
            var parts = target.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (target.StartsWith('/')) done.Clear();
            for (var i = parts.Length - 1; i >= 0; i--) todo.AddFirst(parts[i]);
        }
        return "/" + string.Join('/', done);
    }
}
