namespace Base.Ui;

/// <summary>One track of a <see cref="TrackList"/>: its number, its name, where it plays (null: there is no file of it, the row says so and is no link) and its length as the page writes it ("3:41").</summary>
public sealed record Track(string Number, string Name, string? Href, string? Length)
{
    /// <summary>Who plays it, when that differs from the album; null for none.</summary>
    public string? Artists { get; init; }

    /// <summary>What a press on the number does: it plays the song (a post, so no GET changes data), while the row leads to <see cref="Href"/>, the song's own place. Null: the whole row is one key, as on an album.</summary>
    public MediaPost? Play { get; init; }

    /// <summary>The heart of the song; null for none.</summary>
    public MediaHeart? Heart { get; init; }

    /// <summary>The lines of its "...".</summary>
    public MenuItem[] MenuItems { get; init; } = [];

    /// <summary>The one that plays or comes next.</summary>
    public bool Current { get; init; }

    /// <summary>The words in the place of the length of one without a file.</summary>
    public string? Note { get; init; }
    public string? Id { get; init; }
}

/// <summary>The tracks of an album as slim rows, the look of <see cref="EpisodeLayout.Rows"/>: number (the play sign under the pointer), name, length, heart, "...". The whole row plays; the heart and the menu stand above it. Two columns where there is room, read down and then across like the back of a record.</summary>
public sealed class TrackList(params Track[] tracks) : IComponent
{
    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h); h.Use("c/Episodes.css"); h.Use("c/MediaPanels.css");
        h.Open(Tag.Div); h.Class("episode-wrap"u8); h.Open(Tag.Ol); h.Class("episode-grid"u8); h.Class("slim"u8); h.Class("track-list"u8);
        foreach (var t in tracks)
        {
            h.Open(Tag.Li); h.Open(Tag.Div); h.Class("episode-row"u8); if (t.Current) h.Class("current"u8); if (t.Href is null) h.Class("missing"u8); if (t.Id is not null) { MediaCard.CheckId(t.Id, nameof(t.Id)); h.Set(Attr.Id, t.Id); }
            if (t.Play is { } play)
            {
                Form.Begin(ref h, play.Action, "track-play");
                foreach (var (name, value) in play.Fields) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value); }
                h.Open(Tag.Button); h.Class("episode-no"u8); h.Set(Attr.Type, "submit"); h.AttrT(Attr.AriaLabel, "media.cover.play", ("title", t.Name)); h.AttrT(Attr.Title, "media.cover.play", ("title", t.Name));
                h.Open(Tag.B); h.Text(t.Number); h.Close(Tag.B); Icon.WriteSmall(ref h, "play"); h.Close(Tag.Button);
                h.Close(Tag.Form);
            }
            else { h.Open(Tag.Span); h.Class("episode-no"u8); h.Set(Attr.AriaHidden, "true"); h.Open(Tag.B); h.Text(t.Number); h.Close(Tag.B); if (t.Href is not null) Icon.WriteSmall(ref h, "play"); h.Close(Tag.Span); }
            h.Open(Tag.Div); h.Class("episode-text"u8);
            h.Open(Tag.Strong); if (t.Href is { } href) { h.Open(Tag.A); h.Class("episode-link"u8); h.Set(Attr.Href, href); h.Text(t.Name); h.Close(Tag.A); } else h.Text(t.Name); h.Close(Tag.Strong);
            if (t.Artists is not null) { h.Open(Tag.Span); h.Class("track-by"u8); h.Text(t.Artists); h.Close(Tag.Span); }
            h.Close(Tag.Div);
            if ((t.Href is null ? t.Note ?? t.Length : t.Length) is { } end) { h.Open(Tag.Span); h.Class("episode-facts"u8); h.Text(end); h.Close(Tag.Span); }
            if (t.Heart is { } heart) { h.Open(Tag.Div); h.Class("track-heart"u8); MediaCard.WriteHeartForm(ref h, heart, t.Name); h.Close(Tag.Div); }
            if (t.MenuItems.Length > 0) { h.Open(Tag.Div); h.Class("row-more"u8); h.Class("episode-menu"u8); new Menu("media.episode.menu", t.MenuItems) { KeyClasses = "sm", RowName = t.Name }.Write(ref h); h.Close(Tag.Div); }
            h.Close(Tag.Div); h.Close(Tag.Li);
        }
        h.Close(Tag.Ol); h.Close(Tag.Div);
    }
}
