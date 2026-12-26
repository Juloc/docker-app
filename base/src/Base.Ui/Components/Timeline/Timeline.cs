namespace Base.Ui;

/// <summary>
/// One entry of a <see cref="Timeline"/>: the heading of its day, its state (<c>ok</c>, <c>warn</c> or <c>danger</c>), the title, and optionally the time, a line under the title, a quiet text block and an icon
/// (default by state: check, alert, cross). A struct, so a list of entries is one array and no object per row.
/// </summary>
public readonly record struct TimelineEntry(string? Day, string State, string? Title, string? Time = null, string? Meta = null, string? Body = null, string? IconName = null)
{
    /// <summary>The day heading, the title, the line under it and the quiet block as text keys of the person's language (a day that is "Today", a title that is a fixed word); each wins over its plain text, which may then be null.</summary>
    public string? DayKey { get; init; }
    public string? TitleKey { get; init; }

    /// <summary>The words of the data in the text of <see cref="TitleKey"/> (<c>{name}</c>), each encoded: <c>TitleValues = [("name", host)]</c>. The array is the page's (one per entry that has values).</summary>
    public (string Name, string Value)[]? TitleValues { get; init; }

    /// <summary>
    /// The moment of the entry, written when the entry is written, in the person's zone and as a <c>&lt;time&gt;</c> (the clock, <c>14:05</c>), in the place of <see cref="Time"/> (which wins no longer when this is set). When an entry names no
    /// day (<see cref="Day"/> and <see cref="DayKey"/> are null) the day heading comes from this moment too: today, yesterday, tomorrow or the date, and a new day starts where the person's calendar day changes.
    /// </summary>
    public DateTimeOffset? At { get; init; }

    /// <summary>The picture of what the entry is about (a path of this server, <c>IsOwnImagePath</c>): it stands in the node in place of the icon; the state is then said by the words of the entry and by the colour of the node's ring.</summary>
    public string? ImageHref { get; init; }

    public string? MetaKey { get; init; }

    /// <summary>The words of the data in the text of <see cref="MetaKey"/> (<c>{actor}</c>), each encoded, as <see cref="TitleValues"/>.</summary>
    public (string Name, string Value)[]? MetaValues { get; init; }

    /// <summary>The title as several pieces joined by " · " (a key with values, a count, plain data; see <see cref="Words"/>). Wins over <see cref="TitleKey"/>, which wins over <see cref="Title"/>. The array is the page's.</summary>
    public Words[]? TitleParts { get; init; }

    /// <summary>The line under the title as several pieces joined by " · " ("{actor} · {kind} · {result}"). Wins over <see cref="MetaKey"/>, which wins over <see cref="Meta"/>. The array is the page's.</summary>
    public Words[]? MetaParts { get; init; }

    public string? BodyKey { get; init; }

    /// <summary>Where the title leads (the page of the thing the entry is about): the title is then a link. The writer refuses an unsafe address.</summary>
    public string? Href { get; init; }

    /// <summary>Link buttons under the text of the card (open, retry). The array is the page's own and may be one shared <c>static</c> array when every row has the same; the writer makes nothing of its own for it.</summary>
    public TimelineAction[]? Actions { get; init; }

    /// <summary>A part that folds open under the card (the log of a run, the lines of a failure), written with the entry, hidden until it is opened (a <c>details</c> element: no script). The component is the page's: one object for an entry that has one, none for an entry that has not.</summary>
    public IComponent? Detail { get; init; }

    /// <summary>The key of the text of the fold button; default <c>timeline.details</c> ("Show the details").</summary>
    public string? DetailKey { get; init; }

    /// <summary>Whether the fold is open when the page comes.</summary>
    public bool DetailOpen { get; init; }
}

/// <summary>A link button of a timeline entry: where it leads, the key of its text, and an optional icon. A struct, so the actions of an entry are one array.</summary>
public readonly record struct TimelineAction(string Href, string LabelKey, string? IconName = null, bool NewTab = false);

/// <summary>
/// A timeline (<c>timeline()</c> of 0.x): day headings and cards on a line, each with a round node that tells the state, in words for a screen reader too (colour is never the only signal). The entries come
/// in order with their day written on each; a new day starts where the day changes. They are written straight into the buffer, one after the other, so a long list allocates what a short one does (design 5.1).
/// An entry may have its own moment (<see cref="TimelineEntry.At"/>, in the person's zone), a title that is a link (<see cref="TimelineEntry.Href"/>), link buttons (<see cref="TimelineEntry.Actions"/>) and a folding part (<see cref="TimelineEntry.Detail"/>). What this costs: the writer
/// allocates nothing for any of it; the page allocates the array of actions of an entry that has its own (or shares one) and the component of an entry that has a detail, and nothing for an entry that has neither.
/// </summary>
public sealed class Timeline(string labelKey, IReadOnlyList<TimelineEntry> entries) : IComponent
{
    /// <summary>The cards take the whole width of their place (else at most 760 px, for a timeline that stands alone on a page).</summary>
    public bool Wide { get; init; }

    public void Write(ref Html h)
    {
        
        h.Open(Tag.Div); h.Class("timeline"u8); if (Wide) h.Class("wide"u8); h.Set(Attr.Role, "list"); h.AttrT(Attr.AriaLabel, labelKey);
        string? day = null, dayKey = null;
        var dayNumber = -1;                      // the calendar day of the person's zone of an entry that has a moment and no day of its own
        var open = false;
        for (var i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            var own = e.At is { } at && e.Day is null && e.DayKey is null;
            var number = own ? Format.DayNumber(e.At!.Value, h.Context.Zone) : -1;
            if (!open || !string.Equals(day, e.Day, StringComparison.Ordinal) || !string.Equals(dayKey, e.DayKey, StringComparison.Ordinal) || dayNumber != number)
            {
                if (open) { h.Close(Tag.Ol); h.Close(Tag.Div); }
                open = true; day = e.Day; dayKey = e.DayKey; dayNumber = number;
                h.Open(Tag.Div); h.Class("timeline-day"u8); h.Set(Attr.Role, "listitem");
                h.Open(Tag.H3); h.Class("timeline-heading"u8); if (own) h.DayName(e.At!.Value); else PartWords.Put(ref h, dayKey, day); h.Close(Tag.H3);
                h.Open(Tag.Ol); h.Class("timeline-items"u8);
            }
            Item(ref h, e);
        }
        if (open) { h.Close(Tag.Ol); h.Close(Tag.Div); }
        h.Close(Tag.Div);
    }

    private static void Title(ref Html h, in TimelineEntry e)
    {
        if (e.TitleParts is { Length: > 0 } parts) Words.WriteAll(ref h, parts);
        else if (e.TitleKey is not null && e.TitleValues is { Length: > 0 } values) h.T(e.TitleKey, values);
        else PartWords.Put(ref h, e.TitleKey, e.Title);
    }

    private static bool HasMeta(in TimelineEntry e) => e.MetaParts is { Length: > 0 } || PartWords.Has(e.MetaKey, e.Meta);

    private static void Meta(ref Html h, in TimelineEntry e)
    {
        if (e.MetaParts is { Length: > 0 } parts) Words.WriteAll(ref h, parts);
        else if (e.MetaKey is not null && e.MetaValues is { Length: > 0 } values) h.T(e.MetaKey, values);
        else PartWords.Put(ref h, e.MetaKey, e.Meta);
    }

    private static void Item(ref Html h, in TimelineEntry e)
    {
        var (icon, word) = e.State switch
        {
            "ok" => (Ic.Check, "timeline.ok"),
            "warn" => (Ic.Alert, "timeline.warn"),
            "danger" => (Ic.X, "timeline.danger"),
            _ => throw new ArgumentException("A timeline entry has no state '" + e.State + "' (ok, warn or danger)."),
        };
        h.Open(Tag.Li); h.Class("timeline-item"u8); h.Class(e.State);
        h.Open(Tag.Span); h.Class("timeline-node"u8);
        if (e.ImageHref is { } picture && Base.Service.RequestChecks.IsOwnImagePath(picture)) { h.Class("pic"u8); h.Open(Tag.Img); h.Set(Attr.Src, picture); h.Set(Attr.Alt, ""); h.Close(Tag.Img); }
        else Icon.WriteSmall(ref h, e.IconName ?? icon);
        h.Close(Tag.Span);
        h.Open(Tag.Div); h.Class("timeline-card"u8);
        h.Open(Tag.Div); h.Class("timeline-top"u8);
        h.Open(Tag.Strong);
        if (e.Href is not null) { h.Open(Tag.A); h.Set(Attr.Href, e.Href); Title(ref h, e); h.Close(Tag.A); }
        else Title(ref h, e);
        h.Close(Tag.Strong);
        h.Open(Tag.Span); h.Class("sr-only"u8); h.T(word); h.Close(Tag.Span);
        if (e.At is { } moment) { h.Open(Tag.Span); h.Class("timeline-time"u8); h.Clock(moment); h.Close(Tag.Span); }
        else if (e.Time is not null) { h.Open(Tag.Span); h.Class("timeline-time"u8); h.Text(e.Time); h.Close(Tag.Span); }
        h.Close(Tag.Div);
        if (HasMeta(e)) { h.Open(Tag.Div); h.Class("timeline-meta"u8); Meta(ref h, e); h.Close(Tag.Div); }
        if (PartWords.Has(e.BodyKey, e.Body)) { h.Open(Tag.Div); h.Class("timeline-body"u8); PartWords.Put(ref h, e.BodyKey, e.Body); h.Close(Tag.Div); }
        if (e.Actions is { Length: > 0 } actions)
        {
            h.Open(Tag.Div); h.Class("timeline-actions"u8);
            for (var a = 0; a < actions.Length; a++)
            {
                h.Open(Tag.A); ButtonLook.Classes(ref h, ButtonKind.Quiet, false, false); h.Class("sm"u8); h.Set(Attr.Href, actions[a].Href); if (actions[a].NewTab) h.NewTab();
                ButtonLook.Inside(ref h, actions[a].LabelKey, actions[a].IconName, false);
                h.Close(Tag.A);
            }
            h.Close(Tag.Div);
        }
        if (e.Detail is { } detail)
        {
            h.Open(Tag.Details); h.Class("timeline-fold"u8); if (e.DetailOpen) h.Flag(Attr.Open);
            h.Open(Tag.Summary); Icon.WriteSmall(ref h, Ic.Down, "fold-chevron"); h.Open(Tag.Span); h.T(e.DetailKey ?? "timeline.details"); h.Close(Tag.Span); h.Close(Tag.Summary);
            h.Open(Tag.Div); h.Class("timeline-fold-body"u8); detail.Write(ref h); h.Close(Tag.Div);
            h.Close(Tag.Details);
        }
        h.Close(Tag.Div);
        h.Close(Tag.Li);
    }
}
