namespace Base.Ui;

/// <summary>
/// A thing a person can take: an edition of a book (e-book, audio book), a version of a film (4K, director's cut), a game on one of its platforms. The cover (or the large icon of what it is), its name, one line under it (the language with its flag, the cut), a few facts with their icons (narrator,
/// length, publisher), how far the person is in it, and ONE clear key over the whole width (<see cref="Key"/>). One that is not here says so (<see cref="Availability"/>) and its key asks for it. <see cref="Current"/> marks the one the person is in.
/// </summary>
public sealed class TakeCard(string title) : IComponent
{
    public string? Image { get; init; }
    public MediaSource[] Sources { get; init; } = [];

    /// <summary>The picture is square (an album, a console), not the upright cover.</summary>
    public bool Square { get; init; }

    /// <summary>The picture is a still (16:9): a trailer, a save game.</summary>
    public bool Wide { get; init; }

    /// <summary>What it is as an icon: a small raised disc on the picture, or large in its place when there is no picture.</summary>
    public string KindIcon { get; init; } = Ic.Book;

    /// <summary>The line under the name (a language with its flag, "Director's Cut").</summary>
    public IComponent? Sub { get; init; }

    public MediaAvailability Availability { get; init; }

    /// <summary>Facts with their icons, one line each.</summary>
    public (string Icon, IComponent Words)[] Lines { get; init; } = [];

    /// <summary>Whole percent 0 to 100 of what is read, heard or seen; null for no bar.</summary>
    public int? Progress { get; init; }

    /// <summary>The words over the bar ("32 % read", "44 min left").</summary>
    public string? ProgressText { get; init; }

    /// <summary>The one key: a <see cref="LinkButton"/> or a <see cref="PostButton"/>; null for a thing one can only look at.</summary>
    public IComponent? Key { get; init; }

    /// <summary>The one the person is in: an accent edge.</summary>
    public bool Current { get; init; }

    public string? Id { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h); h.Use("c/MediaPanels.css");
        if (Progress is { } p && (p < 0 || p > 100)) throw new ArgumentOutOfRangeException(nameof(Progress), "A progress is a whole percent from 0 to 100.");
        h.Open(Tag.Section); h.Class("take"u8); if (Wide) h.Class("wide"u8); if (Current) h.Class("current"u8); if (Availability == MediaAvailability.Missing) h.Class("gone"u8);
        if (Id is not null) { MediaCard.CheckId(Id, nameof(Id)); h.Set(Attr.Id, Id); }
        TakePicture.Write(ref h, Image, Sources, KindIcon, Square);
        h.Open(Tag.Div); h.Class("take-words"u8);
        h.Open(Tag.H3); h.Text(title); h.Close(Tag.H3);
        if (Sub is not null) { h.Open(Tag.P); h.Class("take-sub"u8); Sub.Write(ref h); h.Close(Tag.P); }
        if (Availability != MediaAvailability.None) MediaState.Write(ref h, Availability, null, null);
        if (Lines.Length > 0)
        {
            h.Open(Tag.Ul); h.Class("take-lines"u8);
            foreach (var (icon, words) in Lines) { h.Open(Tag.Li); Icon.WriteSmall(ref h, icon); h.Open(Tag.Span); words.Write(ref h); h.Close(Tag.Span); h.Close(Tag.Li); }
            h.Close(Tag.Ul);
        }
        h.Close(Tag.Div);
        if (Key is not null || Progress is not null || ProgressText is not null)
        {
            h.Open(Tag.Div); h.Class("take-foot"u8);
            if (ProgressText is not null) { h.Open(Tag.Span); h.Class("take-far"u8); h.Text(ProgressText); h.Close(Tag.Span); }
            if (Progress is { } v) new Meter(v, 100) { Bare = true, LabelKey = "media.progress" }.Write(ref h);
            Key?.Write(ref h);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Section);
    }
}

/// <summary>The picture of a <see cref="TakeCard"/> and of a <see cref="VolumeShelf"/> row: the raised plate of a cover with the small disc of its kind, or the large icon alone.</summary>
internal static class TakePicture
{
    public static void Write(ref Html h, string? image, MediaSource[] sources, string icon, bool square, bool disc = true, string room = "168px")
    {
        h.Open(Tag.Div); h.Class("take-pic"u8); if (square) h.Class("square"u8); if (image is null) h.Class("bare"u8); h.Set(Attr.AriaHidden, "true");
        h.Open(Tag.Div); h.Class("media-pic"u8);
        if (image is not null) MediaPicture.Write(ref h, image, MediaLoad.Lazy, sources, room); else Icon.Write(ref h, icon, "l");
        h.Close(Tag.Div);
        if (image is not null && disc) { h.Open(Tag.Span); h.Class("take-kind"u8); Icon.WriteSmall(ref h, icon); h.Close(Tag.Span); }
        h.Close(Tag.Div);
    }
}

/// <summary>The cards of the things one can take beside each other: they share the width evenly and are equally high; on a phone one under the other.</summary>
public sealed class TakeGrid(params TakeCard[] cards) : IComponent
{
    public void Write(ref Html h)
    {
        if (cards.Length == 0) return;
        h.Use("c/MediaPanels.css");
        h.Open(Tag.Div); h.Class("take-wrap"u8); h.Open(Tag.Div); h.Class("take-grid"u8);
        foreach (var c in cards) c.Write(ref h);
        h.Close(Tag.Div); h.Close(Tag.Div);
    }
}

/// <summary>A link inside a <see cref="TabPanel"/> that opens something in place (a volume, an edition): the page keeps its scroll place, also far down.</summary>
public static class PanelStay
{
    public static readonly Attr Mark = Attr.Data("stay");
}
