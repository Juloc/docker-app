using Base.Data;
using Base.Web.Settings;
using DockerApp.Copies;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp;

/// <summary>What a storage job ended with: <c>ok</c> or a fixed code, and the id of the copy it made or used.</summary>
public sealed record StorageResult(string Code, Guid? CopyId = null)
{
    public bool Ok => Code == "ok";
}

/// <summary>
/// The work of slice 3a that removes things (decision 69): remove a stopped container, delete a volume with its copy first, put a copy back, and remove the copies whose time is over. The rules: a volume that a container uses, or that belongs to
/// the core or to the app itself, is not deleted (<c>in_use</c>, <c>protected</c>); the copy is made BEFORE anything is removed and only a person may do without it (the caller of a job decides that, never a tool); a copy that does not fit in the
/// backup folder is refused (<c>disk_full</c>); a deletion that fails after its copy keeps the copy. Every step is told to the job (<see cref="ActionProgress"/>). One short transaction per change of the tables, never one around the work (SVC-01).
/// </summary>
public sealed class StorageDesk(DockerAccess docker, VolumeCopies copies, CopyStore store, HistoryLog history, MachineSnapshot machine, NpgsqlDataSource db, SettingsStore settings, TimeProvider time, ILogger<StorageDesk> log)
{
    public Task<ActResult> RemoveContainerAsync(string name, Action<ActionProgress> progress, CancellationToken ct) => docker.RemoveContainerAsync(name, progress, ct);

    public async Task<int> KeepDaysAsync(CancellationToken ct) => CopyRules.KeepDays(await settings.GetInstanceAsync(ct));

    private async Task InTxAsync(Func<SqlTx, ValueTask> work)
    {
        await using var tx = await SqlTx.BeginAsync(db, CancellationToken.None);
        await work(tx);
        await tx.CommitAsync(CancellationToken.None);
    }

    /// <summary>
    /// Deletes a volume. With <paramref name="copy"/> a copy is made first (its id is <paramref name="copyId"/>, the id a tool was told); without, nothing is kept. The checks come before any change: the volume is there, nothing uses it, it is not
    /// protected, the backup folder is set and has the room.
    /// </summary>
    public async Task<StorageResult> DeleteVolumeAsync(string name, bool copy, Guid copyId, Action<ActionProgress> progress, CancellationToken ct)
    {
        var use = await docker.VolumeUseAsync(name, ct);
        if (!use.Ok) return new(use.Code);
        if (use.Value!.Shielded) return new("protected");
        if (use.Value.Users.Count > 0) return new("in_use");
        Guid? made = null;
        if (copy)
        {
            var space = copies.Space();
            if (!space.Configured) return new("no_backup_dir");
            if (!CopyRules.Fits(machine.Current.Storage?.Volumes.FirstOrDefault(v => v.Name == name)?.Size ?? -1, space.Free)) return new("disk_full");
            progress(new("copy", name, "begin"));
            var backup = await copies.BackupAsync(name, copyId, ct);
            if (!backup.Ok) { progress(new("copy", name, "failed")); return new(backup.Code); }
            var now = time.GetUtcNow();
            var days = await KeepDaysAsync(ct);
            await InTxAsync(tx => store.InsertAsync(tx, new NewCopy(copyId, "volume", name, backup.Path!, backup.Size, backup.Sha256!, now, now.AddDays(days)), CancellationToken.None));
            made = copyId;
            progress(new("copy", name, "done"));
        }
        progress(new("remove", name, "begin"));
        var gone = await docker.RemoveVolumeAsync(name, ct);
        if (!gone.Ok) { progress(new("remove", name, "failed")); return new(gone.Code, made); }
        progress(new("remove", name, "done"));
        machine.RecountStorage();
        return new("ok", made);
    }

    /// <summary>Puts a copy back as a volume of the name it had (the undo of a deletion): the copy must be there and the name free.</summary>
    public async Task<StorageResult> RestoreAsync(Guid copyId, Action<ActionProgress> progress, CancellationToken ct)
    {
        CopyRow? row = null;
        await InTxAsync(async tx => row = await store.FindAsync(tx, copyId, CancellationToken.None));
        if (row is null) return new("not_found");
        if (!row.Usable) return new("expired", copyId);
        progress(new("restore", row.Target, "begin"));
        var code = await copies.RestoreAsync(row, ct);
        if (code != "ok") { progress(new("restore", row.Target, "failed")); return new(code, copyId); }
        await InTxAsync(tx => history.UndoDoneAsync(tx, copyId, CancellationToken.None));
        progress(new("restore", row.Target, "done"));
        machine.RecountStorage();
        return new("ok", copyId);
    }

    /// <summary>Removes the files of the copies whose time is over and marks their lines: what they could undo can no longer be undone. Returns how many were removed.</summary>
    public async Task<int> RemoveExpiredAsync(CancellationToken ct)
    {
        var removed = 0;
        try
        {
            await using var tx = await SqlTx.BeginAsync(db, ct);
            var now = time.GetUtcNow();
            foreach (var row in await store.ExpiredAsync(tx, now, ct))
            {
                if (!copies.Remove(row.Path)) continue;
                await store.MarkRemovedAsync(tx, row.Id, now, ct);
                await history.UndoExpiredAsync(tx, row.Id, ct);
                removed++;
            }
            await tx.CommitAsync(ct);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException)
        {
            log.LogError(e, "The copies whose time is over could not be removed");
        }
        return removed;
    }
}
