namespace Base.Ui;

/// <summary>
/// A panel at the side (<c>sidePanel()</c> of 0.x, finance's coach): a page first. The address opens it (a page writes the panel when its address says so, <c>?panel=help</c> or a page of its own) and the close link is
/// the address without it, so it works without script. On a wide screen the panel is docked at the right and the page narrows beside it and stays usable; on a phone it is a full sheet over the page with a back arrow.
/// The page's content is written as usual; the panel is one more component on the page (it is fixed to the window, so where it stands in the tree does not matter), and the stylesheet narrows the shell by
/// <c>body:has(.side-panel)</c>, so no class on the body is needed. With script (<c>SidePanel.js</c>) it takes the focus when it opens and Escape follows the close link. A form in the body or the foot is a plain form.
/// </summary>
/// <param name="closeHref">The address that closes the panel: the page without the panel's query.</param>
/// <param name="body">What the panel holds.</param>
public sealed class SidePanel(string closeHref, params IComponent[] body) : IComponent, IMarksFrame
{
    PageMarks IMarksFrame.Marks => Held ? PageMarks.None : PageMarks.Panel;

    /// <summary>The title as a text key; or <see cref="Title"/> as text. A panel may have none (a coach): then <see cref="LabelKey"/> names it for a screen reader.</summary>
    public string? TitleKey { get; init; }
    public string? Title { get; init; }

    /// <summary>The name of a panel without a title, for a screen reader (a text key).</summary>
    public string? LabelKey { get; init; }

    /// <summary>What stands at the bottom, outside the scrolling body: a field and a send button of a plain form.</summary>
    public IComponent? Foot { get; init; }

    /// <summary>Holds the panel in its box instead of fixing it to the window and narrowing the page (for the catalogue, which shows it among other things). A page never sets it.</summary>
    public bool Held { get; init; }

    public void Write(ref Html h)
    {
        if (TitleKey is null && Title is null && LabelKey is null) throw new InvalidOperationException("A panel has a title or a label, or a screen reader cannot name it.");
        h.Use("c/SidePanel.js");
        h.Open(Tag.BPanel);
        h.Open(Tag.Aside); h.Class("side-panel"u8); if (Held) h.Class("held"u8); h.Set(Attr.Role, "complementary"); h.Set(Attr.Tabindex, "-1");
        if (TitleKey is not null || Title is not null) h.Set(Attr.AriaLabelledBy, "side-panel-title"); else h.AttrT(Attr.AriaLabel, LabelKey!);
        h.Open(Tag.Div); h.Class("side-panel-head"u8);
        CloseLink(ref h, "side-panel-back"u8, "common.back", Ic.Left);
        h.Open(Tag.H2); h.Class("side-panel-title"u8); h.Set(Attr.Id, "side-panel-title"); if (TitleKey is not null) h.T(TitleKey); else if (Title is not null) h.Text(Title); h.Close(Tag.H2);
        CloseLink(ref h, "side-panel-x"u8, "common.close", Ic.X);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("side-panel-body"u8);
        foreach (var c in body) c.Write(ref h);
        h.Close(Tag.Div);
        if (Foot is not null) { h.Open(Tag.Div); h.Class("side-panel-foot"u8); Foot.Write(ref h); h.Close(Tag.Div); }
        h.Close(Tag.Aside);
        h.Close(Tag.BPanel);
    }

    private void CloseLink(ref Html h, ReadOnlySpan<byte> cls, string labelKey, string icon)
    {
        h.Open(Tag.A); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8); h.Class(cls); h.Set(Attr.Href, closeHref); h.AttrT(Attr.AriaLabel, labelKey); h.AttrT(Attr.Title, labelKey);
        Icon.Write(ref h, icon);
        h.Close(Tag.A);
    }
}
