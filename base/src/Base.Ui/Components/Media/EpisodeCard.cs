namespace Base.Ui;

/// <summary>The state of an episode for the person: not seen yet, seen, or missing (not in the library).</summary>
public enum EpisodeState { New, Seen, Missing }

/// <summary>The picture at the start of a media row: the still (16:9) or the poster (2:3) as a raised plate of <see cref="MediaCard"/> (class <c>media-pic</c>), or the quiet tile with the kind's icon. Decoration: the title stands next to it.</summary>
internal sealed class MediaStill(string? image, bool backdrop, string icon, int? progress = null) : IComponent
{
    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h);
        h.Open(Tag.Div); h.Class("media-pic"u8); if (backdrop) h.Class("backdrop"u8); h.Set(Attr.AriaHidden, "true");
        if (image is not null) { h.Open(Tag.Img); h.Set(Attr.Src, image); h.Set(Attr.Alt, ""); h.Set(Attr.Of("loading"), "lazy"); h.Set(Attr.Of("decoding"), "async"); h.Close(Tag.Img); }
        else Icon.Write(ref h, icon, "l");
        if (progress is { } p) { h.Open(Tag.Span); h.Class("episode-bar"u8); new Meter(p, 100) { Bare = true, Form = PartForm.A, LabelKey = "media.progress" }.Write(ref h); h.Close(Tag.Span); }
        h.Close(Tag.Div);
    }
}

/// <summary>The round tick key of an <see cref="EpisodeCard"/> tile: a small post form with one button that is <c>aria-pressed</c> while the episode is seen (filled in the accent); it posts the state it asks for (<c>seen=true</c> or <c>seen=false</c>) with the given hidden fields.</summary>
public sealed record EpisodeSeen(string Action, params (string Name, string Value)[] Fields)
{
    /// <summary>The name of the posted field.</summary>
    public const string Field = "seen";

    /// <summary>What the person asked for: true to mark as seen, false to take the mark away.</summary>
    public static bool Wanted(FormData form) => form.Get(Field) == "true";
}

/// <summary>
/// One episode as a line of a <see cref="RowList"/>: the kit's <see cref="ListRow"/> with the still as its lead, "S1 · F7 · title" as its name, the facts (length, air date: words of the page) as its second line, the state as a <see cref="Badge"/>
/// at the end and the progress as the kit's <see cref="Meter"/> under the facts. With <see cref="PlayHref"/> the whole row is the one link (it plays, or resumes at <see cref="ResumeAt"/>, which shows as words under the facts); without it
/// (a missing episode) the row is no link. Words of the data are written escaped.
/// </summary>
/// <param name="label">The number as the page writes it ("S1 · F7").</param>
/// <param name="title">The episode's title.</param>
public sealed class EpisodeCard(string label, string title) : IComponent
{
    public string? Image { get; init; }

    /// <summary>The line under the title ("42 min · 12 Dec 2026").</summary>
    public string? Facts { get; init; }
    public EpisodeState State { get; init; } = EpisodeState.New;

    /// <summary>Whole percent 0 to 100 of the bar under the facts; null for none (a bar is only for an episode that was started).</summary>
    public int? Progress { get; init; }

    /// <summary>Where the row leads: the player. Null for a row that leads nowhere.</summary>
    public string? PlayHref { get; init; }

    /// <summary>The place to resume at ("12:30"); the row then says "Resume 12:30", else "Play" when there is a <see cref="PlayHref"/>.</summary>
    public string? ResumeAt { get; init; }

    /// <summary>"S1 · F7 · title": the separator stands only between two words that are there (a book has no number: "Band 1" or the title alone, never "Band 1 ·").</summary>
    private string Name => label.Length > 0 && title.Length > 0 ? label + " \u00b7 " + title : label.Length > 0 ? label : title;

    /// <summary>The tile form (in an <see cref="EpisodeGrid"/>): the tick key at the right; null for none (a seen episode then shows a plain tick mark).</summary>
    public EpisodeSeen? SeenPost { get; init; }

    /// <summary>The tile form: the episode the person was at. The words of the page ("You were here - 15 min left"), written in the accent under the title; the tile gets an accent outline.</summary>
    public string? HereText { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h);
        if (Progress is { } p && (p < 0 || p > 100)) throw new ArgumentOutOfRangeException(nameof(Progress), "A progress is a whole percent from 0 to 100.");
        var state = State switch { EpisodeState.Seen => Badge.Ok("media.episode.seen"), EpisodeState.Missing => Badge.Gone("media.episode.missing"), _ => Badge.Info("media.episode.new") };
        new ListRow(new MediaStill(Image, true, Ic.Video), new Text(Name), Facts is null ? null : new Text(Facts), state)
        {
            Href = PlayHref,
            Extra = [.. Progress is { } v ? new IComponent[] { new Meter(v, 100) { Bare = true, Form = PartForm.A, LabelKey = "media.progress" } } : [], new PlayWords(PlayHref is not null, ResumeAt)],
        }.Write(ref h);
    }

    /// <summary>The tile form for a grid: the still (16:9) at the left, "S1 · F7 · title" on one line (with "..."; the one link when there is a <see cref="PlayHref"/>, stretched over the tile), the facts under it, <see cref="HereText"/> in the accent for the current episode, and at the right the round tick key. A bar (<see cref="Progress"/>) lies thin on the still's bottom edge.</summary>
    internal void WriteTile(ref Html h)
    {
        MediaStyles.Use(ref h);
        if (Progress is { } p && (p < 0 || p > 100)) throw new ArgumentOutOfRangeException(nameof(Progress), "A progress is a whole percent from 0 to 100.");
        var seen = State == EpisodeState.Seen;
        h.Open(Tag.Div); h.Class("episode-tile"u8); if (HereText is not null) h.Class("current"u8); if (State == EpisodeState.Missing) h.Class("missing"u8);
        new MediaStill(Image, true, Ic.Video, Progress).Write(ref h);
        h.Open(Tag.Div); h.Class("episode-text"u8);
        h.Open(Tag.Strong);
        if (PlayHref is not null) { h.Open(Tag.A); h.Class("episode-link"u8); h.Set(Attr.Href, PlayHref); h.Text(Name); h.Close(Tag.A); }
        else h.Text(Name);
        h.Close(Tag.Strong);
        if (Facts is not null) { h.Open(Tag.Span); h.Text(Facts); h.Close(Tag.Span); }
        if (HereText is not null) { h.Open(Tag.Span); h.Class("episode-here"u8); h.Text(HereText); h.Close(Tag.Span); }
        h.Close(Tag.Div);
        if (SeenPost is { } post)
        {
            Form.Begin(ref h, post.Action, "episode-seen");
            foreach (var f in post.Fields) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, f.Name); h.Set(Attr.Value, f.Value); }
            h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, EpisodeSeen.Field); h.Set(Attr.Value, seen ? "false" : "true");
            h.Open(Tag.Button); h.Class("btn"u8); h.Class("episode-tick"u8); h.Set(Attr.Type, "submit"); h.Set(Attr.AriaPressed, seen ? "true" : "false");
            var key = seen ? "media.episode.unmark" : "media.episode.mark";
            h.AttrT(Attr.AriaLabel, key, ("title", title)); h.AttrT(Attr.Title, key, ("title", title));
            Icon.WriteSmall(ref h, Ic.Check);
            h.Close(Tag.Button);
            h.Close(Tag.Form);
        }
        else if (seen) { h.Open(Tag.Span); h.Class("episode-tick"u8); h.Class("mark"u8); h.Set(Attr.Role, "img"); h.AttrT(Attr.AriaLabel, "media.episode.seen"); Icon.WriteSmall(ref h, Ic.Check); h.Close(Tag.Span); }
        h.Close(Tag.Div);
    }
}

/// <summary>
/// A grid of <see cref="EpisodeCard"/> tiles: 3 to a row on a wide screen, 2 from 600 px, 1 on a phone. The same cards as in a <see cref="RowList"/> (the list form stays for other pages); here each is the tile form
/// with its tick key, and the current one (<see cref="EpisodeCard.HereText"/>) has an accent outline.
/// </summary>
public sealed class EpisodeGrid(params EpisodeCard[] cards) : IComponent
{
    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h);
        h.Open(Tag.Div); h.Class("episode-wrap"u8);      // the columns follow the room the grid has (a container), not the window
        h.Open(Tag.Ul); h.Class("episode-grid"u8);
        foreach (var c in cards) { h.Open(Tag.Li); c.WriteTile(ref h); h.Close(Tag.Li); }
        h.Close(Tag.Ul);
        h.Close(Tag.Div);
    }
}

/// <summary>"Play" or "Resume 12:30" with the play icon, in the quiet words of a media card's kind line (the classes of <see cref="MediaCard"/>); nothing when the row leads nowhere.</summary>
internal sealed class PlayWords(bool on, string? at) : IComponent
{
    public void Write(ref Html h)
    {
        if (!on) return;
        h.Open(Tag.Span); h.Class("media-meta"u8); h.Open(Tag.Span); h.Class("media-kind"u8);
        Icon.WriteSmall(ref h, "play");
        h.Open(Tag.Span); if (at is null) h.T("media.play"); else h.T("media.resume", ("at", at)); h.Close(Tag.Span);
        h.Close(Tag.Span); h.Close(Tag.Span);
    }
}

/// <summary>
/// The way back to what a person was in the middle of (a book, a series) as a line of a <see cref="RowList"/>: the kit's <see cref="ListRow"/> with the poster as its lead, the title, the unit ("Band 16", "S3 F1") as its second line,
/// the progress as the kit's <see cref="Meter"/>, the one link "Continue" under them (the row itself is no link, so the small menu beside it is a separate control) and the kit's <see cref="Menu"/> ("Mark as read", "Remove from the row").
/// </summary>
public sealed class ContinueReading(string title, string href) : IComponent
{
    public string? Image { get; init; }
    public string KindIcon { get; init; } = Ic.Book;

    /// <summary>Where the person is: "Band 16", "S3 F1".</summary>
    public string? Unit { get; init; }

    /// <summary>Whole percent 0 to 100; null for no bar.</summary>
    public int? Progress { get; init; }

    /// <summary>The lines of the small menu; null for none.</summary>
    public MenuItem[]? MenuItems { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h);
        if (Progress is { } p && (p < 0 || p > 100)) throw new ArgumentOutOfRangeException(nameof(Progress), "A progress is a whole percent from 0 to 100.");
        var go = new LinkButton(href, "media.continue", true) { IconName = "play", Mini = true };
        IComponent[] end = MenuItems is { } items ? [new Menu("media.menu", items)] : [];
        new ListRow(new MediaStill(Image, false, KindIcon), new Text(title), Unit is null ? null : new Text(Unit), end)
        {
            Extra = [.. Progress is { } v ? new IComponent[] { new Meter(v, 100) { Bare = true, Form = PartForm.A, LabelKey = "media.progress" } } : [], go],
        }.Write(ref h);
    }
}
