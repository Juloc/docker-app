namespace Base.Ui;

/// <summary>
/// A switch that saves with the press, without script: a small form whose button looks like a switch (<c>role="switch"</c>, <c>aria-checked</c>) and posts <c>active=1</c> or <c>0</c>, the opposite of what it shows, and <c>next</c>, the page to go back to. It is the
/// switch of a table's rows and groups (<see cref="TableActive{TRow}"/>, <see cref="TableSwitch"/>), for the head of a <see cref="FoldCard"/> or of a page. <see cref="Key"/> gives it its word and the plate of a key, for a row of keys.
/// </summary>
public sealed class PostSwitch(string action, bool on, string labelKey, string? next = null) : IComponent
{
    /// <summary>The switch stands on a key beside its word (the keys of a page's head); alone it has the word only for a screen reader and as its tooltip.</summary>
    public bool Key { get; init; }

    public void Write(ref Html h)
    {
        Form.Begin(ref h, action, "");
        if (next is not null) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, "next"); h.Set(Attr.Value, next); }
        Button(ref h, on, labelKey, Key, tip: true);
        h.Close(Tag.Form);
    }

    /// <summary>The button of the switch, inside a form of the caller.</summary>
    internal static void Button(ref Html h, bool on, string labelKey, bool key = false, bool tip = false)
    {
        h.Open(Tag.Button); h.Class("switch"u8);
        if (key) { h.Class("key"u8); ButtonLook.Classes(ref h, ButtonKind.Neutral, iconOnly: false, wide: false); }
        else { h.Class("t-switch"u8); h.Class("t-switch-btn"u8); }
        h.Set(Attr.Type, "submit"); h.Set(Attr.NameOf, "active"); h.Set(Attr.Value, on ? "0" : "1"); h.Set(Attr.Role, "switch"); h.Set(Attr.AriaChecked, on ? "true" : "false");
        if (!key) { h.AttrT(Attr.AriaLabel, labelKey); if (tip) h.AttrT(Attr.Title, labelKey); }
        h.Open(Tag.Span); h.Class("sw"u8); h.Close(Tag.Span);
        if (key) { h.Open(Tag.Span); h.T(labelKey); h.Close(Tag.Span); }
        h.Close(Tag.Button);
    }
}
