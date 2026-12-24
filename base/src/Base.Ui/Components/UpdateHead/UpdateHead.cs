using Base.Service;

namespace Base.Ui;

/// <summary>
/// The head of the page of ONE update (the owner's design of 22 December): the family picture (or a symbol tile), the name large, "from to · where" under it, the tags (security, restart) and a ring with the percent and one small line.
/// The picture and the ring are fixed boxes and the figures are tabular, so the head has the same size not started, running, done and failed. The name is no heading: the page's <c>h1</c> stands elsewhere.
/// Server-written; a page that follows a running update writes it again. Texts: <c>updaterow.tag_*</c>; the name, versions, machine and ring line are the app's words (encoded).
/// </summary>
/// <param name="name">The name of what is updated.</param>
/// <param name="to">The version it becomes.</param>
public sealed class UpdateHead(string name, string to) : IComponent
{
    private static readonly string[] Share = PartWords.Steps("dial-p");
    private string? _image;

    /// <summary>The version now; null writes only the new one.</summary>
    public string? From { get; init; }

    /// <summary>The machine it runs on (words of the app), after the versions.</summary>
    public string? Where { get; init; }

    /// <summary>The family picture (a path of this server, <c>IsOwnImagePath</c>); null draws the symbol of <see cref="Symbol"/> in a tile.</summary>
    public string? ImageHref { get => _image; init => _image = value is null || RequestChecks.IsOwnImagePath(value) ? value : throw new ArgumentException("The picture is a path of this server (KIT-04).", nameof(ImageHref)); }

    /// <summary>The symbol of the tile when there is no picture; default the update sign.</summary>
    public string Symbol { get; init; } = Ic.Refresh;

    /// <summary>Tags: this update closes a security hole; this update restarts what it updates.</summary>
    public bool Security { get; init; }
    public bool Restart { get; init; }

    /// <summary>The whole update, 0 to 100; null is not started (a dash).</summary>
    public int? Percent { get; init; }

    /// <summary>The colour of the ring: empty (the accent), <c>ok</c> or <c>danger</c>.</summary>
    public string RingState { get; init; } = "";

    /// <summary>The small line inside the ring ("ready", the step); cut with an ellipsis when too long.</summary>
    public string? RingText { get; init; }

    public void Write(ref Html h)
    {
        if (RingState is not ("" or "ok" or "danger")) throw new ArgumentException("A ring has no state '" + RingState + "' (empty, ok or danger).", nameof(RingState));
        h.Use("c/UpdateHead.css");
        h.Use("c/UpdateRow.css");       // the arrow between the versions
        h.Open(Tag.Section); h.Class("card"u8); h.Class("ud-head"u8);
        if (_image is not null)
        {
            h.Open(Tag.Img); h.Class("ud-img"u8); h.Set(Attr.Src, _image); h.Set(Attr.Alt, ""); h.Set(Attr.Width, "128"); h.Set(Attr.Height, "128"); h.Close(Tag.Img);
        }
        else
        {
            h.Open(Tag.Span); h.Class("ud-sym"u8); h.Set(Attr.AriaHidden, "true"); Icon.Write(ref h, IconSprite.Has(Symbol) ? Symbol : Ic.Refresh); h.Close(Tag.Span);
        }
        h.Open(Tag.Div); h.Class("ud-hl"u8);
        h.Open(Tag.Div); h.Class("ud-name"u8); h.Text(name); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("ud-ver"u8);
        if (From is not null) { h.Text(From); h.Gap(); h.Open(Tag.Span); h.Class("ur-arrow"u8); h.Set(Attr.AriaHidden, "true"); h.Text("\u2192"); h.Close(Tag.Span); h.Gap(); }
        h.Open(Tag.B); h.Text(to); h.Close(Tag.B);
        if (Where is not null) { h.Text(" \u00b7 "); h.Text(Where); }
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("ud-tags"u8);
        UpdateTags.Write(ref h, Security, Restart);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        var pct = Math.Clamp(Percent ?? 0, 0, 100);
        h.Open(Tag.Div); h.Class("ud-ring"u8); if (RingState.Length > 0) h.Class(RingState); h.Class(Share[pct]);
        h.Open(Tag.Span); h.Class("ud-ring-in"u8);
        h.Open(Tag.B); h.Class("ud-pct"u8); h.Text(Percent is null ? "\u2013" : PartWords.PercentText[pct]); h.Close(Tag.B);
        h.Open(Tag.Span); h.Class("ud-eta"u8); h.Class("muted"u8); h.Text(RingText ?? ""); h.Close(Tag.Span);
        h.Close(Tag.Span);
        h.Close(Tag.Div);
        h.Close(Tag.Section);
    }
}
