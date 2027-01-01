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

    // what the element's script reads: the same for every form, written after the element's classes
    private static void Data(ref Html h)
    {
        h.Use("c/Copy.js");
        h.Set(DataIcons, h.Icons.File);
        if (h.Icons.Filled) h.Set(DataPack, "filled");
        h.AttrT(DataDone, "copy.done"); h.AttrT(DataFailed, "copy.failed");
    }

    /// <summary>The small key of a row of a <see cref="SplitList"/> (<see cref="SplitRow.Copy"/>): the code and the copy sign, one press on either copies. The caller checked the text (<see cref="SplitRow.Copyable"/>).</summary>
    internal static void RowKey(ref Html h, string code, bool third)
    {
        h.Open(Tag.BCopy); h.Class("split-code"u8); if (third) h.Class("middle"u8);
        Data(ref h);
        h.Open(Tag.Code); h.Class("copy-text"u8); h.Set(Attr.AriaHidden, "true"); h.Text(code); h.Close(Tag.Code);
        h.Open(Tag.Button); h.Class("copy-btn"u8); h.Set(Attr.Type, "button");
        h.AttrT(Attr.AriaLabel, "split.copy_code", [("code", code)]); h.AttrT(Attr.Title, "split.copy_code", [("code", code)]);
        Icon.WriteSmall(ref h, Ic.Copy);
        h.Close(Tag.Button);
        h.Close(Tag.BCopy);
    }

    public void Write(ref Html h)
    {
        var wide = PartForms.Of(Form, h.Forms.Copy) == PartForm.B;
        h.Open(Tag.BCopy); h.Class("copy"u8); if (wide) h.Class("f-b"u8);
        Data(ref h);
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
