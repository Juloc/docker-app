using System.Buffers;
using Base.Ui;
using Base.Web;
using DockerApp.Machine;

namespace DockerApp;

/// <summary>
/// Sends the values of the live cells of the containers and stacks lists (base decision 446): every few seconds, for each language somebody listens in, it writes the cells of the last looks at the machine and the load with the SAME functions the
/// tables use (<see cref="ContainersTable.Cell"/>, <see cref="StacksTable.Cell"/>) and publishes only those that differ from what was sent before (<c>LiveHub.PublishCell</c>). When a person has come (more listeners than at the last look) everything
/// is sent again, so a page that was written a moment before its stream opened catches up. The event <c>rows</c> carries the number of containers: the page says "list changed" when it differs from its own (<see cref="LiveRows"/>).
/// A listener keeps the load alive (<see cref="LoadSnapshot.Touch"/>): the page no longer asks for it again.
/// </summary>
public sealed class CellWatcher(MachineSnapshot machine, LoadSnapshot load, TextCatalog texts, LiveHub hub, TimeProvider time, ILogger<CellWatcher> log) : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(3);

    private readonly Dictionary<string, Dictionary<string, LiveText>> _sent = [];
    private readonly Dictionary<string, int> _listeners = [];

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(Every);
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
            {
                try { await TickAsync(stop); }
                catch (Exception e) { log.LogWarning(e, "Sending the live cells failed"); }
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>One look; public so a test can drive it without waiting.</summary>
    public async Task TickAsync(CancellationToken ct)
    {
        foreach (var list in new[] { "containers", "stacks" })
            foreach (var language in LiveNames.Languages)
            {
                var topic = LiveNames.CellsTopic(list, language);
                var listening = hub.Subscribers(topic);
                var before = _listeners.GetValueOrDefault(topic);
                _listeners[topic] = listening;
                if (listening == 0) { _sent.Remove(topic); continue; }
                load.Touch();
                var view = machine.Current;
                if (view.At is null) continue;
                var everything = listening > before || !_sent.ContainsKey(topic);
                if (everything) _sent[topic] = [];
                await PublishAsync(list, language, topic, view, load.Current, _sent[topic], everything, ct);
            }
    }

    /// <summary>
    /// The cells that differ from the last ones sent. A listener keeps at most 64 events and drops the oldest (<see cref="LiveHub"/>), so a burst (everything, for a person who has just come) goes in pieces of 40 with a pause between.
    /// </summary>
    private async Task PublishAsync(string list, string language, string topic, MachineView view, LoadView now, Dictionary<string, LiveText> sent, bool everything, CancellationToken ct)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var h = new Html(buffer, texts.For(language), format: FormatContext.Utc(time.GetUtcNow()));
        var changed = new List<(string Row, string Col, LiveText Value)>();
        void Note(string row, string col, LiveText value)
        {
            var key = row + "|" + col;
            if (sent.TryGetValue(key, out var was) && was == value) return;
            sent[key] = value;
            changed.Add((row, col, value));
        }

        var none = new HashSet<string>();
        if (list == "containers")
        {
            foreach (var line in ListBuild.Containers(view, now, none, null, null).Lines)
                foreach (var col in ContainersTable.LiveKeys) Note(ContainersTable.LiveId(line), col, ContainersTable.Cell(ref h, col, line, now.Host));
        }
        else
        {
            foreach (var stack in OverviewBuild.Lines(view, now, [], none))
                foreach (var entry in (StackEntry[])[new(stack), .. (stack.Kids ?? []).Select(k => new StackEntry(stack, k))])
                    foreach (var col in StacksTable.LiveKeys) Note(StacksTable.LiveId(entry), col, StacksTable.Cell(ref h, col, entry));
        }
        var total = view.Stacks.Sum(s => s.Containers.Count);
        if (everything || _rows.GetValueOrDefault(topic) != total) { _rows[topic] = total; hub.Publish(topic, "rows", total.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        for (var i = 0; i < changed.Count; i++)
        {
            if (i > 0 && i % 40 == 0) await Task.Delay(50, ct);
            hub.PublishCell(topic, changed[i].Row, changed[i].Col, changed[i].Value.Text, changed[i].Value.State, changed[i].Value.State is null ? null : changed[i].Value.Icon);
        }
    }

    private readonly Dictionary<string, int> _rows = [];
}
