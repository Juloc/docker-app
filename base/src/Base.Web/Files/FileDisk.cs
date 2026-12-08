using System.Security.Cryptography;

namespace Base.Web.Files;

/// <summary>
/// Where the bytes of the files are (FILE-01): <c>BASE_DATA/files/&lt;2 hex&gt;/&lt;2 hex&gt;/&lt;id&gt;</c>. The name on disk is made from the file's random id ALONE: the name a person gave, the owner key and every other text of a request never reach a path, so there is nothing to traverse.
/// An upload is written to <c>files/tmp/&lt;random&gt;</c> first and moved into place when it is complete and counted; what is left in <c>tmp</c> is removed by the sweep. One instance per app (the data folder is the app's <c>data</c> volume, OPS-01).
/// </summary>
public sealed class FileDisk(string dataFolder)
{
    private readonly string _root = Path.GetFullPath(Path.Combine(dataFolder, "files"));

    public string Root => _root;
    public string TempFolder => Path.Combine(_root, "tmp");

    /// <summary>The final place of a file: two levels of two hex digits of the id, so one folder never holds more than a few thousand files.</summary>
    public string PathOf(Guid id)
    {
        var n = id.ToString("N");
        return Path.Combine(_root, n[..2], n[2..4], n);
    }

    /// <summary>A new, empty temporary file for an upload; created exclusively, readable and writable by the app only.</summary>
    public FileStream NewTemp(out string path)
    {
        Directory.CreateDirectory(TempFolder);
        path = Path.Combine(TempFolder, Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant());
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, Options = FileOptions.Asynchronous, BufferSize = 1 };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;       // the app's user only
        return new FileStream(path, options);
    }

    /// <summary>Moves a finished temporary file to the place of <paramref name="id"/>. It never overwrites: a second file with the same id is a fault.</summary>
    public void Place(string temp, Guid id)
    {
        var to = PathOf(id);
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Move(temp, to, overwrite: false);
    }

    /// <summary>
    /// Where the thumbnail of a picture is (FILE-06): the file's own place and the ending <c>.thumb</c>. It is no id-named file, so the sweep of <see cref="Stored"/> never takes it for a stray; it goes with its file (<see cref="Delete"/>).
    /// </summary>
    public string ThumbPathOf(Guid id) => PathOf(id) + ".thumb";

    /// <summary>Opens the thumbnail of a file; null when it has none.</summary>
    public FileStream? OpenThumb(Guid id)
    {
        try { return new FileStream(ThumbPathOf(id), new FileStreamOptions { Mode = FileMode.Open, Access = FileAccess.Read, Share = FileShare.Read, Options = FileOptions.Asynchronous | FileOptions.SequentialScan, BufferSize = 4096 }); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    /// <summary>Opens a file of the store for reading; null when its bytes are not there (the caller logs it and answers 404).</summary>
    public FileStream? Open(Guid id)
    {
        try { return new FileStream(PathOf(id), new FileStreamOptions { Mode = FileMode.Open, Access = FileAccess.Read, Share = FileShare.Read, Options = FileOptions.Asynchronous | FileOptions.SequentialScan, BufferSize = 4096 }); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    /// <summary>Removes the bytes of a file; true when something was removed. A missing file is no fault.</summary>
    public bool Delete(Guid id)
    {
        File.Delete(ThumbPathOf(id));       // the thumbnail goes first and with it, whether or not the bytes are still there (File.Delete of a missing file is no fault)
        var path = PathOf(id);
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }

    public static void DeleteTemp(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* the sweep removes what is left */ }
    }

    /// <summary>Every file under the store (not <c>tmp</c>) that was last written before <paramref name="olderThan"/>, with the id its name makes; a name that is no id is skipped (it is not ours).</summary>
    public IEnumerable<(Guid Id, string Path)> Stored(DateTime olderThan)
    {
        if (!Directory.Exists(_root)) yield break;
        foreach (var path in Directory.EnumerateFiles(_root, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
        {
            if (path.StartsWith(TempFolder + Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;
            if (!Guid.TryParseExact(Path.GetFileName(path), "N", out var id) || PathOf(id) != path) continue;
            if (File.GetLastWriteTimeUtc(path) < olderThan) yield return (id, path);
        }
    }

    /// <summary>The temporary files an upload left (a crash, a cut connection) that are older than <paramref name="olderThan"/>.</summary>
    public IEnumerable<string> LeftTemps(DateTime olderThan) =>
        Directory.Exists(TempFolder) ? Directory.EnumerateFiles(TempFolder).Where(p => File.GetLastWriteTimeUtc(p) < olderThan) : [];
}
