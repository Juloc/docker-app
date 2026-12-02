using System.Runtime.CompilerServices;
using Base.Core;

namespace Base.Service;

/// <summary>
/// What a streaming service returns (<c>[ServiceEndpoint(..., Stream = true)]</c>): its items, one after another, as they are made. The host writes each as one server-sent event (<c>data:</c> with the item as JSON) and flushes it, ends with
/// <c>event: done</c>, and answers a failure midway with <c>event: error</c>. Everything that can still be refused is refused BEFORE the stream: the service's own <c>Run</c> returns an error result (the status and the door's shape, as for any
/// call) until it has answered with the stream, and only an enumeration that fails afterwards is an event. The service must be <see cref="Op.Execute"/> and holds no connection of the framework while it streams.
/// </summary>
public interface IEventStream
{
    /// <summary>The items, boxed; the enumeration stops when the token is cancelled (the client left).</summary>
    IAsyncEnumerable<object?> Boxed(CancellationToken ct);

    /// <summary>The JSON of one item (as the host writes every answer, camel case, no null written).</summary>
    string Data(object? item, System.Text.Json.JsonSerializerOptions json);

    /// <summary>The data text of an event for the failure <paramref name="error"/>; null: the shape of the base (<c>{"error":code,"message":...}</c>).</summary>
    Func<Error, string>? ErrorData { get; }

    /// <summary>Whether <c>event: done</c> (with the number of items) ends the stream; false for a contract that has its own last event.</summary>
    bool SendDone { get; }
}

/// <summary>The items of a stream (see <see cref="IEventStream"/>).</summary>
public sealed class EventStream<T>(IAsyncEnumerable<T> items) : IEventStream
{
    /// <summary>The data of an <c>event: error</c> in the app's own shape (a gateway's contract); null: base's shape.</summary>
    public Func<Error, string>? ErrorData { get; init; }

    /// <summary>False: no <c>event: done</c> is written (the items carry the contract's own end, as <see cref="SseEvent"/>).</summary>
    public bool SendDone { get; init; } = true;

    public IAsyncEnumerable<T> Items { get; } = items;

    string IEventStream.Data(object? item, System.Text.Json.JsonSerializerOptions json) => System.Text.Json.JsonSerializer.Serialize((T)item!, json);

    async IAsyncEnumerable<object?> IEventStream.Boxed([EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var item in Items.WithCancellation(ct)) yield return item;
    }
}

/// <summary>
/// An item that is already an event: its name (null: an event without a name, which a browser's <c>onmessage</c> takes) and its data text as it is written, one <c>data:</c> line per line. A stream of <see cref="SseEvent"/> lets an app write
/// the events of its own contract; any other item type is written as JSON in an event without a name.
/// </summary>
public readonly record struct SseEvent(string? Name, string Data);

/// <summary>
/// Thrown by an enumeration that fails midway with a failure the client may be told: its code and message go out as <c>event: error</c>. Any other exception ends the stream with the code <c>stream.failed</c> and a fixed message, and is
/// logged; its text never reaches the client.
/// </summary>
public sealed class EventStreamException(Error error) : Exception(error.Message)
{
    public Error Error { get; } = error;
}
