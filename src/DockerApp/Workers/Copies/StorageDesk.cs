using Base.Data;
using Base.Web.Settings;
using DockerApp.Cleanup;
using DockerApp.Copies;
using DockerApp.Docker;
using DockerApp.Machine;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Copies;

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
    public Task<ActResult> RemoveContainerAsync(string name, Action<ActionProgress> progress, CancellationToken ct, Asker by = default) => docker.RemoveContainerAsync(name, progress, ct, by);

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
            var (failure, id) = await MakeCopyAsync(name, copyId, progress, ct);
            if (failure is not null) return failure;
            made = id;
        }
        progress(new("remove", name, "begin"));
        var gone = await docker.RemoveVolumeAsync(name, ct);
        if (!gone.Ok) { progress(new("remove", name, "failed")); return new(gone.Code, made); }
        progress(new("remove", name, "done"));
        machine.RecountStorage();
        return new("ok", made);
    }

    /// <summary>The copy of a volume, before a deletion or on its own: the room is checked, the helper writes the file, the row is made. A failure is the result to give back (nothing was changed); the success is the copy's id.</summary>
    private async Task<(StorageResult? Failure, Guid? Made)> MakeCopyAsync(string name, Guid copyId, Action<ActionProgress> progress, CancellationToken ct)
    {
        var space = copies.Space();
        if (!space.Configured) return (new("no_backup_dir"), null);
        if (!CopyRules.Fits(machine.Current.Storage?.Volumes.FirstOrDefault(v => v.Name == name)?.Size ?? -1, space.Free)) return (new("disk_full"), null);
        progress(new("copy", name, "begin"));
        var backup = await copies.BackupAsync(name, copyId, ct);
        if (!backup.Ok) { progress(new("copy", name, "failed")); return (new(backup.Code), null); }
        var now = time.GetUtcNow();
        var days = await KeepDaysAsync(ct);
        await InTxAsync(tx => store.InsertAsync(tx, new NewCopy(copyId, "volume", name, backup.Path!, backup.Size, backup.Sha256!, now, now.AddDays(days), backup.StackProject, backup.StackVolume), CancellationToken.None));
        progress(new("copy", name, "done"));
        return (null, copyId);
    }

    /// <summary>A copy of a volume that stays (slice 3b): nothing is removed. The volume must be there; it may be in use (the helper reads it read-only, so a running program is not disturbed, though a file in the middle of a write may be copied as it is).</summary>
    public async Task<StorageResult> CopyVolumeAsync(string name, Guid copyId, Action<ActionProgress> progress, CancellationToken ct)
    {
        var there = await docker.VolumeExistsAsync(name, ct);
        if (!there.Ok) return new(there.Code);
        if (!there.Value) return new("not_found");
        var (failure, made) = await MakeCopyAsync(name, copyId, progress, ct);
        return failure ?? new("ok", made);
    }

    private static string HexOf(string id) => id.StartsWith("sha256:", StringComparison.Ordinal) ? id : "sha256:" + id;

    /// <summary>Pulls the newest image of the first tag of an image the machine has (slice 3b): the tag comes from the last look at the machine, never from a person's text. An image with no tag cannot be pulled (<c>no_tag</c>).</summary>
    public async Task<StorageResult> PullImageAsync(string hexId, Action<ActionProgress> progress, CancellationToken ct)
    {
        if (machine.Current.Storage?.ImageList?.FirstOrDefault(i => i.Id == HexOf(hexId)) is not { } image) return new("not_found");
        var reference = image.Tags.FirstOrDefault(t => DockerAccess.SplitTag(t) is not null);
        if (reference is null) return new("no_tag");
        var reply = await docker.PullImageAsync(reference, CleanupPlan.ShortId(image.Id), progress, ct);
        if (reply.Ok) machine.RecountStorage();
        return new(reply.Ok ? "ok" : reply.Code);
    }

    /// <summary>Removes an image (slice 3b): refused while a container uses it (<c>in_use</c>). It needs no copy: it comes back by a pull.</summary>
    public async Task<StorageResult> RemoveImageAsync(string hexId, Action<ActionProgress> progress, CancellationToken ct)
    {
        if (machine.Current.Storage?.ImageList?.FirstOrDefault(i => i.Id == HexOf(hexId)) is not { } image) return new("not_found");
        var reply = await docker.RemoveImageAsync(image.Id, image.Tags, CleanupPlan.ShortId(image.Id), progress, ct);
        if (reply.Ok) machine.RecountStorage();
        return new(reply.Ok ? "ok" : reply.Code);
    }

    /// <summary>Makes a network (decision 87): the name is checked again, a name that is taken is <c>exists</c>.</summary>
    public async Task<StorageResult> CreateNetworkAsync(string name, bool isInternal, Action<ActionProgress> progress, CancellationToken ct)
    {
        progress(new("create", name, "begin"));
        var reply = await docker.CreateNetworkAsync(name, isInternal, ct);
        progress(new("create", name, reply.Ok ? "done" : "failed"));
        return new(reply.Ok ? "ok" : reply.Code);
    }

    /// <summary>Removes a network that nothing is on (decision 87): Docker's own, one with a container and one of a protected project are refused by the access layer.</summary>
    public async Task<StorageResult> RemoveNetworkAsync(string name, Action<ActionProgress> progress, CancellationToken ct)
    {
        progress(new("remove", name, "begin"));
        var reply = await docker.RemoveNetworkAsync(name, ct);
        progress(new("remove", name, reply.Ok ? "done" : "failed"));
        return new(reply.Ok ? "ok" : reply.Code);
    }

    /// <summary>Puts a copy back as a volume of the name it had (the undo of a deletion): the copy must be there and the name free.</summary>
    public async Task<StorageResult> RestoreAsync(Guid copyId, Action<ActionProgress> progress, CancellationToken ct)
    {
        CopyRow? row = null;
        await InTxAsync(async tx => row = await store.FindAsync(tx, copyId, CancellationToken.None));
        if (row is null) return new("not_found");
        if (!row.Usable(time.GetUtcNow())) return new("expired", copyId);
        if (row.Partial) return new("copy_partial", copyId);                    // it lacks a database's folder: not the whole volume (decision 207); the way back of its point puts it in beside that folder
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
