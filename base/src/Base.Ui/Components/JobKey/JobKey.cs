using System.Globalization;
using Base.Service;

namespace Base.Ui;

/// <summary>Where the job of a <see cref="JobKey"/> is. The server writes the whole state, so a page opened while the job runs shows it at once; the words of a state are text keys (I18N-01).</summary>
public sealed record JobKeyState
{
    private JobKeyState(string name) => Name = name;

    /// <summary><c>ready</c>, <c>waiting</c>, <c>running</c>, <c>done</c>, <c>back</c>, <c>failed</c> or <c>locked</c>: the key's <c>data-state</c>.</summary>
    public string Name { get; }
    public int? Percent { get; private init; }
    public string? TextKey { get; private init; }
    public string? Href { get; private init; }
    public bool NewTab { get; private init; }
    internal string? DeskAddress { get; private init; }
    public int Step { get; private init; }
    public int Of { get; private init; }
    public (string Name, string Value)[] Values { get; private init; } = [];

    /// <summary>The key can be pressed.</summary>
    public static JobKeyState Ready { get; } = new("ready");

    /// <summary>The job is asked for and waits its turn ("update all" runs one at a time).</summary>
    public static JobKeyState Waiting { get; } = new("waiting");

    /// <summary>The job runs. <paramref name="percent"/> null: it cannot say (a quiet moving ring). <paramref name="textKey"/> is what happens (default the key's <see cref="JobKey.RunningKey"/>; another one is named in <see cref="JobKey.Steps"/>, so the width is right). <paramref name="step"/> and <paramref name="of"/> are "3 of 7" of a total (<see cref="JobKey.Counts"/>).</summary>
    public static JobKeyState Running(int? percent = null, string? textKey = null, int step = 0, int of = 0) =>
        new("running") { Percent = percent is { } p ? Math.Clamp(p, 0, 100) : null, TextKey = textKey, Step = Math.Clamp(step, 0, 999), Of = Math.Clamp(of, 0, 999) };

    /// <summary>The job is done. With <paramref name="href"/> (a path of this server) the key is the link there ("Open"), in the same place; <paramref name="newTab"/> opens it in a new tab.
    /// <paramref name="inDesk"/> is the full address of the app that path leads to: in a window of the desk a plain press opens that app as a window (<see cref="LinkButton.InDesk"/>, decision 1049), everywhere else the link is as before.</summary>
    public static JobKeyState Done(string? textKey = null, string? href = null, bool newTab = false, string? inDesk = null) =>
        new("done") { TextKey = textKey, NewTab = newTab, DeskAddress = href is null ? null : inDesk, Href = href is null ? null : RequestChecks.LocalOrNull(href) ?? throw new ArgumentException("The link of a done job is a path of this server.", nameof(href)) };

    /// <summary>The change was taken back (the old state runs again): a quiet word, not a fault.</summary>
    public static JobKeyState RolledBack(string? textKey = null) => new("back") { TextKey = textKey };

    /// <summary>The job failed: the key says "Try again", the short sentence of <paramref name="textKey"/> stands under it.</summary>
    public static JobKeyState Failed(string textKey, params (string Name, string Value)[] values) => new("failed") { TextKey = textKey, Values = values };

    /// <summary>The key cannot be pressed now; the reason of <paramref name="reasonKey"/> is its title and what a screen reader hears.</summary>
    public static JobKeyState Locked(string reasonKey, params (string Name, string Value)[] values) => new("locked") { TextKey = reasonKey, Values = values };
}

/// <summary>
/// A key that starts a job and shows the job's progress, result or fault in itself, live and in place (decision 995): a POST form with the session's token whose key is as wide as its widest state, so nothing jumps.
/// Without script the form posts and the page leads back, as ever. With script (<c>JobKey.js</c>) the press posts the form's own body in the background and the key, and the page's named parts in <see cref="Parts"/>, take over what the server
/// wrote. While it runs, the key asks <see cref="Source"/> (a <see cref="Part"/> that writes the same <see cref="JobKey"/>s by id, and may write named <see cref="SwapPart"/>s with them) when the stream names <see cref="Region"/>
/// (<c>LiveHub.PublishRegion(topic, region)</c>), and every second only while the stream is lost or there is none. All keys of a page share one stream connection and one request per <see cref="Source"/> address, so give them the same one.
/// It may be an action of a page's bar wherever a button or link may (<see cref="ActionBar"/>, decision 1027); then it needs an <see cref="Id"/>.
/// Inside a <see cref="LiveRegion"/> that writes the key's state itself, leave <see cref="Source"/> null: the key never asks by itself and the region updates it in place.
/// </summary>
/// <param name="action">Where the form posts to (a path of this server).</param>
/// <param name="labelKey">The words of the ready key.</param>
public sealed class JobKey(string action, string labelKey) : IComponent
{
    private readonly string _action = RequestChecks.LocalOrNull(action) ?? throw new ArgumentException("A job key posts to a path of this server.", nameof(action));
    private string? _source, _stream, _question;

    /// <summary>The id of the key on the page, stable between two answers: how an answer finds it. Needed with <see cref="Source"/> and inside a region.</summary>
    public string? Id { get; init; }

    public JobKeyState State { get; init; } = JobKeyState.Ready;

    public string IconName { get; init; } = Ic.Refresh;

    public ButtonKind Kind { get; init; } = ButtonKind.Tonal;

    /// <summary>Hidden fields that travel with the post.</summary>
    public (string Name, string Value)[] Fields { get; init; } = [];

    /// <summary>The purpose of the dangerous step the key posts to (<see cref="PostButton.Confirms"/>).</summary>
    public string? Confirms { get; init; }

    /// <summary>A page of this server with a confirm card: the key opens it over the page (without script as a page). After the post succeeded the dialog closes, the page stays and the key goes on.</summary>
    public string? Question { get => _question; init => _question = Local(value, nameof(Question)); }

    /// <summary>The <see cref="Part"/> that answers the key's state (a path of this server). Null: the key never asks by itself.</summary>
    public string? Source { get => _source; init => _source = Local(value, nameof(Source)); }

    /// <summary>The address of the app's server-sent event stream (one connection for all keys); null: the key asks every second while it runs.</summary>
    public string? Stream { get => _stream; init => _stream = Local(value, nameof(Stream)); }

    /// <summary>The name the stream carries in its <c>region</c> event when this job moved.</summary>
    public string? Region { get; init; }

    /// <summary>The named parts of the page (<see cref="SwapPart"/>, <c>data-swap</c>) that go along when the job starts or ends: a version, a count, "update all". The counts of the menu go along too.</summary>
    public string[] Parts { get; init; } = [];

    /// <summary>The words while running, and the other words a running job may say (reserved for the width).</summary>
    public string RunningKey { get; init; } = "jobkey.running";
    public string[] Steps { get; init; } = [];

    /// <summary>The words of a done job without its own text key and of the link of a done job; the width is made for them.</summary>
    public string DoneKey { get; init; } = "jobkey.done";
    public string OpenKey { get; init; } = "jobkey.open";

    /// <summary>A total of several jobs ("update all"): the key has room for "3 of 7", shown where there is room and from two jobs on.</summary>
    public bool Counts { get; init; }

    /// <summary>A small round key with a sign on a phone (a row of a list); the percent is read in the circle.</summary>
    public bool PhoneRound { get; init; }

    private static string? Local(string? value, string name) => value is null ? null : RequestChecks.LocalOrNull(value) ?? throw new ArgumentException("A job key asks and links only this server.", name);

    private static readonly Attr DataState = Attr.Data("state"), DataSource = Attr.UrlOf("data-source"), DataStream = Attr.UrlOf("data-stream"), DataRegion = Attr.Data("region"), DataParts = Attr.Data("parts"),
        DataLost = Attr.Data("t-lost"), DataJob = Attr.Data("job"), DataName = Attr.Data("t-name"), AriaNow = Attr.Of("aria-valuenow"), AriaDisabled = Attr.Of("aria-disabled"), AriaLive = Attr.Of("aria-live"), AriaDescribedBy = Attr.Of("aria-describedby");

    private static readonly string[] Share = PartWords.Steps("dial-p");

    public void Write(ref Html h) => Write(ref h, Id, Kind, null);

    /// <summary>
    /// The key as an action of a page's bar (decision 1027): the same key as anywhere, with the look the bar gives (<paramref name="kind"/>: filled for the main action, else tonal) and the bar's classes. With a <paramref name="place"/>
    /// it is one of the copies a frame writes of one bar action (top bar, dock, "⋮"): its id is <c>Id-place</c> and <c>data-job</c> names the job, so <c>JobKey.js</c> keeps every copy in step. Without one (the bar in place) the id stays; <c>data-job</c> is there too, so an answer keeps the bar's classes.
    /// </summary>
    internal void WriteBar(ref Html h, string? place, ButtonKind kind, string classes)
    {
        if (Id is null) throw new InvalidOperationException("A job key in a page's bar has an Id: the frame may write it more than once.");
        Write(ref h, place is null ? Id : Id + "-" + place, kind is ButtonKind.Quiet or ButtonKind.Outline or ButtonKind.Neutral ? ButtonKind.Tonal : kind, "jk-bar " + classes, Id);          // also the bar in place: an answer's plain key keeps the classes of the bar
    }

    private void Write(ref Html h, string? id, ButtonKind kind, string? classes, string? job = null)
    {
        if (Id is null && (Source is not null || Region is not null)) throw new InvalidOperationException("A job key that follows its job has an Id.");
        if (Stream is not null && (Region is null || Source is null)) throw new InvalidOperationException("A stream needs a Region and a Source: without them the key would never hear of its job.");
        if (Region is not null && !LiveRegion.IsName(Region)) throw new ArgumentException("A region name is 1 to 40 characters of a-z, 0-9, dot, dash, underscore.", nameof(Region));
        if (Parts.Any(p => !Swap.IsName(p))) throw new ArgumentException("A part name is 1 to 40 characters of a-z, 0-9, dot, dash, underscore.", nameof(Parts));
        h.Use("c/JobKey.js");
        h.Use("c/JobKey.css");
        h.Use("c/JobKeys.css");
        if (Question is not null) h.Use("c/DialogHost.js");
        var s = State;
        var say = id is null ? null : id + "-say";
        var reason = s.Name is "failed" or "locked";
        h.Open(Tag.BJobKey); h.Class("jk"u8); if (classes is not null) h.Class(classes); else if (PhoneRound) h.Class("jk-round"u8);
        if (id is not null) h.Set(Attr.Id, id);
        if (job is not null) h.Set(DataJob, job);
        h.Set(DataState, s.Name);
        if (Source is not null) h.Set(DataSource, Source);
        if (Stream is not null) h.Set(DataStream, Stream);
        if (Region is not null) h.Set(DataRegion, Region);
        if (Parts.Length > 0) h.Set(DataParts, string.Join(' ', Parts));
        h.AttrT(DataLost, "jobkey.lost"); h.AttrT(DataName, labelKey);
        if (s.Name == "locked") h.AttrT(Attr.Title, s.TextKey!, s.Values);

        var pressable = s.Name is "ready" or "failed";
        var running = s.Name == "running";
        var link = s.Name == "done" && s.Href is not null;
        if (Question is not null) Key(ref h, kind, s, pressable, running, link, say, reason, asLink: true);
        else
        {
            Form.Begin(ref h, _action, "jk-form");
            if (Confirms is { } purpose) Form.WriteConfirms(ref h, purpose);
            foreach (var f in Fields) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, f.Name); h.Set(Attr.Value, f.Value); }
            Key(ref h, kind, s, pressable, running, link, say, reason, asLink: false);
            h.Close(Tag.Form);
        }
        // the link of a done job stands in the same cell; without one it is there, unseen, so its words count for the width
        h.Open(Tag.A); ButtonLook.Classes(ref h, kind, false, false); h.Class("jk-link"u8); if (link) { h.Set(Attr.Href, s.Href!); if (s.NewTab) h.NewTab(); if (s.DeskAddress is { } app) DeskLink.Mark(ref h, app); }
        Icon.WriteSmall(ref h, Ic.Right);
        h.Open(Tag.Span); h.Class("jk-text"u8); h.T(OpenKey); h.Close(Tag.Span);
        h.Close(Tag.A);
        h.Open(Tag.Span); h.Class("jk-say"u8); if (say is not null) h.Set(Attr.Id, say);
        if (reason) h.T(s.TextKey!, s.Values);
        h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("jk-live"u8); h.Set(AriaLive, "polite"); h.Close(Tag.Span);
        h.Close(Tag.BJobKey);
    }

    private void Key(ref Html h, ButtonKind kind, JobKeyState s, bool pressable, bool running, bool link, string? say, bool reason, bool asLink)
    {
        h.Open(asLink ? Tag.A : Tag.Button); ButtonLook.Classes(ref h, kind, false, false); h.Class("jk-key"u8);
        if (running && s.Percent is { } p) h.Class(Share[p]); else if (running) h.Class("jk-unknown"u8);
        if (asLink) { if (pressable) { h.Set(Attr.Href, Question!); h.Flag(Attr.DataDialog); } }
        else h.Set(Attr.Type, pressable ? "submit" : "button");      // a key that cannot be pressed sends nothing without script either and keeps the focus
        if (!pressable && !running) h.Set(AriaDisabled, "true");
        if (running)
        {
            h.Set(Attr.Role, "progressbar"); h.AttrT(Attr.AriaLabel, s.TextKey ?? RunningKey);
            if (s.Percent is { } now) h.Set(AriaNow, now.ToString(CultureInfo.InvariantCulture));
        }
        if (reason && say is not null) h.Set(AriaDescribedBy, say);
        if (s.Name == "failed") h.AttrT(Attr.Title, "jobkey.retry");
        h.Open(Tag.Span); h.Class("jk-fill"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("jk-ring"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("jk-words"u8);
        Label(ref h, "jk-ready", IconName, labelKey);
        Label(ref h, "jk-waiting", Ic.Clock, "jobkey.waiting");
        Label(ref h, "jk-starting", IconName, "jobkey.starting");
        h.Open(Tag.Span); h.Class("jk-l"u8); h.Class("jk-running"u8);
        Icon.WriteSmall(ref h, IconName);
        h.Open(Tag.Span); h.Class("jk-text"u8); h.T(running && s.TextKey is { } words ? words : RunningKey); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("jk-pct"u8); if (running && s.Percent is null) h.Class("none"u8);
        h.T("jobkey.percent", ("n", running ? (s.Percent ?? 100).ToString(CultureInfo.InvariantCulture) : "100")); h.Close(Tag.Span);
        // "1 of 1" says nothing: a total is shown from two jobs on (the width stays reserved for it)
        h.Open(Tag.Span); h.Class("jk-of"u8); if (!Counts || running && s.Of < 2) h.Flag(Attr.Hidden);
        if (Counts) h.T("jobkey.of", ("n", running ? s.Step.ToString(CultureInfo.InvariantCulture) : "99"), ("total", running ? s.Of.ToString(CultureInfo.InvariantCulture) : "99"));
        h.Close(Tag.Span);
        h.Close(Tag.Span);
        Label(ref h, "jk-done", Ic.Check, s.Name == "done" && s.TextKey is { } done ? done : DoneKey);
        Label(ref h, "jk-back", Ic.Undo, s.Name == "back" && s.TextKey is { } back ? back : "jobkey.back");
        Label(ref h, "jk-failed", Ic.Refresh, "jobkey.retry", "jobkey.again");
        Label(ref h, "jk-locked", Ic.Lock, labelKey);
        // the widest a running key can be, whatever it says now: each of its words with "100 %" (and "99 of 99")
        Reserve(ref h, RunningKey);
        foreach (var step in Steps) Reserve(ref h, step);
        h.Close(Tag.Span);
        h.Close(asLink ? Tag.A : Tag.Button);
    }

    private void Reserve(ref Html h, string words)
    {
        h.Open(Tag.Span); h.Class("jk-l"u8); h.Class("jk-reserve"u8);
        h.Open(Tag.Span); h.Class("jk-text"u8); h.T(words); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("jk-pct"u8); h.T("jobkey.percent", ("n", "100")); h.Close(Tag.Span);
        if (Counts) { h.Open(Tag.Span); h.Class("jk-of"u8); h.T("jobkey.of", ("n", "99"), ("total", "99")); h.Close(Tag.Span); }
        h.Close(Tag.Span);
    }

    private static void Label(ref Html h, string cls, string icon, string key, string? shortKey = null)
    {
        h.Open(Tag.Span); h.Class("jk-l"u8); h.Class(cls);
        Icon.WriteSmall(ref h, icon);
        h.Open(Tag.Span); h.Class("jk-text"u8); h.T(key); h.Close(Tag.Span);
        // the short word for a place of one width (JobKey.css): seen there, the long one is the title and what a screen reader hears
        if (shortKey is not null) { h.Open(Tag.Span); h.Class("jk-short"u8); h.Set(Attr.AriaHidden, "true"); h.T(shortKey); h.Close(Tag.Span); }
        h.Close(Tag.Span);
    }
}
