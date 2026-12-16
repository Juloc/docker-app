using Base.Web.Backup;

namespace DockerApp.Backup;

/// <summary>A target as the table keeps it: a row with a kind (only <c>folder</c> in this slice; the SFTP kinds are the next one).</summary>
public sealed record TargetRow(Guid Id, string Kind, string Name, string Path, bool Enabled);

/// <summary>
/// A place a set of the machine backup goes to (decision 188): the sets are folders on it. The files of one set are reached through the base's <see cref="IBackupTarget"/> (put, read, list, delete), so a kind that is not a folder (SFTP) only has to say how to open a set.
/// One connection for each run, then <c>DisposeAsync</c>. A fault is a <see cref="BackupTargetException"/> with a fixed code.
/// </summary>
public interface IMachineTarget : IAsyncDisposable
{
    string Name { get; }

    /// <summary>Checks the target is there and may be written.</summary>
    Task OpenAsync(CancellationToken ct);

    /// <summary>The names of the sets on it (folders that are named as a set).</summary>
    Task<IReadOnlyList<string>> ListSetsAsync(CancellationToken ct);

    /// <summary>The files of one set; <paramref name="create"/> makes the set's folder (private) first.</summary>
    Task<IBackupTarget> SetAsync(string set, bool create, CancellationToken ct);

    /// <summary>Removes a set with all its files.</summary>
    Task DeleteSetAsync(string set, CancellationToken ct);

    /// <summary>The free room of the place the target is on, or null when it cannot be said.</summary>
    Task<long?> FreeBytesAsync(CancellationToken ct);
}

/// <summary>A folder of the file system (a second disk, a mounted share); each set is a folder below it. The root must exist and be writable; it is never made here.</summary>
public sealed class FolderMachineTarget(string name, string root) : IMachineTarget
{
    public string Name => name;

    public Task OpenAsync(CancellationToken ct) => new FolderTarget(root).OpenAsync(ct);

    private static BackupTargetException Fault(Exception e) => e is UnauthorizedAccessException
        ? new("folder_not_writable", "The backup folder may not be used.") : new("io", "The backup folder could not be read or written.");

    public Task<IReadOnlyList<string>> ListSetsAsync(CancellationToken ct)
    {
        try { return Task.FromResult<IReadOnlyList<string>>([.. Directory.EnumerateDirectories(root).Select(System.IO.Path.GetFileName).OfType<string>().Where(n => BackupRules.ParseSet(n) is not null).Order(StringComparer.Ordinal)]); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Fault(e); }
    }

    private string SetPath(string set) => BackupRules.ParseSet(set) is not null ? System.IO.Path.Combine(root, set) : throw new BackupTargetException("name", "That is not the name of a set.");

    public Task<IBackupTarget> SetAsync(string set, bool create, CancellationToken ct)
    {
        var path = SetPath(set);
        try
        {
            if (create && !Directory.Exists(path))
                BackupRules.PrivateDirectory(path);
            return Task.FromResult<IBackupTarget>(new FolderTarget(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Fault(e); }
    }

    public async Task DeleteSetAsync(string set, CancellationToken ct)
    {
        var path = SetPath(set);
        if (!Directory.Exists(path)) return;
        var files = new FolderTarget(path);
        foreach (var f in await files.ListAsync(ct)) await files.DeleteAsync(f.Name, ct);
        try { Directory.Delete(path, false); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Fault(e); }
    }

    public Task<long?> FreeBytesAsync(CancellationToken ct)
    {
        try { return Task.FromResult<long?>(new DriveInfo(root).AvailableFreeSpace); }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return Task.FromResult<long?>(null); }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>Makes the target of a row (one place for the kinds; the next slice adds SFTP here).</summary>
public static class MachineTargets
{
    public static IMachineTarget Open(TargetRow row) => row.Kind switch
    {
        "folder" => new FolderMachineTarget(row.Name, row.Path),
        _ => throw new BackupTargetException("kind", "That kind of target is not known."),
    };
}
