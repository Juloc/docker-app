using DockerApp.Copies;

namespace DockerApp.Backup;

/// <summary>
/// The private temp folder of the machine backup (<c>&lt;backup folder&gt;/.machine-tmp</c>), where the test restore (and, before decision 188 addendum 8, the run) keeps plain content for a moment. The run no longer writes there. A kill or a crash can leave a folder there, so <see cref="Sweep"/> removes everything in it
/// except the folders of work that is really going in THIS process (<see cref="Begin"/>): at the start of the app, at the start of every run and of every test restore.
/// </summary>
public sealed class BackupTemp(VolumeCopies copies, ILogger<BackupTemp> log)
{
    private readonly HashSet<string> _active = new(StringComparer.Ordinal);

    public string? Root => copies.Dir is { } dir ? Path.Combine(dir, BackupDesk.TempFolder) : null;

    private sealed class Lease(BackupTemp owner, string name) : IDisposable
    {
        public void Dispose() { lock (owner._active) owner._active.Remove(name); }
    }

    /// <summary>Says that the folder of this name is in use here; it is not swept until the lease is disposed. Call it BEFORE the folder is made.</summary>
    public IDisposable Begin(string name)
    {
        lock (_active) _active.Add(name);
        return new Lease(this, name);
    }

    /// <summary>Removes every entry of the temp folder that no work of this process holds. A fault is logged, never thrown.</summary>
    public int Sweep()
    {
        var removed = 0;
        if (Root is not { } root || !Directory.Exists(root)) return 0;
        string[] keep;
        lock (_active) keep = [.. _active];
        try
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(root))
            {
                var name = Path.GetFileName(entry);
                if (keep.Contains(name, StringComparer.Ordinal)) continue;
                try
                {
                    if (Directory.Exists(entry)) Directory.Delete(entry, true); else File.Delete(entry);
                    removed++;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.LogWarning("A leftover of the backup temp folder could not be removed: {Kind}", e.GetType().Name); }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.LogWarning("The backup temp folder could not be looked at: {Kind}", e.GetType().Name); }
        if (removed > 0) log.LogWarning("{Count} leftover(s) of an earlier backup were removed from the temp folder", removed);
        return removed;
    }
}
