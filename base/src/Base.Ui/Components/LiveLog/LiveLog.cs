namespace Base.Ui;

/// <summary>
/// A live log (decision 447, from the Docker app; the owner's wish of 9 December 2026 for a container's logs: "live logs with pause, search, times, download"): the <see cref="LogView"/> (its lines, look and levels) with a bar above it.
/// The server writes the first lines, so without script it is the plain log with the download link. With <see cref="Stream"/> and script (<c>LiveLog.js</c>) it follows the app's stream (stream.js, one connection per address) for the event
/// <c>log</c> (<c>{"t": "13:20:01", "text": "...", "level": "debug|info|warn|error"}</c>, sent with <c>LiveHub.PublishLog</c>; the time is written as the app gives it) and appends each line at the bottom; it scrolls along only while the person
/// is at the bottom. The bar has a search that filters the lines in the page, a switch for the times (kept in this browser), pause (the waiting lines are counted and come on resume) and the download (<see cref="DownloadHref"/>, the app's
/// address of the whole log). Lines beyond <see cref="Max"/> drop off at the top.
/// </summary>
public sealed class LiveLog(string labelKey, IReadOnlyList<LogLine> lines) : IComponent
{
    public const int DefaultMax = 2000;

    /// <summary>The heading (a text key); the label names the log for a screen reader when there is none.</summary>
    public string? TitleKey { get; init; }

    /// <summary>
    /// What stands first in the bar, before the log's own tools: the pick of what the log shows (a small form, a select), so a page needs no second bar above the log (decision 1124). Null: nothing.
    /// </summary>
    public IComponent? Lead { get; init; }

    /// <summary>The address of the app's server-sent event stream; null for a log that follows nothing (the bar holds only the download then).</summary>
    public string? Stream { get; init; }

    /// <summary>How many lines stay; the older ones drop off at the top.</summary>
    public int Max { get; init; } = DefaultMax;

    /// <summary>The app's address of the whole log as a file (a plain link with <c>download</c>, so it works without script); null: no download.</summary>
    public string? DownloadHref { get; init; }

    private static readonly Attr DataStream = Attr.UrlOf("data-stream"), DataMax = Attr.Data("max"), DataWaiting = Attr.Data("waiting"), DataPause = Attr.Data("pause"), DataResume = Attr.Data("resume"),
        DataIcons = Attr.Data("icons"), DataPack = Attr.Data("pack"), DataDebug = Attr.Data("ldebug"), DataInfo = Attr.Data("linfo"), DataWarn = Attr.Data("lwarn"), DataError = Attr.Data("lerror"), DataZone = Attr.Data("zone");

    public void Write(ref Html h)
    {
        if (Max < 1) throw new ArgumentOutOfRangeException(nameof(Max), "A log keeps at least one line.");
        var live = Stream is not null;
        var tag = live ? Tag.BLog : Tag.Section;
        if (live) h.Use("c/LiveLog.js");
        h.Open(tag); h.Class("panel"u8); h.Class("livelog"u8);
        h.Set(Attr.Role, "region"); h.AttrT(Attr.AriaLabel, labelKey);
        if (live)
        {
            h.Set(DataStream, Stream!); h.Set(DataMax, Max.ToString(System.Globalization.CultureInfo.InvariantCulture));
            h.AttrT(DataWaiting, "feed.waiting"); h.AttrT(DataPause, "feed.pause"); h.AttrT(DataResume, "feed.resume"); h.Set(DataIcons, h.Icons.File); if (h.Icons.Filled) h.Set(DataPack, "filled");
            h.AttrT(DataDebug, "log.level.debug"); h.AttrT(DataInfo, "log.level.info"); h.AttrT(DataWarn, "log.level.warn"); h.AttrT(DataError, "log.level.error"); h.Set(DataZone, h.Context.Zone.Id);
        }
        h.Open(Tag.Div); h.Class("log-bar"u8);
        if (Lead is not null) { h.Open(Tag.Div); h.Class("log-lead"u8); Lead.Write(ref h); h.Close(Tag.Div); }
        if (live) { h.Open(Tag.Span); h.Class("live-dot"u8); h.Set(Attr.AriaHidden, "true"); Icon.WriteSmall(ref h, Ic.Activity); h.Close(Tag.Span); }
        if (TitleKey is not null) { h.Open(Tag.H3); h.Class("log-title"u8); h.T(TitleKey); h.Close(Tag.H3); }
        else { h.Open(Tag.Span); h.Class("grow"u8); h.Close(Tag.Span); }
        if (live)
        {
            // what works only with script (hidden without it, kit.css): the search, the times, the count of waiting lines and pause; each holds its room from the first paint
            h.Open(Tag.Input); h.Class("input"u8); h.Class("log-search"u8); h.Set(Attr.Type, "search"); h.AttrT(Attr.Placeholder, "common.search"); h.AttrT(Attr.AriaLabel, "log.search");
            h.Open(Tag.Button); h.Class("btn"u8); h.Class("sm"u8); h.Class("quiet"u8); h.Class("log-times"u8); h.Set(Attr.Type, "button"); h.AttrT(Attr.Title, "log.times"); h.Set(Attr.AriaPressed, "true");
            Icon.Write(ref h, Ic.Clock); h.Open(Tag.Span); h.T("log.times"); h.Close(Tag.Span);
            h.Close(Tag.Button);
            h.Open(Tag.Span); h.Class("feed-waiting"u8); h.Set(Attr.AriaLive, "polite"); h.Close(Tag.Span);
            h.Open(Tag.Button); h.Class("btn"u8); h.Class("sm"u8); h.Class("quiet"u8); h.Class("log-toggle"u8); h.Set(Attr.Type, "button"); h.AttrT(Attr.Title, "feed.pause"); h.Set(Attr.AriaPressed, "false");
            Icon.Write(ref h, Ic.Pause); h.Open(Tag.Span); h.T("feed.pause"); h.Close(Tag.Span);
            h.Close(Tag.Button);
        }
        if (DownloadHref is not null)
        {
            h.Open(Tag.A); h.Class("btn"u8); h.Class("sm"u8); h.Class("quiet"u8); h.Class("log-download"u8); h.Set(Attr.Href, DownloadHref); h.AttrT(Attr.Title, "log.download"); h.Flag(Attr.Download);
            Icon.Write(ref h, "download"); h.Open(Tag.Span); h.T("log.download"); h.Close(Tag.Span);
            h.Close(Tag.A);
        }
        h.Close(Tag.Div);
        new LogView(TitleKey ?? labelKey, lines).Write(ref h);
        h.Close(tag);
    }
}
