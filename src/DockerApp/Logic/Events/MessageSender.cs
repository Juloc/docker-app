namespace DockerApp.Events;

/// <summary>What a sender says of one message: sent, or why not (<c>not_connected</c> and <c>failed</c> leave it waiting; <c>dropped</c> is the other side's word that it will never take it).</summary>
public enum SendOutcome { Sent, NotConnected, Failed, Dropped }

/// <summary>
/// THE SEAM to JulOS (slice 7, decision 75). JulOS has a door for messages of apps (<c>POST /api/apps/notify</c>, app key with the scope <c>notify</c>; JulOS docs/SCOPE-HUB.md part d) but the base has no client for it yet (the "hub client with the
/// notify outbox", H5), and an app must not write a contract client of its own (CONTRACT-03). So the docker app queues its messages in its outbox and hands them to the one implementation of this interface. Today that is <see cref="NoSender"/>; when the
/// base brings its client, the one class that implements this interface through it replaces <see cref="NoSender"/> in <c>AddDockerApp</c>, and nothing else changes. The sender composes the text of its language from the codes of <paramref name="message"/> (title up to 60,
/// text up to 200 characters, the path <see cref="OutboxMessage.Link"/> relative) and uses a dedupe key from the message's id.
/// </summary>
public interface IMessageSender
{
    /// <summary>Whether messages can leave at all (false: they only wait, and the settings page says so).</summary>
    bool Connected { get; }

    Task<SendOutcome> SendAsync(OutboxMessage message, CancellationToken ct);
}

/// <summary>The sender until the base has a client for JulOS: nothing leaves, every message waits in the outbox (at most 100, at most 24 hours).</summary>
public sealed class NoSender : IMessageSender
{
    public bool Connected => false;

    public Task<SendOutcome> SendAsync(OutboxMessage message, CancellationToken ct) => Task.FromResult(SendOutcome.NotConnected);
}
