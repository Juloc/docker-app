using Base.Web.Backup;

namespace DockerApp.Backup;

/// <summary>
/// A person's choice of where a target's key lies (decision 210): kept on the row, and applied to the target at once when it can be reached (a folder while the request waits; a server or the NAS, which may have to wake, behind it). Every backup run applies
/// it again, so a target that could not be reached is brought up to date by the next one.
/// </summary>
public sealed class KeyDesk(BackupStore store, NasTargets nas, BackupKeys keys, IHostApplicationLifetime lifetime, ILogger<KeyDesk> log)
{
    private Task _running = Task.CompletedTask;

    /// <summary>The task of the apply that was started last (the tests wait for it).</summary>
    public Task Idle => _running;

    /// <summary>False when there is no such target.</summary>
    public async Task<bool> SetAsync(Guid id, bool beside, string? confirmedBy, CancellationToken ct)
    {
        if (!await store.SetKeyModeAsync(id, beside ? "beside" : "recovery", ct)) return false;
        if ((await store.TargetsAsync(false, ct)).FirstOrDefault(t => t.Id == id) is not { } row || !row.Enabled || !beside && !row.KeyThere) return true;
        _running = Task.Run(() => ApplyAsync(row, confirmedBy, lifetime.ApplicationStopping), CancellationToken.None);
        if (row.Kind == "folder") await _running;
        return true;
    }

    private async Task ApplyAsync(TargetRow row, string? confirmedBy, CancellationToken ct)
    {
        try
        {
            if (await keys.BackupKeyAsync(ct) is not { } key) return;
            await using var open = await nas.OpenReadAsync(row, ct, confirmedBy, use: NasUse.Setup);
            await store.SetKeyThereAsync(row.Id, await KeyBeside.ApplyAsync(open.Target, row.KeyBesideSets, key, ct), CancellationToken.None);
        }
        catch (BackupTargetException e) { log.LogWarning("The key file of a target could not be brought up to date; the next backup tries again: {Code}", e.Code); }
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException)) { log.LogWarning("The key file of a target could not be brought up to date: {Kind}", e.GetType().Name); }
    }
}
