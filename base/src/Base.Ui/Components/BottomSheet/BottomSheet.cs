namespace Base.Ui;

/// <summary>
/// A sheet over its page that a link opens by the address, <c>#&lt;id&gt;</c> (decision 732; Todo's quick-add sheet taken into the base). The sheet is written into the page and hidden; <c>:target</c> shows it over the page (kit.css): a scrim that is a link back to <c>#</c>,
/// the page's own scroll locked by <c>:has</c>, and the card rising from the bottom edge on a phone (above the pill, with room for the safe area) or centred like a <c>.sheet</c> on a wide window. So it works WITHOUT script (PAGE-01): the opener is a plain link,
/// the content is a plain form. With script (<c>BottomSheet.js</c>) Escape closes it, the focus goes into it within the opener's tap (so a phone shows its keyboard at once) and back to the link that opened it, the page keeps its scroll place, and a form of <see cref="Swap"/> inside it closes it after a good post.
/// Open it with <see cref="Opener"/>, <see cref="AddBar"/> or any <c>a href="#id"</c>.
/// </summary>
/// <param name="id">The id of the sheet and the fragment of its address: 1 to 40 characters of a-z, 0-9, dash, underscore (no dot, so the address is a valid fragment of a selector).</param>
/// <param name="titleKey">The text key of the sheet's title (read by a screen reader as its name, shown in its head).</param>
/// <param name="content">What stands in the body of the sheet (a form, a list).</param>
public sealed class BottomSheet(string id, string titleKey, params IComponent[] content) : IComponent
{
    /// <summary>A title of the data ("Filter · Anime", the name of the list) written escaped in place of the text <c>titleKey</c>.</summary>
    public string? TitleText { get; init; }

    /// <summary>Whether a value may be the id of a sheet.</summary>
    public static bool IsId(string value) => value.Length is > 0 and <= 40 && value.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '_');

    /// <summary>The address that opens the sheet with this id.</summary>
    public static string Opener(string id) => IsId(id) ? "#" + id : throw new ArgumentException("A sheet id is 1 to 40 characters of a-z, 0-9, dash, underscore.", nameof(id));

    public void Write(ref Html h)
    {
        if (!IsId(id)) throw new ArgumentException("A sheet id is 1 to 40 characters of a-z, 0-9, dash, underscore.", nameof(id));
        h.Use("c/BottomSheet.js");
        h.Open(Tag.BSheet); h.Class("quick-sheet"u8); h.Set(Attr.Id, id); h.Set(Attr.Role, "dialog"); h.Set(Attr.AriaLabelledBy, id + "-title");
        h.Open(Tag.A); h.Class("qa-scrim"u8); h.Set(Attr.Href, "#"); h.AttrT(Attr.AriaLabel, "common.close"); h.Set(Attr.Tabindex, "-1"); h.Close(Tag.A);
        h.Open(Tag.Div); h.Class("qa-card"u8); h.Set(Attr.Tabindex, "-1");
        h.Open(Tag.Div); h.Class("sheet-head"u8);
        h.Open(Tag.H2); h.Class("sheet-title"u8); h.Set(Attr.Id, id + "-title"); if (TitleText is not null) h.Text(TitleText); else h.T(titleKey); h.Close(Tag.H2);
        new LinkButton("#", "common.close", ButtonKind.Quiet) { IconName = Ic.X, IconOnly = true }.Write(ref h);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("sheet-body"u8);
        foreach (var c in content) c.Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.BSheet);
    }
}
