namespace Base.Ui;

/// <summary>
/// A piece of a page that is asked for again when the live stream names it ("the tiles changed"). <paramref name="inner"/> is the piece as it is at load, written by the page, so without script the page is that state; with script the element
/// follows <paramref name="stream"/> (the same address as a <see cref="LiveFeed"/> of the page: ONE connection per address, so a page with both uses one of a person's streams), and when an event <c>region</c> arrives whose data is
/// <paramref name="name"/> it asks <paramref name="address"/> (a <see cref="Part"/>, or any page of this server that answers the fragment) through the one fragment function, writes only what the server changed since its last answer (nodes, ticks, typed values and focus stay; new and changed rows glow; it waits while the person types or has a menu open) and never empties
/// itself while it waits, so nothing moves. The server tells a region with <c>LiveHub.PublishRegion(topic, name)</c> (Base.Web).
/// </summary>
/// <param name="name">The name of the region: 1 to 40 characters of a-z, 0-9, dot, dash, underscore.</param>
/// <param name="address">The path of the part that answers the region's markup (the same markup <paramref name="inner"/> is).</param>
/// <param name="stream">The address of the server-sent event stream of the app; null makes a plain piece that follows nothing.</param>
public sealed class LiveRegion(string name, string address, string? stream, params IComponent[] inner) : IComponent
{
    /// <summary>The event name a stream carries to name a region; its data is the region's name.</summary>
    public const string EventName = "region";

    private static readonly Attr DataRegion = Attr.Data("region"), DataSrc = Attr.UrlOf("data-src"), DataStream = Attr.UrlOf("data-stream"), DataReadings = Attr.Data("readings"), DataWaiting = Attr.Data("waiting");

    /// <summary>Whether a name may name a region.</summary>
    public static bool IsName(string value) => value.Length is > 0 and <= 40 && value.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '_' or '-');

    /// <summary>The region carries numbers that change every few seconds (a load, a list of processes): nothing glows, nothing is asked while the page is hidden, and it asks once as soon as the page is visible again.
    /// Digits keep one width where the elements inside inherit it. Without a stream it does nothing.</summary>
    public bool Readings { get; init; }

    /// <summary>What the piece shows is still being worked on (a search that asks several sources): it asks once as soon as the stream is open, so nothing that happened between the page and the stream is missed.</summary>
    public bool Waiting { get; init; }

    public void Write(ref Html h)
    {
        if (!IsName(name)) throw new ArgumentException("A region name is 1 to 40 characters of a-z, 0-9, dot, dash, underscore.", nameof(name));
        if (stream is not null) { h.Use("c/LiveRegion.js"); }
        h.Open(Tag.BRegion); h.Class("live-region"u8);
        if (stream is not null) { h.Set(DataRegion, name); h.Set(DataSrc, address); h.Set(DataStream, stream); if (Readings) h.Set(DataReadings, "1"); if (Waiting) h.Set(DataWaiting, "1"); }
        foreach (var part in inner) part.Write(ref h);
        h.Close(Tag.BRegion);
    }
}
