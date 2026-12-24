namespace Base.Ui;

/// <summary>
/// A text with a button that copies it (<c>copyText()</c> of 0.x): a key, a link, an address. The text is always in the page and selectable with one press (<c>user-select: all</c>), so without script a person selects and copies it by hand; with script
/// (<c>&lt;b-copy&gt;</c>, Copy.js) a button appears at its right that copies it and says so ("Copied") in place, and when copying is not allowed it selects the text instead. The text is shown as it is, never altered (a long address, a text with a "/", breaks at / . - _ by a <c>wbr</c>, which adds no character to what is copied); it is encoded like any text. Two forms (decision 984, <see cref="PartForms.Copy"/>):
/// A (the default) a round set-in field with a round key in it; B the text in a box and under it a key with its word at full width.
/// </summary>
/// <param name="text">What is shown and copied.</param>
/// <param name="labelKey">What the button is called for a screen reader and as its title (a text key).</param>
public sealed class CopyText(string text, string labelKey = "copy.label") : IComponent
{
    private static readonly Attr DataIcons = Attr.Data("icons"), DataPack = Attr.Data("pack"), DataDone = Attr.Data("done"), DataFailed = Attr.Data("failed");

    /// <summary>The form of this part: <see cref="PartForm.App"/> (the default) is what <see cref="Look.Forms"/> says.</summary>
    public PartForm Form { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/Copy.js");
        var wide = PartForms.Of(Form, h.Forms.Copy) == PartForm.B;
        h.Open(Tag.BCopy); h.Class("copy"u8); if (wide) h.Class("f-b"u8); h.Set(DataIcons, h.Icons.File);
        if (h.Icons.Filled) h.Set(DataPack, "filled");
        h.AttrT(DataDone, "copy.done"); h.AttrT(DataFailed, "copy.failed");
        h.Open(Tag.Code); h.Class("secret"u8); h.Class("copy-text"u8); if (text.Contains('/')) AddressText.Broken(ref h, text, "/.-_"); else h.Text(text);      // a long address breaks at these, inside a word only when a piece is longer than the line; a key is one run
        h.Close(Tag.Code);
        // the button works only with script (Copy.js): the stylesheet draws it from the first paint with script and not without (decision 878)
        h.Open(Tag.Button);
        if (wide) { ButtonLook.Classes(ref h, ButtonKind.Primary, false, true); }
        else ButtonLook.Classes(ref h, ButtonKind.Tonal, true, false);
        h.Class("copy-btn"u8);
        h.Set(Attr.Type, "button");
        if (!wide) h.AttrT(Attr.AriaLabel, labelKey);      // form B says its words itself, and then "Copied"
        h.AttrT(Attr.Title, labelKey);
        Icon.Write(ref h, Ic.Copy);
        if (wide) { h.Open(Tag.Span); h.T(labelKey); h.Close(Tag.Span); }
        h.Close(Tag.Button);
        h.Close(Tag.BCopy);
    }
}
