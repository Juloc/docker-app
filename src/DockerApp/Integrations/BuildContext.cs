using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using DockerApp.Install;

namespace DockerApp.Images;

/// <summary>
/// The context of a build (decision 208): the Dockerfile alone, or one folder of a public GitHub repository, fetched as the branch's archive the way the app sources are (<see cref="SourceFetcher"/>: the same address checks, no token) and written as a tar,
/// without what the folder's <c>.dockerignore</c> names (<see cref="DockerIgnore"/>).
/// Refused: a path that leaves the folder (<c>context_path</c>), any symlink (<c>context_symlink</c>), more files or bytes than the limits (<c>context_too_many</c>, <c>context_too_large</c>).
/// </summary>
public sealed class BuildContext(SourceFetcher fetcher, BuildLimits limits)
{
    public const int MaxDownload = (int)SourceRules.MaxTotalBytes;

    public Task<(byte[]? Bytes, string? Error)> ArchiveAsync(string url, string branch, CancellationToken ct) => fetcher.GetAsync(SourceRules.ArchiveUrl(url, branch), MaxDownload, ct);

    /// <summary>The Dockerfile of a folder of a repository alone (the question before a build reads it; nothing else is fetched).</summary>
    public async Task<(string? Text, string? Error)> DockerfileAsync(string url, string branch, string folder, CancellationToken ct)
    {
        var path = string.Join('/', (branch + "/" + (folder.Length > 0 ? folder + "/" : "") + "Dockerfile").Split('/').Select(Uri.EscapeDataString));
        var (bytes, error) = await fetcher.GetAsync("https://raw.githubusercontent.com" + new Uri(url).AbsolutePath + "/" + path, BuildRules.MaxFetchedBytes, ct);
        if (bytes is null) return (null, error == "not_found" ? "no_dockerfile" : error);
        return Utf8(bytes) is { } text ? (text, null) : (null, "no_dockerfile");
    }

    private static string? Utf8(byte[] bytes)
    {
        try { return new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { return null; }
    }

    /// <summary>The file <c>Dockerfile</c> at the root of the folder in the archive.</summary>
    public static (string? Text, string? Error) ReadDockerfile(byte[] archive, string folder)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(archive), ZipArchiveMode.Read);
            var name = SourceFetcher.PrefixOf(zip, folder) + "Dockerfile";
            if (zip.Entries.FirstOrDefault(e => e.FullName == name) is not { } entry || IsLink(entry)) return (null, "no_dockerfile");
            var bytes = ReadUpTo(entry, BuildRules.MaxFetchedBytes);
            return bytes is null ? (null, "dockerfile_too_large") : Utf8(bytes) is { } text ? (text, null) : (null, "no_dockerfile");
        }
        catch (InvalidDataException) { return (null, "fetch_failed"); }
    }

    private static bool IsLink(ZipArchiveEntry e) => ((e.ExternalAttributes >> 16) & 0xF000) == 0xA000;

    private static byte[]? ReadUpTo(ZipArchiveEntry entry, long most)
    {
        using var stream = entry.Open();
        using var all = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int n;
        while ((n = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (all.Length + n > most) return null;
            all.Write(chunk, 0, n);
        }
        return all.ToArray();
    }

    /// <summary>Writes the tar: <paramref name="dockerfile"/> as <c>Dockerfile</c>, then, with an archive, every other file of the folder. Returns the code of a refusal, or null.</summary>
    public string? WriteTar(Stream target, string dockerfile, byte[]? archive = null, string folder = "")
    {
        using var tar = new TarWriter(target, TarEntryFormat.Pax, leaveOpen: true);
        void File(string path, byte[] bytes, bool execute)
        {
            var mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
            if (execute) mode |= UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, path) { DataStream = new MemoryStream(bytes), Mode = mode });
        }
        File("Dockerfile", Encoding.UTF8.GetBytes(dockerfile), false);
        if (archive is null) return null;
        try
        {
            using var zip = new ZipArchive(new MemoryStream(archive), ZipArchiveMode.Read);
            var prefix = SourceFetcher.PrefixOf(zip, folder);
            long total = 0;
            var count = 0;
            var ignore = DockerIgnore.None;
            if (zip.Entries.FirstOrDefault(e => e.FullName == prefix + ".dockerignore") is { } rules && !IsLink(rules))
            {
                if (ReadUpTo(rules, DockerIgnore.MaxBytes) is not { } read || Utf8(read) is not { } lines) return "context_dockerignore";
                ignore = new DockerIgnore(lines);
            }
            foreach (var entry in zip.Entries)
            {
                if (!entry.FullName.StartsWith(prefix, StringComparison.Ordinal)) continue;
                var path = entry.FullName[prefix.Length..];
                var directory = path.EndsWith('/');
                path = path.TrimEnd('/');
                if (path.Length == 0 || path == "Dockerfile") continue;
                if (path.Contains('\\') || path.Any(char.IsControl) || path.Split('/').Any(p => p is "" or "." or "..")) return "context_path";
                // the builder needs these two; it takes them out itself where the file says so
                if (path != ".dockerignore" && ignore.Excludes(path)) continue;
                if (IsLink(entry)) return "context_symlink";
                if (++count > limits.ContextFiles) return "context_too_many";
                if (directory)
                {
                    tar.WriteEntry(new PaxTarEntry(TarEntryType.Directory, path) { Mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute });
                    continue;
                }
                if (ReadUpTo(entry, limits.ContextBytes - total) is not { } bytes) return "context_too_large";
                total += bytes.Length;
                File(path, bytes, ((entry.ExternalAttributes >> 16) & 0x49) != 0);
            }
            return null;
        }
        catch (InvalidDataException) { return "fetch_failed"; }
    }
}
