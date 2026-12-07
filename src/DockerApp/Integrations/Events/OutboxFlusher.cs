using Base.Data;
using Npgsql;

namespace DockerApp.Events;

/// <summary>
/// Hands the waiting messages to the sender (slice 7, decision 75), oldest first, a few at a time, each in its order. With no sender connected (<see cref="NoSender"/>) nothing is handed over and the messages only wait (the old ones are dropped after 24 hours). A message the sender says
/// failed stays and is tried again at the next round; one it says is dropped is done. One round at a time.
/// </summary>
public sealed class OutboxFlusher(OutboxStore outbox, IMessageSender sender, NpgsqlDataSource db, TimeProvider time, ILogger<OutboxFlusher> log)
{
    private const int PerRound = 20;
    private readonly SemaphoreSlim _one = new(1, 1);

    public async Task FlushAsync(CancellationToken ct)
    {
        if (!await _one.WaitAsync(0, ct)) return;
        try
        {
            await using var tx = await SqlTx.BeginAsync(db, ct);
            await outbox.ExpireAsync(tx, time.GetUtcNow(), ct);
            if (sender.Connected)
            {
                foreach (var message in await outbox.WaitingAsync(tx, PerRound, ct))
                {
                    var outcome = await sender.SendAsync(message, ct);
                    if (outcome is SendOutcome.Sent or SendOutcome.Dropped) await outbox.SentAsync(tx, message.Id, time.GetUtcNow(), ct);
                    else await outbox.TriedAsync(tx, message.Id, ct);
                    if (outcome == SendOutcome.NotConnected) break;
                }
            }
            await tx.CommitAsync(ct);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or HttpRequestException)
        {
            log.LogWarning(e, "The messages could not be handed to JulOS");
        }
        finally { _one.Release(); }
    }
}
