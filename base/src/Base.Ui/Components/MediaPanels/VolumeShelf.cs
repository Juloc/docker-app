namespace Base.Ui;

/// <summary>
/// One volume of a <see cref="VolumeShelf"/>: its name ("Volume 7"), where a press leads (the page with this volume open, or closed when it is the open one) and what stands in it. <see cref="Panel"/> is shown under the open volume: its keys and its chapters.
/// </summary>
public sealed record Volume(string Name, string Href)
{
    /// <summary>The volume's own title; null when it has none.</summary>
    public string? Title { get; init; }
    public string? Image { get; init; }
    public MediaSource[] Sources { get; init; } = [];

    /// <summary>How much is in it ("8 chapters"), or that it is still to come.</summary>
    public string? Note { get; init; }

    /// <summary>The day it came out, in a row only.</summary>
    public string? Aired { get; init; }
    public EpisodeState State { get; init; }

    /// <summary>Whole percent 0 to 100 of one that was begun; null for none.</summary>
    public int? Progress { get; init; }

    /// <summary>The words of the volume the person is in ("45 % read"); it has the accent's ink.</summary>
    public string? HereText { get; init; }
    public bool Open { get; init; }
    public string? Id { get; init; }
    public string KindIcon { get; init; } = Ic.Manga;

    /// <summary>What stands under the open volume.</summary>
    public IComponent[] Panel { get; init; } = [];
}

/// <summary>
/// The volumes of a manga or a light novel, ONE clear way: covers beside each other, or with <see cref="List"/> one row each. A press opens the volume in place: its panel stands right under the row of covers it is in (or under its row), with its keys and its chapters, and a small point leads
/// from the panel to the cover, so it is always clear which one is open; a second press closes it. The choice lives in the address, so it works without script; in a <see cref="TabPanel"/> with a name nothing jumps.
/// </summary>
public sealed class VolumeShelf(params Volume[] volumes) : IComponent
{
    private static readonly Attr Expanded = Attr.Of("aria-expanded");

    public bool List { get; init; }

    /// <summary>The size of the covers from 0 to 100, the person's own (<see cref="MediaRow.Size"/>): a volume is as large as a title in a grid. Not used by <see cref="List"/>; null for the usual size.</summary>
    public int? Size { get; init; }

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h); h.Use("c/Episodes.css"); h.Use("c/MediaPanels.css");
        h.Open(Tag.Div); h.Class("volume-wrap"u8);
        h.Open(Tag.Ul); h.Class("volume-shelf"u8); h.Class(List ? "rows"u8 : "covers"u8); if (!List && Size is { } size) { MediaView.CheckSize(size, nameof(Size)); h.Class("sized"u8); PercentClass.Write(ref h, size); }
        foreach (var v in volumes)
        {
            if (v.Progress is { } p && (p < 0 || p > 100)) throw new ArgumentOutOfRangeException(nameof(volumes), "A progress is a whole percent from 0 to 100.");
            h.Open(Tag.Li); h.Class("volume"u8); if (v.Open) h.Class("open"u8); if (v.State == EpisodeState.Seen) h.Class("seen"u8); if (v.State == EpisodeState.Missing) h.Class("missing"u8);
            h.Open(Tag.A); h.Class("volume-key"u8); h.Set(Attr.Href, v.Href); h.Flag(PanelStay.Mark); if (v.Id is not null) { MediaCard.CheckId(v.Id, nameof(v.Id)); h.Set(Attr.Id, v.Id); } h.Set(Expanded, v.Open ? "true" : "false");
            TakePicture.Write(ref h, v.Image, v.Sources, v.KindIcon, false, disc: false, room: List ? "44px" : MediaPicture.CardRoom(Size, true));
            if (v.State == EpisodeState.Seen) SeenSign.Write(ref h, EpisodeWord.Read, List ? "small" : "volume-sign");
            h.Open(Tag.Span); h.Class("volume-words"u8);
            h.Open(Tag.Strong); h.Text(v.Name); h.Close(Tag.Strong);
            if (v.Title is not null) { h.Open(Tag.Span); h.Class("volume-title"u8); h.Text(v.Title); h.Close(Tag.Span); }
            if (v.HereText is not null) { h.Open(Tag.B); h.Class("episode-here"u8); h.Text(v.HereText); h.Close(Tag.B); }
            else if (v.Note is not null) { h.Open(Tag.Span); h.Class("volume-note"u8); h.Text(v.Note); h.Close(Tag.Span); }
            if (v.Progress is { } at) new Meter(at, 100) { Bare = true, LabelKey = "media.progress" }.Write(ref h);
            h.Close(Tag.Span);
            if (List && v.HereText is not null && v.Note is not null) { h.Open(Tag.Span); h.Class("volume-side"u8); h.Text(v.Note); h.Close(Tag.Span); }
            if (List && v.Aired is not null) { h.Open(Tag.Span); h.Class("volume-side"u8); h.Text(v.Aired); h.Close(Tag.Span); }
            if (List) Icon.WriteSmall(ref h, Ic.Down, "volume-turn");
            h.Close(Tag.A);
            h.Close(Tag.Li);
            if (!v.Open) continue;
            h.Open(Tag.Li); h.Class("volume-panel"u8); h.Class("stack"u8); foreach (var part in v.Panel) part.Write(ref h); h.Close(Tag.Li);
        }
        h.Close(Tag.Ul);
        h.Close(Tag.Div);
    }
}

/// <summary>The head of an open volume (<see cref="Volume.Panel"/>), of a chosen edition or of a group of chapters: its name large, facts under it, what it is about, and its keys in one row.</summary>
public sealed class PanelHead(string title, string? facts, string? about, params IComponent[] keys) : IComponent
{
    /// <summary>How far the person is, words and whole percent; null for none.</summary>
    public (string Text, int Percent)? Progress { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/MediaPanels.css");
        h.Open(Tag.Div); h.Class("panel-head"u8);
        h.Open(Tag.Div); h.Class("panel-head-words"u8);
        h.Open(Tag.H3); h.Text(title); h.Close(Tag.H3);
        if (facts is not null) { h.Open(Tag.P); h.Class("panel-facts"u8); h.Text(facts); h.Close(Tag.P); }
        if (about is not null) { h.Open(Tag.P); h.Class("panel-about"u8); h.Text(about); h.Close(Tag.P); }
        if (Progress is { } far) { h.Open(Tag.Div); h.Class("panel-far"u8); h.Open(Tag.Span); h.Class("take-far"u8); h.Text(far.Text); h.Close(Tag.Span); new Meter(far.Percent, 100) { Bare = true, LabelKey = "media.progress" }.Write(ref h); h.Close(Tag.Div); }
        h.Close(Tag.Div);
        if (keys.Length > 0) { h.Open(Tag.Div); h.Class("panel-keys"u8); foreach (var k in keys) k.Write(ref h); h.Close(Tag.Div); }
        h.Close(Tag.Div);
    }
}
