using Base.Web.Backup;

namespace DockerApp.Backup;

/// <summary>A target as the table keeps it: a row with a kind (<c>folder</c> or <c>sftp</c>) and a source (<c>own</c>, or <c>nas</c> for the row made from the NAS app's door; <see cref="LastCode"/> is the fixed code the last run ended it with). An sftp row has host, port, user and the pinned host key; its password is not in the table (sealed in <c>connection_keys</c>, see <see cref="BackupKeys.TargetPasswordAsync"/>).</summary>
public sealed record TargetRow(Guid Id, string Kind, string Name, string Path, bool Enabled, string? Host = null, int? Port = null, string? UserName = null, string? HostKey = null, string Source = "own", string? LastCode = null, string? SeenHostKey = null, long? LastFree = null, string KeyMode = "recovery", bool KeyThere = false)
{
    /// <summary>A key file lies beside the sets of this target (decision 210).</summary>
    public bool KeyBesideSets => KeyMode == "beside";

    /// <summary>The row was made from the NAS app's door (migration 023): the run wakes the NAS first (<see cref="NasTargets"/>).</summary>
    public bool IsNas => Source == "nas";
}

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

    /// <summary>The folder <c>key</c> beside the sets (decision 210), made (private) when <paramref name="create"/>; null when it is not there, or the target has no folders of its own.</summary>
    Task<IBackupTarget?> KeyFolderAsync(bool create, CancellationToken ct) => Task.FromResult<IBackupTarget?>(null);

    /// <summary>Removes the empty key folder.</summary>
    Task RemoveKeyFolderAsync(CancellationToken ct) => Task.CompletedTask;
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

    private string KeyPath => System.IO.Path.Combine(root, "key");

    public Task<IBackupTarget?> KeyFolderAsync(bool create, CancellationToken ct)
    {
        try
        {
            if (!Directory.Exists(KeyPath))
            {
                if (!create) return Task.FromResult<IBackupTarget?>(null);
                BackupRules.PrivateDirectory(KeyPath);
            }
            return Task.FromResult<IBackupTarget?>(new FolderTarget(KeyPath));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Fault(e); }
    }

    public Task RemoveKeyFolderAsync(CancellationToken ct)
    {
        try { if (Directory.Exists(KeyPath) && !Directory.EnumerateFileSystemEntries(KeyPath).Any()) Directory.Delete(KeyPath, false); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Fault(e); }
        return Task.CompletedTask;
    }

    public Task<long?> FreeBytesAsync(CancellationToken ct)
    {
        try { return Task.FromResult<long?>(new DriveInfo(root).AvailableFreeSpace); }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return Task.FromResult<long?>(null); }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>Makes the target of a row (one place for the kinds). An sftp row needs the unsealed password (the caller unseals it; null when it cannot be: the sign-in then fails as <c>sftp_auth</c>).</summary>
public static class MachineTargets
{
    public static IMachineTarget Open(TargetRow row, string? password = null) => row.Kind switch
    {
        "folder" => new FolderMachineTarget(row.Name, row.Path),
        "sftp" when row.Host is { } h && row.Port is { } p && row.UserName is { } u && row.HostKey is { } k => password is null
            ? throw new BackupTargetException("sftp_auth", "The sign-in to the backup server was refused.") : new SftpMachineTarget(row.Name, h, p, u, k, row.Path, password),
        "sftp" => throw new BackupTargetException("io", "The target is not complete."),
        _ => throw new BackupTargetException("kind", "That kind of target is not known."),
    };
}
