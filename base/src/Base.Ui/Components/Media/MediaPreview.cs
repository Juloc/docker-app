namespace Base.Ui;

/// <summary>
/// The preview of a work: the backdrop (a raised plate of <see cref="MediaCard"/>), the title, the facts in one line (kind, year, length), a short text, a link to the trailer (another place, in a new tab) and the page's actions as
/// <see cref="LinkButton"/>s. It is only the content: <see cref="Panel"/> puts it in the kit's <see cref="SidePanel"/> (docked at the right on a wide screen, a full sheet with a way back on a phone) and <see cref="Sheet"/> in the kit's
/// <see cref="BottomSheet"/> (a link to <c>#id</c> opens it); both work without script and the page chooses by its address. Words of the data are written escaped; the trailer must be an https address.
/// </summary>
public sealed class MediaPreview(string title, string? text = null) : IComponent
{
    public string? Image { get; init; }
    public string KindIcon { get; init; } = Ic.Video;

    /// <summary>The facts, joined by a dot in one line ("Series", "2024", "42 min").</summary>
    public string[] Facts { get; init; } = [];

    /// <summary>The page of the trailer on another site (https only); null for none.</summary>
    public string? TrailerHref { get; init; }

    public LinkButton[] Actions { get; init; } = [];

    /// <summary>The preview in a side panel; <paramref name="closeHref"/> is the page without the panel; <paramref name="held"/> keeps it in its box (the catalogue only).</summary>
    public SidePanel Panel(string closeHref, bool held = false) => new(closeHref, this) { LabelKey = "media.preview.title", Held = held };

    /// <summary>The preview in a bottom sheet that a link to <c>#id</c> opens (<see cref="BottomSheet.Opener"/>).</summary>
    public BottomSheet Sheet(string id) => new(id, "media.preview.title", this);

    public void Write(ref Html h)
    {
        MediaStyles.Use(ref h);
        if (TrailerHref is not null && !TrailerHref.StartsWith("https://", StringComparison.Ordinal)) throw new ArgumentException("A trailer is an https address.", nameof(TrailerHref));
        h.Open(Tag.Div); h.Class("media-preview"u8); h.Class("stack"u8);
        new MediaStill(Image, true, KindIcon).Write(ref h);
        h.Open(Tag.H3); h.Class("ct"u8); h.Text(title); h.Close(Tag.H3);
        if (Facts.Length > 0) { h.Open(Tag.P); h.Class("media-meta"u8); h.Open(Tag.Span); h.Text(string.Join(" \u00b7 ", Facts)); h.Close(Tag.Span); h.Close(Tag.P); }
        if (text is not null) { h.Open(Tag.P); h.Text(text); h.Close(Tag.P); }
        if (TrailerHref is not null || Actions.Length > 0)
        {
            h.Open(Tag.Div); h.Class("cluster"u8);
            foreach (var a in Actions) a.Write(ref h);
            if (TrailerHref is not null) new LinkButton(TrailerHref, "media.preview.trailer", ButtonKind.Quiet) { IconName = Ic.External, NewTab = true }.Write(ref h);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }
}
