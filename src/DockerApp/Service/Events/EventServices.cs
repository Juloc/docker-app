using Base.Core;
using Base.Service;
using DockerApp.Events;

namespace DockerApp.Events;

// Slice 7 (decision 75): what a person does with the events of Docker. Marking one as seen is the owner's act in the browser; what waits for JulOS is read for the settings page.

/// <summary>Marks one open event as seen: it leaves "needs a look" (and comes back when the same thing happens again after the repeat window). A tool too (decision 202, the owner's answer of 22 Dec: the AI may do what a person does); it deletes nothing, and the event comes back when the same thing happens again.</summary>
[Tool]
public sealed class MarkEventSeen(EventStore store, TimeProvider time) : Service<EventId, EventId>
{
    public override ServiceInfo Info => new(Op.Write, "docker.write") { GoesOut = false };

    protected override Error? Validate(EventId input) => input.Id > 0 ? null : Error.NotFound();

    protected override async ValueTask<Result<EventId>> Run(Call<EventId> c)
    {
        return await store.MarkSeenAsync(c.Tx, c.In.Id, c.Caller.Name, time.GetUtcNow(), c.Ct) ? c.In : Error.NotFound();
    }
}
