using System.Text.RegularExpressions;

namespace Base.Web.Backup;

/// <summary>A file at a backup target: name, size, and when it was last written (UTC).</summary>
public sealed record BackupTargetFile(string Name, long Bytes, DateTimeOffset Time);

/// <summary>
/// A place a backup goes to (a folder, a share, later SFTP in the app that needs it): one connection for each run, then <c>DisposeAsync</c>. The root folder is never created. Every failure is a <see cref="BackupTargetException"/> with a message a person can read, without a credential.
/// </summary>
public interface IBackupTarget : IAsyncDisposable
{
    string Description { get; }

    /// <summary>Checks the folder is there and may be written.</summary>
    Task OpenAsync(CancellationToken ct);

    Task<IReadOnlyList<BackupTargetFile>> ListAsync(CancellationToken ct);

    /// <summary>A small file; null when it is not there.</summary>
    Task<byte[]?> ReadAsync(string name, CancellationToken ct);

    /// <summary>A file as a stream; null when it is not there. The caller closes it.</summary>
    Task<Stream?> OpenReadAsync(string name, CancellationToken ct);

    /// <summary>Atomic: written under <c>name.tmp</c>, then renamed. An existing file is replaced.</summary>
    Task PutAsync(string name, Stream content, CancellationToken ct);

    Task DeleteAsync(string name, CancellationToken ct);
}

/// <summary>
/// A folder of the file system (a second disk, a mounted share). Files are 0600; the root is never created or changed (it must be there and writable). It touches only names that pass its name rule
/// (default: letters, digits, dot, dash and underscore, starting with a letter or digit, no <c>.tmp</c> ending); a name outside the rule is refused and never listed, so a folder shared with other files stays safe.
/// </summary>
public sealed partial class FolderTarget(string root, Func<string, bool>? ownsName = null, TimeProvider? time = null) : IBackupTarget
{
    private readonly Func<string, bool> _owns = ownsName ?? (_ => true);

    public string Description => root;

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,199}\z")]
    private static partial Regex SafeName();

    /// <summary>The default rule on its own, for an app that adds a prefix check.</summary>
    public static bool IsSafeName(string name) => SafeName().IsMatch(name) && !name.Contains("..") && !name.EndsWith(".tmp", StringComparison.Ordinal);

    private string PathOf(string name)
    {
        if (!IsSafeName(name) || !_owns(name)) throw new BackupTargetException("name", "The name is not one of this backup's.");
        return Path.Combine(root, name);
    }

    /// <summary>A file system fault becomes a <see cref="BackupTargetException"/> whose message names no path.</summary>
    private static BackupTargetException Fault(Exception e) => e switch
    {
        DirectoryNotFoundException => new("folder_missing", "The backup folder is missing."),
        UnauthorizedAccessException => new("folder_not_writable", "The backup folder may not be used."),
        _ => new("io", "The backup folder could not be read or written."),
    };

    private static bool IsFault(Exception e) => e is IOException or UnauthorizedAccessException;   // DirectoryNotFoundException is an IOException

    public async Task OpenAsync(CancellationToken ct)
    {
        if (!Directory.Exists(root)) throw new BackupTargetException("folder_missing", "The backup folder is missing.");
        var probe = Path.Combine(root, ".probe-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await using (CreatePrivate(probe)) { }
        }
        catch (Exception e) when (IsFault(e)) { throw new BackupTargetException("folder_not_writable", "The backup folder may not be written."); }
        finally { try { File.Delete(probe); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    public Task<IReadOnlyList<BackupTargetFile>> ListAsync(CancellationToken ct)
    {
        try
        {
            var list = Directory.EnumerateFiles(root).Select(p => new FileInfo(p))
                .Where(f => IsSafeName(f.Name) && _owns(f.Name))
                .Select(f => new BackupTargetFile(f.Name, f.Length, new DateTimeOffset(f.LastWriteTimeUtc, TimeSpan.Zero))).ToList();
            return Task.FromResult<IReadOnlyList<BackupTargetFile>>(list);
        }
        catch (Exception e) when (IsFault(e)) { throw Fault(e); }
    }

    public async Task<byte[]?> ReadAsync(string name, CancellationToken ct)
    {
        var path = PathOf(name);
        try { return File.Exists(path) ? await File.ReadAllBytesAsync(path, ct) : null; }
        catch (Exception e) when (IsFault(e)) { throw Fault(e); }
    }

    public Task<Stream?> OpenReadAsync(string name, CancellationToken ct)
    {
        var path = PathOf(name);
        try { return Task.FromResult(File.Exists(path) ? (Stream?)new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true) : null); }
        catch (Exception e) when (IsFault(e)) { throw Fault(e); }
    }

    public async Task PutAsync(string name, Stream content, CancellationToken ct)
    {
        var final = PathOf(name);
        var tmp = final + ".tmp";
        try
        {
            if (File.Exists(tmp)) File.Delete(tmp);          // a stale one (or a planted link): CreatePrivate then creates a new file, never follows one
            await using (var fs = CreatePrivate(tmp))
            {
                await content.CopyToAsync(fs, ct);
                await fs.FlushAsync(ct);
                fs.Flush(true);
            }
            File.Move(tmp, final, overwrite: true);
        }
        catch (Exception e) when (IsFault(e)) { throw Fault(e); }
        finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    public Task DeleteAsync(string name, CancellationToken ct)
    {
        var path = PathOf(name);
        try { File.Delete(path); }
        catch (Exception e) when (IsFault(e)) { throw Fault(e); }
        return Task.CompletedTask;
    }

    /// <summary>
    /// Deletes this target's own leftovers: <c>name.tmp</c> files (name by the same rule as <see cref="PutAsync"/>) whose last write is older than <paramref name="olderThan"/>, so a Put still running is not hit.
    /// A link is never followed or deleted; any other file stays. Returns how many were deleted.
    /// </summary>
    public Task<int> CleanLeftoversAsync(TimeSpan olderThan, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(olderThan, TimeSpan.Zero);
        var deleted = 0;
        try
        {
            var limit = (time ?? TimeProvider.System).GetUtcNow().UtcDateTime - olderThan;
            foreach (var path in Directory.EnumerateFiles(root, "*.tmp"))
            {
                ct.ThrowIfCancellationRequested();
                var f = new FileInfo(path);
                if (!f.Name.EndsWith(".tmp", StringComparison.Ordinal)) continue;
                var name = f.Name[..^4];
                if (!IsSafeName(name) || !_owns(name)) continue;
                if (f.Attributes.HasFlag(FileAttributes.ReparsePoint) || f.LinkTarget is not null) continue;
                if (f.LastWriteTimeUtc >= limit) continue;
                f.Delete();
                deleted++;
            }
        }
        catch (Exception e) when (IsFault(e)) { throw Fault(e); }
        return Task.FromResult(deleted);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static FileStream CreatePrivate(string path)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, BufferSize = 81920, Options = FileOptions.Asynchronous };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return new FileStream(path, options);
    }
}
