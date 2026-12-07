using Base.Core;
using Base.Service;
using DockerApp.Events;

namespace DockerApp.Events;

// Slice 7 (decision 75): what a person does with the events of Docker. Marking one as seen is the owner's act in the browser; what waits for JulOS is read for the settings page.

/// <summary>Marks one open event as seen: it leaves "needs a look" (and comes back when the same thing happens again after the repeat window). Only a person in the browser: an AI does not clear what Docker told the owner.</summary>
[NoTool("what Docker told the owner is cleared by the owner in the browser")]
public sealed class MarkEventSeen(EventStore store, TimeProvider time) : Service<EventId, EventId>
{
    public override ServiceInfo Info => new(Op.Write, "docker.write");

    protected override Error? Validate(EventId input) => input.Id > 0 ? null : Error.NotFound();

    protected override async ValueTask<Result<EventId>> Run(Call<EventId> c)
    {
        if (c.Caller.Via != Via.Browser) return Error.Forbidden("person_only", "Only a person can mark an event as seen.");
        return await store.MarkSeenAsync(c.Tx, c.In.Id, c.Caller.Name, time.GetUtcNow(), c.Ct) ? c.In : Error.NotFound();
    }
}

/// <summary>The messages that wait for JulOS and whether a sender is connected, for the settings page of the events.</summary>
[NoTool("it only feeds the settings page")]
public sealed class ReadOutbox(OutboxStore outbox, IMessageSender sender) : Service<None, OutboxState>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override async ValueTask<Result<OutboxState>> Run(Call<None> c)
    {
        var (waiting, oldest) = await outbox.StateAsync(c.Sql, c.Ct);
        return new OutboxState(waiting, oldest, sender.Connected);
    }
}
