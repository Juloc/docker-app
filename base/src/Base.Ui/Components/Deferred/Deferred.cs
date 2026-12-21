namespace Base.Ui;

/// <summary>
/// A part of a page that arrives right after the page (PERF-01, PERF-02, design 5.2): what costs a count or a call the page itself must not make (the numbers above a list). The page
/// writes a skeleton of a FIXED height, so nothing moves when the part comes (SHELL-02); with script the element fetches <paramref name="address"/> at once and puts the part in the skeleton's
/// place, and a failure keeps the room and offers "Try again". Without script the part's room holds a quiet card with one line and a plain link to the part's address (PAGE-01). The address is a <see cref="Part"/> of this server.
/// </summary>
/// <param name="address">The path of the part, which is a <see cref="Part"/> (or any page of this server that answers the fragment).</param>
/// <param name="height">The height of the skeleton in px: a multiple of 40 from 40 to 3200 (a class of the stylesheet; a page may not write a style, SEC-02). It is the height of the part on a wide screen.</param>
/// <param name="phoneHeight">The height under 600 px, when the part is taller or shorter there; else the same.</param>
public sealed class Deferred(string address, int height, int? phoneHeight = null) : IComponent
{
    public const int Step = 40, Min = 40, Max = 3200;

    /// <summary>Whether a skeleton may have this height: a multiple of 40 from 40 to 3200.</summary>
    public static bool IsHeight(int px) => px is >= Min and <= Max && px % Step == 0;

    /// <summary>Files of the look that the part will need once it has arrived and that the page has not used itself (a part with a scripted element in it).</summary>
    public IReadOnlyList<string> Uses { get; init; } = [];

    private static readonly Attr Src = Attr.UrlOf("data-src"), Failed = Attr.Data("failed"), Retry = Attr.Data("retry"), DataIcons = Attr.Data("icons"), DataPack = Attr.Data("pack");

    public void Write(ref Html h)
    {
        if (!IsHeight(height) || (phoneHeight is { } p && !IsHeight(p))) throw new ArgumentOutOfRangeException(nameof(height), "A skeleton is a multiple of 40 px from 40 to 3200.");
        h.Use("c/Deferred.js");
        foreach (var file in Uses) h.Use(file);
        h.Open(Tag.BDeferred); h.Set(Src, address); h.Set(DataIcons, h.Icons.File); if (h.Icons.Filled) h.Set(DataPack, "filled"); h.AttrT(Failed, "deferred.failed"); h.AttrT(Retry, "deferred.retry");
        h.Open(Tag.Div); h.Class("deferred-box"u8); h.Class("dh-" + height);
        if (phoneHeight is { } phone && phone != height) h.Class("dhp-" + phone);
        h.Open(Tag.Span); h.Class("skeleton"u8); h.Class("title"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("skeleton"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("skeleton"u8); h.Class("short"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Span);
        h.Close(Tag.Div);
        // without script nothing fetches the part: the browser draws this quiet card of the same height, with one line and the plain link, instead of the skeleton (and Deferred.css hides the box)
        h.Open(Tag.Noscript);
        h.Open(Tag.Div); h.Class("deferred-hold"u8); h.Class("dh-" + height);
        if (phoneHeight is { } held && held != height) h.Class("dhp-" + held);
        h.Open(Tag.P); h.Class("deferred-note"u8); h.T("deferred.needs_script"); h.Close(Tag.P);
        h.Open(Tag.A); h.Class("deferred-link"u8); h.Set(Attr.Href, address); h.T("deferred.open"); h.Close(Tag.A);
        h.Close(Tag.Div);
        h.Close(Tag.Noscript);
        h.Close(Tag.BDeferred);
    }
}
