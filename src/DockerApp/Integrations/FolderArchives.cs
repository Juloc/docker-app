using System.Formats.Tar;
using System.IO.Compression;
using DockerApp.Adopt;
using DockerApp.Backup;

namespace DockerApp;

/// <summary>The archive of one import root for a set of the machine backup, how many files it holds and what it does not hold, with the reason.</summary>
public sealed record FolderArchive(byte[] TarGz, int Files, IReadOnlyList<SkippedItem> Left);

/// <summary>
/// The import roots the app is given (<c>DOCKER_IMPORT_ROOTS</c>, mounted read only) as an archive in the machine backup (decision 210): the Compose and environment files of the stacks that are kept there. Regular files only; no link is followed or
/// stored; a file is read through a handle whose real place lies under the root. The limits keep a root that also holds data from filling the set: Compose and environment files are taken first, then the rest from the top down, until a limit is reached.
/// </summary>
public sealed partial class ImportFiles
{
    public const int MostFiles = 2000, MostEntries = 20_000, MostDepth = 12;
    public const long MostBytes = 64L << 20, MostFile = 8L << 20;

    public const string Limit = "folder_limit", Missing = "folder_missing", Links = "folder_links", Unreadable = "folder_unreadable";

    private static bool IsSetting(string name) =>
        name.EndsWith(".env", StringComparison.OrdinalIgnoreCase) || (name.Contains("compose", StringComparison.OrdinalIgnoreCase) && (name.EndsWith(".yml", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase)));

    /// <summary>The archive of a root; null when the root is not there.</summary>
    public FolderArchive? Archive(ImportRoot root, CancellationToken ct)
    {
        if (RealPath(root.Container) is not { } real || !Directory.Exists(real)) return null;
        var found = new List<(string Full, string Name, long Length, int Depth)>();
        var queue = new Queue<(string Dir, string Below, int Depth)>();
        queue.Enqueue((real, "", 0));
        bool cut = false, links = false, unreadable = false;
        var seen = 0;
        while (queue.Count > 0 && !cut)
        {
            ct.ThrowIfCancellationRequested();
            var (dir, below, depth) = queue.Dequeue();
            try
            {
                foreach (var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos().OrderBy(e => e.Name, StringComparer.Ordinal))
                {
                    if (++seen > MostEntries) { cut = true; break; }
                    var name = below + entry.Name;
                    if (entry.LinkTarget is not null) { links = true; continue; }
                    if (entry is DirectoryInfo)
                    {
                        if (depth + 1 >= MostDepth) cut = true;
                        else queue.Enqueue((entry.FullName, name + "/", depth + 1));
                    }
                    else if (entry is FileInfo file) found.Add((file.FullName, name, file.Length, depth));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { unreadable = true; }
        }
        var folders = new HashSet<string>(StringComparer.Ordinal);
        using var packed = new MemoryStream();
        var count = 0;
        long total = 0;
        using (var gzip = new GZipStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        using (var tar = new TarWriter(gzip, TarEntryFormat.Gnu, leaveOpen: true))
        {
            foreach (var f in found.OrderByDescending(f => IsSetting(f.Name)).ThenBy(f => f.Depth).ThenBy(f => f.Name, StringComparer.Ordinal))
            {
                ct.ThrowIfCancellationRequested();
                if (count >= MostFiles || f.Length > MostFile || total + f.Length > MostBytes) { cut = true; continue; }
                byte[] content;
                UnixFileMode mode;
                try
                {
                    mode = ModeOf(f.Full);
                    // only what has a size is opened: a pipe or a socket has none, and opening one could wait for ever
                    if (f.Length == 0) content = [];
                    else
                    {
                        using var stream = new FileStream(f.Full, new FileStreamOptions { Mode = FileMode.Open, Access = FileAccess.Read, Share = FileShare.ReadWrite });
                        if (!IsUnder(stream, real)) { links = true; continue; }
                        var buffer = new MemoryStream();
                        var chunk = new byte[81920];
                        int n;
                        while ((n = stream.Read(chunk, 0, chunk.Length)) > 0 && buffer.Length <= MostFile) buffer.Write(chunk, 0, n);
                        if (buffer.Length > MostFile) { cut = true; continue; }
                        content = buffer.ToArray();
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { unreadable = true; continue; }
                var parts = f.Name.Split('/');
                for (var i = 1; i < parts.Length; i++)
                {
                    var parent = string.Join('/', parts[..i]) + "/";
                    if (!folders.Add(parent)) continue;
                    var at = new GnuTarEntry(TarEntryType.Directory, parent);
                    try { at.Mode = ModeOf(Path.Combine(real, parent)); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                    tar.WriteEntry(at);
                }
                tar.WriteEntry(new GnuTarEntry(TarEntryType.RegularFile, f.Name) { Mode = mode, DataStream = new MemoryStream(content, false) });
                count++;
                total += content.Length;
            }
        }
        var left = new List<SkippedItem>();
        if (cut) left.Add(new SkippedItem(root.Host, Limit));
        if (unreadable) left.Add(new SkippedItem(root.Host, Unreadable));
        if (links) left.Add(new SkippedItem(root.Host, Links));
        return new FolderArchive(packed.ToArray(), count, left);
    }

    private static UnixFileMode ModeOf(string path) => OperatingSystem.IsWindows() ? UnixFileMode.UserRead | UnixFileMode.UserWrite : File.GetUnixFileMode(path);

    /// <summary>Whether a path of the host lies in an import root whose archive is in the set.</summary>
    public static bool Covers(IReadOnlyList<ImportRoot> roots, string? hostPath) =>
        ImportPaths.Clean(hostPath) is { } path && roots.Any(r => path == r.Host || path.StartsWith(r.Host + "/", StringComparison.Ordinal));
}
