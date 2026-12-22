using Base.Data;
using Base.Web;
using Npgsql;

namespace DockerApp.Events;

/// <summary>
/// The two messages that are not an event of Docker (decision 207): an update that ended bad and a disk that is nearly full. Each has its own switch at /settings/events; the settings are read at the moment of the message.
/// A message that cannot be queued is logged and never disturbs the work that told it.
/// </summary>
public sealed class Notices(HubMessages messages, EventMessages texts, Base.Web.Settings.SettingsStore settings, NpgsqlDataSource db, ILogger<Notices> log)
{
    private readonly SemaphoreSlim _disk = new(1, 1);

    /// <summary>An update of <paramref name="stack"/> was taken back (<paramref name="oldRuns"/>) or left the stack not in order.</summary>
    public async Task UpdateFailedAsync(string stack, bool oldRuns)
    {
        try
        {
            if (!EventRules.Read(await settings.GetInstanceAsync(CancellationToken.None)).PushUpdate) return;
            await QueueAsync(texts.UpdateFailed(stack, oldRuns), CancellationToken.None);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException) { log.LogError(e, "The message of a failed update could not be queued"); }
    }

    /// <summary>A look at the disk (the watcher of the load makes one at every round). The note "told" is kept with the installation's settings, so a restart of the app does not send it again.</summary>
    public async Task DiskAsync(long total, long free, CancellationToken ct)
    {
        await _disk.WaitAsync(ct);
        try
        {
            var stored = await settings.GetInstanceAsync(ct);
            var told = stored.TryGetValue(EventRules.DiskToldKey, out var json) && json.Trim() == "true";
            var (tell, after) = EventRules.Disk(total, free, told);
            if (tell)
            {
                // switched off: nothing is noted, so switching it on while the disk is still full tells then
                if (!EventRules.Read(stored).PushDisk) return;
                await QueueAsync(texts.DiskLow(total, free), ct);
            }
            if (after != told) await settings.SetInstanceAsync(EventRules.DiskToldKey, after ? "true" : "false", ct);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException) { log.LogWarning(e, "The disk could not be judged"); }
        finally { _disk.Release(); }
    }

    private async Task QueueAsync(HubMessage message, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(db, ct);
        await messages.QueueAsync(tx, message, ct);
        await tx.CommitAsync(ct);
    }
}
