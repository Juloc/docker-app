using Base.Ui;
using DockerApp.Machine;

namespace DockerApp;

/// <summary>
/// // stopgap: belongs in base (CODE-07), base decision 447. A live log in the shape the base will ship, so the swap is a rename: <c>new LiveLog(labelKey, firstLines, stream)</c> with <see cref="Max"/> and <see cref="DownloadHref"/>.
/// The server writes the first lines as a plain list; without script that is all there is, and the download is a plain link. With script (<c>LiveLog.js</c>) the element follows the server-sent events named <c>log</c> at <paramref name="stream"/>
/// (data: <c>{"t":"ISO UTC","text":"...","level":"info|warn|error"}</c>, one connection per address, <c>stream.js</c>) and appends each line at the bottom: it follows the end only while the person is at the end, a button pauses (the waiting lines are
/// counted, "12 neue", and a resume shows them), a box filters the lines in the page (no trip to the server), a switch shows or hides the times (kept in the browser), and the oldest lines drop off beyond <see cref="Max"/>. A line is only ever set as text (SEC-05).
/// The words come from texts the server writes into the element (I18N-01); the level tints a line through tokens of the kit (COLOR-01).
/// </summary>
public sealed class LiveLog(string labelKey, IReadOnlyList<LogLine> firstLines, string? stream) : IComponent
{
    public const int DefaultMax = 2000;

    /// <summary>How many lines stay; the oldest drop off at the top.</summary>
    public int Max { get; init; } = DefaultMax;

    /// <summary>A plain link that downloads the recent log (an attachment of text); null shows no link.</summary>
    public string? DownloadHref { get; init; }

    /// <summary>The text key of what the box says when there is no line yet.</summary>
    public string EmptyKey { get; init; } = "livelog.empty";

    private static readonly Tag Element = Tag.Custom("dk-livelog");
    private static readonly Attr DataStream = Attr.UrlOf("data-stream"), DataMax = Attr.Data("max"), DataLast = Attr.Data("last"), DataIcons = Attr.Data("icons"), DataPack = Attr.Data("pack"), DataLevel = Attr.Data("level"), DataT = Attr.Data("t"),
        DataPause = Attr.Data("pause"), DataResume = Attr.Data("resume"), DataWaiting = Attr.Data("waiting"), DataNoMatch = Attr.Data("no-match"),
        DataAct = Attr.Data("act"), DataFind = Attr.Data("find");

    public void Write(ref Html h)
    {
        if (Max < 1) throw new ArgumentOutOfRangeException(nameof(Max), "A log keeps at least one line.");
        h.Use("p/LiveLog.css"); h.Use("p/LiveLog.js");
        h.Open(Element); h.Class("dk-livelog"u8);
        if (stream is not null) h.Set(DataStream, stream);
        h.Set(DataMax, Max.ToString(System.Globalization.CultureInfo.InvariantCulture));
        h.Set(DataLast, firstLines.Count > 0 ? firstLines[^1].Time : "");
        h.Set(DataIcons, h.Icons.File); if (h.Icons.Filled) h.Set(DataPack, "filled");
        h.AttrT(DataPause, "livelog.pause"); h.AttrT(DataResume, "livelog.resume"); h.AttrT(DataWaiting, "livelog.waiting"); h.AttrT(DataNoMatch, "livelog.no_match");
        // the bar: what only a script can do is hidden without it (LiveLog.css, scripting: none) and holds its room from the first paint (SHELL-02); the download is a link
        h.Open(Tag.Div); h.Class("dk-lg-bar"u8);
        h.Open(Tag.Input); h.Class("input"u8); h.Class("dk-lg-find"u8); h.Set(Attr.Type, "search"); h.Set(DataFind, "1"); h.AttrT(Attr.AriaLabel, "livelog.find"); h.AttrT(Attr.Placeholder, "livelog.find"); h.Set(Attr.Autocomplete, "off"); h.Set(Attr.Maxlength, "80");
        if (stream is not null) Button(ref h, "pause", "pause", "livelog.pause");
        Button(ref h, "time", "clock", "livelog.time", pressed: true);
        h.Open(Tag.Span); h.Class("dk-lg-waiting"u8); h.Set(Attr.AriaLive, "polite"); h.Close(Tag.Span);
        if (DownloadHref is not null)
        {
            h.Open(Tag.A); h.Class("btn"u8); h.Class("sm"u8); h.Class("quiet"u8); h.Class("dk-lg-download"u8); h.Set(Attr.Href, DownloadHref); h.Set(Attr.Download, "");
            Icon.Write(ref h, "download"); h.Open(Tag.Span); h.T("livelog.download"); h.Close(Tag.Span);
            h.Close(Tag.A);
        }
        h.Close(Tag.Div);
        h.Open(Tag.Ol); h.Class("dk-lg-list"u8); h.Class("mono"u8); h.Set(Attr.Role, "log"); h.Set(Attr.AriaLive, "off"); h.AttrT(Attr.AriaLabel, labelKey); h.Set(Attr.Tabindex, "0");
        foreach (var line in firstLines) WriteLine(ref h, line);
        h.Close(Tag.Ol);
        h.Open(Tag.P); h.Class("dk-lg-empty"u8); h.Class("quiet"u8); if (firstLines.Count > 0) h.Flag(Attr.Hidden); h.T(EmptyKey); h.Close(Tag.P);
        h.Close(Element);
    }

    private static void Button(ref Html h, string act, string icon, string textKey, bool pressed = false)
    {
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("sm"u8); h.Class("quiet"u8); h.Class("dk-lg-btn"u8); h.Set(Attr.Type, "button"); h.Set(DataAct, act);
        if (pressed) h.Set(Attr.AriaPressed, "true");
        Icon.Write(ref h, icon); h.Open(Tag.Span); h.T(textKey); h.Close(Tag.Span);
        h.Close(Tag.Button);
    }

    /// <summary>One line, written as the script writes it: the time, the level word, the text (encoded by the writer; a line is never markup).</summary>
    private static void WriteLine(ref Html h, LogLine line)
    {
        var level = LogEvents.Level(line);
        h.Open(Tag.Li); h.Class("dk-lg-line"u8); h.Set(DataLevel, level); h.Set(DataT, line.Time);
        h.Open(Tag.Span); h.Class("dk-lg-t"u8); h.Text(MachineBodies.Clock(line.Time)); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("dk-lg-l"u8); h.Text(level == "error" ? "ERROR" : level == "warn" ? "WARN" : ""); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("dk-lg-m"u8); h.Text(line.Text); h.Close(Tag.Span);
        h.Close(Tag.Li);
    }
}
