using Base.Data;
using Base.Web;
using DockerApp.Docker;
using DockerApp.Machine;
using Npgsql;

namespace DockerApp.Events;

/// <summary>
/// What happens to one event of the engine (slice 7, decision 75): the classifier says what it means, a found event becomes a line of the history (the same container and kind inside the repeat window only counts) and, when it opened a new line and its kind
/// pushes, a message in the outbox; the live pages are told. Events are handled one at a time in the order they came (the classifier remembers kills and endings), and a fault of one event is logged and does not stop the next.
/// </summary>
public sealed class EventProcessor(EventStore store, OutboxStore outbox, OwnWork own, Base.Web.Settings.SettingsStore settings, NpgsqlDataSource db, OutboxFlusher flusher, LiveHub hub, TimeProvider time, ILogger<EventProcessor> log)
{
    private static readonly TimeSpan SettingsFresh = TimeSpan.FromSeconds(30);

    private readonly EventClassifier _classifier = new();
    private readonly SemaphoreSlim _one = new(1, 1);
    private EventSettings? _settings;
    private DateTimeOffset _read;

    /// <summary>The settings as they are now (read again when they are older than 30 seconds, so a change at the settings page takes effect within half a minute).</summary>
    private async Task<EventSettings> SettingsAsync(CancellationToken ct)
    {
        if (_settings is not null && time.GetUtcNow() - _read < SettingsFresh) return _settings;
        _settings = EventRules.Read(await settings.GetInstanceAsync(ct));
        _read = time.GetUtcNow();
        return _settings;
    }

    public async Task HandleAsync(EngineEvent e, CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            var current = await SettingsAsync(ct);
            var found = _classifier.Judge(e, e.Name is { } name && own.Covers(e.Project, name, e.At), current);
            if (found.Count == 0) return;
            var pushed = false;
            foreach (var one in found) pushed |= await RecordAsync(one, current, ct);
            LiveNames.MachineChanged(hub);
            if (pushed) await flusher.FlushAsync(ct);
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException)
        {
            log.LogError(ex, "An event of Docker could not be written to the history");
        }
        finally { _one.Release(); }
    }

    private async Task<bool> RecordAsync(FoundEvent found, EventSettings current, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(db, ct);
        var now = time.GetUtcNow();
        var line = await store.RecordAsync(tx, found, TimeSpan.FromMinutes(current.RepeatMinutes), now, ct);
        var push = line.IsNew && current.Pushes(found.Kind);
        if (push) await outbox.AddAsync(tx, found, line.Id, now, ct);
        await tx.CommitAsync(ct);
        return push;
    }
}
