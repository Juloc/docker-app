namespace Base.Ui;

/// <summary>A part of a panel under its heading ("Continue here", "Cast") with an optional link at the right that leads to the whole of it. Without a plate of its own: what stands in it is raised.</summary>
public sealed class PanelPart(string titleKey, params IComponent[] children) : IComponent
{
    public string? MoreHref { get; init; }
    public string? MoreKey { get; init; }

    /// <summary>At the right of the heading: a switch of the view or a choice (instead of <see cref="MoreHref"/>).</summary>
    public IComponent? Side { get; init; }

    /// <summary>A few quiet words of the page beside the heading ("6 of 12 read"); null for none.</summary>
    public string? Note { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/MediaPanels.css");
        h.Open(Tag.Section); h.Class("panel-part"u8);
        h.Open(Tag.Div); h.Class("panel-title"u8);
        h.Open(Tag.Div); h.Class("panel-name"u8); h.Open(Tag.H2); h.T(titleKey); h.Close(Tag.H2); if (Note is not null) { h.Open(Tag.Span); h.Text(Note); h.Close(Tag.Span); } h.Close(Tag.Div);
        if (MoreHref is not null) { h.Open(Tag.A); h.Class("panel-more"u8); h.Set(Attr.Href, MoreHref); h.Open(Tag.Span); h.T(MoreKey ?? "media.all"); h.Close(Tag.Span); Icon.WriteSmall(ref h, Ic.Right); h.Close(Tag.A); }
        Side?.Write(ref h);
        h.Close(Tag.Div);
        foreach (var c in children) c.Write(ref h);
        h.Close(Tag.Section);
    }
}

/// <summary>Parts beside each other: a wide column and a narrower one that share the width in a fixed relation, so on a very wide screen neither is stretched nor lost; under 900 px of the room they have they stand one under the other.</summary>
public sealed class PanelCols(IComponent[] main, IComponent[] side) : IComponent
{
    /// <summary>The two columns are equally wide.</summary>
    public bool Even { get; init; }

    /// <summary>Both columns end at the same height: the last part of each takes what is left, so the plates close in one line. For parts that are about equally high.</summary>
    public bool Level { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/MediaPanels.css");
        h.Open(Tag.Div); h.Class("panel-cols"u8); h.Open(Tag.Div); h.Class("panel-cols-grid"u8); if (Even) h.Class("even"u8); if (Level) h.Class("level"u8);
        h.Open(Tag.Div); h.Class("panel-col"u8); foreach (var c in main) c.Write(ref h); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("panel-col"u8); foreach (var c in side) c.Write(ref h); h.Close(Tag.Div);
        h.Close(Tag.Div); h.Close(Tag.Div);
    }
}

/// <summary>The next episodes on an overview: the known tiles in ONE row, two on a phone, on a computer as many as there is room for; what does not fit is not shown.</summary>
public sealed class NextEpisodes(params EpisodeCard[] cards) : IComponent
{
    public void Write(ref Html h)
    {
        if (cards.Length == 0) return;
        h.Use("c/MediaPanels.css");
        h.Open(Tag.Div); h.Class("next-episodes"u8);
        new EpisodeGrid(cards).Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>A rating among facts: the star in its colour, the number and who gives it ("★ 7,9 · AniList").</summary>
public sealed class RatingValue(string value, string? from = null) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/MediaPanels.css");
        h.Open(Tag.Span); h.Class("fact-star"u8); Icon.WriteSmall(ref h, Ic.Star); h.Open(Tag.Span); h.Text(value); h.Close(Tag.Span); if (from is not null) { h.Open(Tag.Span); h.Class("fact-from"u8); h.Text(from); h.Close(Tag.Span); } h.Close(Tag.Span);
    }
}

/// <summary>The head of a person's page: the large round portrait (or the initials), the name and one line.</summary>
public sealed class PersonHead(string name, string? image, IComponent? sub = null) : IComponent
{
    /// <summary>The way back on a wide screen (a phone has it in its bar); null for none.</summary>
    public string? Back { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/MediaPanels.css");
        h.Open(Tag.Header); h.Class("person-head"u8);
        if (Back is not null) new BackLink(Back).Write(ref h);
        h.Open(Tag.Span); h.Class("mp-pic"u8); new Avatar(name) { Image = image, Size = AvatarSize.Head }.Write(ref h); h.Close(Tag.Span);
        h.Open(Tag.Div); h.Open(Tag.H1); h.Text(name); h.Close(Tag.H1); if (sub is not null) { h.Open(Tag.P); sub.Write(ref h); h.Close(Tag.P); } h.Close(Tag.Div);
        h.Close(Tag.Header);
    }
}

/// <summary>A raised card of a panel whose parts stand with the panel's own distances: the head of what is open and its rows.</summary>
public sealed class PanelCard(params IComponent[] children) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/MediaPanels.css");
        h.Open(Tag.Div); h.Class("panel-card"u8); foreach (var c in children) c.Write(ref h); h.Close(Tag.Div);
    }
}
