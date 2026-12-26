using System.Buffers;
using System.Text;

namespace Base.Ui;

/// <summary>The colour of a row's dot (<c>feed-dot</c> of 0.x). The dot also says its tone in words for a screen reader, so colour is never the only signal.</summary>
public enum FeedTone { Info, Ok, Warn, Danger, Muted }

/// <summary>One row of a <see cref="LiveFeed"/>: its line and a second line (<see cref="Words"/>: a text key, a count or words of the data, or several joined with <see cref="Words.Join"/>), the tone of its dot, the moment it happened (<c>At</c>) and something at the right (encoded when written), a <c>Href</c> (a link of this server on the title: a path, checked where it is set) and a <c>MarkKey</c> (a text key: a small mark in words after the title, "new", "blocked").</summary>
public readonly record struct FeedItem(Words Title, FeedTone Tone = FeedTone.Info, Words? Sub = null, DateTimeOffset? At = null, string? Meta = null, string? Href = null, string? MarkKey = null)
{
    // plain texts have a constructor of their own (there is no conversion of a string to Words: it would turn a null text into an empty line); null stays null and writes no line
    public FeedItem(string Title, FeedTone Tone = FeedTone.Info, string? Sub = null, DateTimeOffset? At = null, string? Meta = null, string? Href = null, string? MarkKey = null)
        : this(Words.Data(Title), Tone, Sub is null ? (Words?)null : Words.Data(Sub), At, Meta, Href, MarkKey) { }

}

/// <summary>
/// A live feed (<c>liveFeed()</c> of 0.x): rows with a colour dot, the newest first. The server writes the first rows, so without script it is a plain list. With <see cref="Stream"/> and script (<c>LiveFeed.js</c>) the
/// element follows a server-sent event stream at that address and puts each new row on top; a button pauses it (the waiting rows are counted and shown on resume); rows beyond <see cref="Max"/> drop off at the bottom.
/// The stream itself is the app's: each event's <c>data</c> is one row, written with <see cref="Row"/> (the same markup as the first rows, every value encoded by the writer) and put in place by the one fragment function.
/// A row carries its moment (<c>At</c>) as a <c>&lt;time datetime&gt;</c> in ISO 8601; the stream is shared by people in other zones, so the element writes each time in the zone of the page (<c>data-zone</c>, as <see cref="LiveLog"/>) and a row of <see cref="Row"/> shows UTC until then.
/// Without a stream there is nothing live, so there is no dot, no button and no script: it is the list.
/// </summary>
public sealed class LiveFeed(string labelKey, IReadOnlyList<FeedItem> rows) : IComponent
{
    public const int DefaultMax = 40;

    /// <summary>The heading (a text key); the label names the feed for a screen reader when there is none.</summary>
    /// <summary>What stands in place of the rows when there is none: the app's own sentence (an <see cref="EmptyState"/> with Compact), else the base's (decision 810).</summary>
    public IComponent? Empty { get; init; }

    public string? TitleKey { get; init; }

    /// <summary>The address of the server-sent event stream of this server (<c>text/event-stream</c>); null for a feed that does not follow anything.</summary>
    public string? Stream { get; init; }

    /// <summary>How many rows stay; the older ones drop off at the bottom when new ones arrive.</summary>
    public int Max { get; init; } = DefaultMax;

    private static readonly Attr DataStream = Attr.UrlOf("data-stream"), DataMax = Attr.Data("max"), DataWaiting = Attr.Data("waiting"), DataPause = Attr.Data("pause"), DataResume = Attr.Data("resume"),
        DataIcons = Attr.Data("icons"), DataPack = Attr.Data("pack"), DataTone = Attr.Data("tone"), DataZone = Attr.Data("zone");

    public void Write(ref Html h)
    {
        if (Max < 1) throw new ArgumentOutOfRangeException(nameof(Max), "A feed keeps at least one row.");
        var live = Stream is not null;
        var tag = live ? Tag.BFeed : Tag.Section;
        if (live) { h.Use("c/LiveFeed.js"); }
        h.Open(tag); h.Class("panel"u8); h.Class("feed"u8); if (!live) h.Class("static"u8);
        if (live)
        {
            h.Set(Attr.Role, "region"); h.AttrT(Attr.AriaLabel, labelKey);
            h.Set(DataStream, Stream!); h.Set(DataMax, Max.ToString(System.Globalization.CultureInfo.InvariantCulture));
            h.AttrT(DataWaiting, "feed.waiting"); h.AttrT(DataPause, "feed.pause"); h.AttrT(DataResume, "feed.resume"); h.Set(DataZone, h.Context.Zone.Id); h.Set(DataIcons, h.Icons.File); if (h.Icons.Filled) h.Set(DataPack, "filled");
        }
        else h.AttrT(Attr.AriaLabel, labelKey);
        h.Open(Tag.Div); h.Class("feed-head"u8);
        if (live) { h.Open(Tag.Span); h.Class("live-dot"u8); h.Set(Attr.AriaHidden, "true"); Icon.WriteSmall(ref h, Ic.Activity); h.Close(Tag.Span); }
        if (TitleKey is not null) { h.Open(Tag.H3); h.Class("feed-title"u8); h.T(TitleKey); h.Close(Tag.H3); }
        else { h.Open(Tag.Span); h.Class("grow"u8); h.Close(Tag.Span); }
        if (live)
        {
            h.Open(Tag.Span); h.Class("feed-waiting"u8); h.Set(Attr.AriaLive, "polite"); h.Close(Tag.Span);
            // the button exists only with script (LiveFeed.css), and holds its room from the first paint
            h.Open(Tag.Button); h.Class("btn"u8); h.Class("sm"u8); h.Class("quiet"u8); h.Class("feed-toggle"u8); h.Set(Attr.Type, "button"); h.Set(Attr.AriaPressed, "false");
            Icon.Write(ref h, "pause"); h.Open(Tag.Span); h.T("feed.pause"); h.Close(Tag.Span);
            h.Close(Tag.Button);
        }
        h.Close(Tag.Div);
        h.Open(Tag.Ul); h.Class("feed-list"u8); h.Set(Attr.Role, "log"); h.Set(Attr.AriaLive, "off"); h.AttrT(Attr.AriaLabel, TitleKey ?? labelKey);
        for (var i = 0; i < rows.Count; i++) WriteRow(ref h, rows[i]);
        h.Close(Tag.Ul);
        h.Open(Tag.Div); h.Class("feed-empty"u8); if (rows.Count > 0) h.Flag(Attr.Hidden); (Empty ?? new EmptyState(Ic.Bell, "feed.empty") { Compact = true }).Write(ref h); h.Close(Tag.Div);
        h.Close(tag);
    }

    /// <summary>One row, straight into the writer: the first rows of the page and every event of the stream are written by this.</summary>
    public static void WriteRow(ref Html h, in FeedItem item)
    {
        h.Open(Tag.Li); h.Class("feed-row"u8);
        h.Open(Tag.Span); h.Class("feed-dot"u8); h.Class(item.Tone switch { FeedTone.Ok => "ok"u8, FeedTone.Warn => "warn"u8, FeedTone.Danger => "danger"u8, FeedTone.Muted => "muted"u8, _ => "info"u8 });
        Icon.WriteSmall(ref h, item.Tone switch { FeedTone.Ok => Ic.CheckCircle, FeedTone.Warn => Ic.Alert, FeedTone.Danger => Ic.XCircle, FeedTone.Muted => Ic.Pause, _ => Ic.Info });      // the symbol of the state, never a dot
        h.Open(Tag.Span); h.Class("sr-only"u8); h.T(item.Tone switch { FeedTone.Ok => "feed.tone.ok", FeedTone.Warn => "feed.tone.warn", FeedTone.Danger => "feed.tone.danger", FeedTone.Muted => "feed.tone.muted", _ => "feed.tone.info" }); h.Close(Tag.Span);
        h.Close(Tag.Span);
        h.Open(Tag.Div); h.Class("feed-title-line"u8); if (item.Href is not null) { h.Open(Tag.A); h.Set(Attr.Href, item.Href); item.Title.Write(ref h); h.Close(Tag.A); } else item.Title.Write(ref h);
        if (item.MarkKey is not null) { h.Gap(); h.Open(Tag.Span); h.Class("badge"u8); h.Class("no"u8); h.T(item.MarkKey); h.Close(Tag.Span); }
        h.Close(Tag.Div);
        if (item.At is { } at) { h.Open(Tag.Span); h.Class("feed-time"u8); h.ClockSeconds(at); h.Close(Tag.Span); }
        if (item.Sub is { } sub) { h.Open(Tag.Div); h.Class("feed-sub"u8); sub.Write(ref h); h.Close(Tag.Div); }
        if (item.Meta is not null) { h.Open(Tag.Span); h.Class("feed-meta"u8); h.Text(item.Meta); h.Close(Tag.Span); }
        h.Close(Tag.Li);
    }

    /// <summary>The markup of one row as a string, for the <c>data</c> of an event of the app's stream (one line, so it needs no escaping of line breaks). Allocates; an event is not a row of a list.</summary>
    public static string Row(TextSet texts, in FeedItem item)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        var h = new Html(buffer, texts);
        WriteRow(ref h, item);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
