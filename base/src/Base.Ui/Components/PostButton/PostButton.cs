namespace Base.Ui;

/// <summary>
/// A form of one button, for one item of a list (take back, resume, forget): a POST form with the session's token (SEC-04) whose button says what it does. It is the small form every row of a list needs, so a page
/// does not build a <see cref="Form"/> object with its children for each item. <see cref="Fields"/> travel with the post as hidden fields (which item, where to go back to); <see cref="Name"/> and <see cref="Value"/> are
/// posted by the button itself. A step that cannot be undone sets <see cref="ConfirmHref"/>: the button is then a link to the page that asks first (a <see cref="Confirm"/> page, DIALOG-01), and the post is that page's. Works
/// without script. Inside a list or a table, write it straight into the writer with the static <see cref="Write(ref Html, string, string, ButtonKind, string?, bool, ReadOnlySpan{ValueTuple{string, string}})"/> (or the one with a
/// fixed start, the id of the row and a fixed end for the address): no object and no string is made per item, so the cost does not grow with the list. Not for what <see cref="TickButton"/> or the switch of a table does: those are round
/// or a switch by their look; this is a text button. (<see cref="RowAction.Post"/> is the same form in the look of a row's action cell, with an address made from the id of the row.)
/// </summary>
public sealed class PostButton(string action, string labelKey) : IComponent
{
    public ButtonKind Kind { get; init; } = ButtonKind.Quiet;

    /// <summary>The small size of a list (<c>mini</c>); false for a button of full size.</summary>
    public bool Mini { get; init; } = true;

    public string? IconName { get; init; }
    public bool IconOnly { get; init; }

    /// <summary>Hidden fields that travel with the post.</summary>
    public (string Name, string Value)[] Fields { get; init; } = [];

    /// <summary>The button posts this name and value (which of several buttons of one list was pressed).</summary>
    public string? Name { get; init; }
    public string? Value { get; init; }

    /// <summary>The address of the page that asks first (a page of this server): the button becomes a link to it and nothing is posted from here.</summary>
    public string? ConfirmHref { get; init; }

    /// <summary>The purpose of the dangerous step this button posts to: the button is then the confirmation of that step (decision 465, <see cref="Form.Confirms"/>), so no page asks first. The button must name the action and the page show what it does.</summary>
    public string? Confirms { get; init; }

    /// <summary>The answer opens in a new tab: the form gets <c>target="_blank"</c> and <c>rel="noopener noreferrer"</c> (the link of <see cref="ConfirmHref"/> too). For a post whose answer is another place (the preview of a page, a one-time link). Works without script.</summary>
    public bool NewTab { get; init; }

    /// <summary>Words of a person or an app instead of the text key (written encoded, SEC-05): the buttons of a notification.</summary>
    internal string? Text { get; init; }

    /// <summary>A round icon key on a phone (the words stay for a screen reader and as its tooltip), a key with words on a computer (<c>phone-round</c>, the rows of an updates page).</summary>
    internal bool PhoneRound { get; init; }

    /// <summary>The words of the tooltip and of a screen reader when they say more than the label.</summary>
    internal string? TitleKey { get; init; }

    /// <summary>A shorter label a narrow list shows in place of the words (<c>ur-cut</c> beside <c>ur-full</c>, UpdateRow.css); the full words stay the tooltip and what a screen reader hears.</summary>
    internal string? ShortKey { get; init; }

    public void Write(ref Html h)
    {
        if (ConfirmHref is not null) { Link(ref h, ConfirmHref, labelKey, Kind, Mini, IconName, IconOnly, NewTab); return; }
        Form.Begin(ref h, action, "", newTab: NewTab);
        if (Confirms is { } purpose) Form.WriteConfirms(ref h, purpose);
        foreach (var f in Fields) Hidden(ref h, f.Name, f.Value);
        Button(ref h, labelKey, Kind, Mini, IconName, IconOnly, Name, Value, PhoneRound, TitleKey, ShortKey, Text);
        h.Close(Tag.Form);
    }

    /// <summary>The same as a line of a menu (<c>menu-item</c>): a menu holds lines, not buttons (the page's "..." menu).</summary>
    internal void WriteAsMenuItem(ref Html h)
    {
        if (ConfirmHref is not null)
        {
            h.Open(Tag.A); ButtonLook.MenuClasses(ref h, Kind); h.Set(Attr.Href, ConfirmHref); if (NewTab) h.NewTab();
            ButtonLook.MenuInside(ref h, labelKey, IconName, null);
            h.Close(Tag.A);
            return;
        }
        Form.Begin(ref h, action, "", newTab: NewTab);
        if (Confirms is { } purpose) Form.WriteConfirms(ref h, purpose);
        foreach (var f in Fields) Hidden(ref h, f.Name, f.Value);
        h.Open(Tag.Button); ButtonLook.MenuClasses(ref h, Kind); h.Set(Attr.Type, "submit");
        if (Name is not null) { h.Set(Attr.NameOf, Name); h.Set(Attr.Value, Value ?? ""); }
        ButtonLook.MenuInside(ref h, labelKey, IconName, null);
        h.Close(Tag.Button);
        h.Close(Tag.Form);
    }

    /// <summary>Straight into the writer, for an item of a list: the form to <paramref name="action"/>, the hidden <paramref name="fields"/> and the button.</summary>
    public static void Write(ref Html h, string action, string labelKey, ButtonKind kind = ButtonKind.Quiet, string? icon = null, bool iconOnly = false, params ReadOnlySpan<(string Name, string Value)> fields)
    {
        Form.Begin(ref h, action, "");
        foreach (var f in fields) Hidden(ref h, f.Name, f.Value);
        Button(ref h, labelKey, kind, true, icon, iconOnly, null, null);
        h.Close(Tag.Form);
    }

    /// <summary>The same with an address made of a fixed start, the id of the item and a fixed end (<c>/items/</c>, the id, <c>/take-back</c>), written without building a string.</summary>
    public static void Write(ref Html h, string start, Guid id, string end, string labelKey, ButtonKind kind = ButtonKind.Quiet, string? icon = null, bool iconOnly = false, params ReadOnlySpan<(string Name, string Value)> fields)
    {
        Form.Begin(ref h, "", start, id, end);
        foreach (var f in fields) Hidden(ref h, f.Name, f.Value);
        Button(ref h, labelKey, kind, true, icon, iconOnly, null, null);
        h.Close(Tag.Form);
    }

    /// <summary>Like <see cref="Write(ref Html, string, string, ButtonKind, string?, bool, ReadOnlySpan{ValueTuple{string, string}})"/> for a step that is confirmed by the button itself (<see cref="Confirms"/>).</summary>
    public static void WriteConfirming(ref Html h, string purpose, string action, string labelKey, ButtonKind kind = ButtonKind.Quiet, string? icon = null, bool iconOnly = false, params ReadOnlySpan<(string Name, string Value)> fields)
    {
        Form.Begin(ref h, action, "");
        Form.WriteConfirms(ref h, purpose);
        foreach (var f in fields) Hidden(ref h, f.Name, f.Value);
        Button(ref h, labelKey, kind, true, icon, iconOnly, null, null);
        h.Close(Tag.Form);
    }

    /// <summary>The same for the address of an item of a list (a fixed start, the id, a fixed end).</summary>
    public static void WriteConfirming(ref Html h, string purpose, string start, Guid id, string end, string labelKey, ButtonKind kind = ButtonKind.Quiet, string? icon = null, bool iconOnly = false, params ReadOnlySpan<(string Name, string Value)> fields)
    {
        Form.Begin(ref h, "", start, id, end);
        Form.WriteConfirms(ref h, purpose);
        foreach (var f in fields) Hidden(ref h, f.Name, f.Value);
        Button(ref h, labelKey, kind, true, icon, iconOnly, null, null);
        h.Close(Tag.Form);
    }

    private static void Hidden(ref Html h, string name, string value)
    {
        h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value);
    }

    private static void Button(ref Html h, string labelKey, ButtonKind kind, bool mini, string? icon, bool iconOnly, string? name, string? value, bool phoneRound = false, string? titleKey = null, string? shortKey = null, string? text = null)
    {
        h.Open(Tag.Button); ButtonLook.Classes(ref h, kind, iconOnly, false); if (mini) h.Class("sm"u8);
        if (phoneRound) h.Class("phone-round"u8);
        if (!iconOnly && (phoneRound || titleKey is not null || shortKey is not null)) { h.AttrT(Attr.AriaLabel, titleKey ?? labelKey); h.AttrT(Attr.Title, titleKey ?? labelKey); }
        h.Set(Attr.Type, "submit");
        if (name is not null) { h.Set(Attr.NameOf, name); h.Set(Attr.Value, value ?? ""); }
        if (text is not null) { if (icon is not null) Icon.Write(ref h, icon); h.Text(text); }
        else
        {
            ButtonLook.Content(ref h, labelKey, icon, iconOnly);
            if (shortKey is null) ButtonLook.Inside(ref h, labelKey, icon, iconOnly);
            else
            {
                if (icon is not null) Icon.Write(ref h, icon);
                h.Open(Tag.Span); h.Class("ur-full"u8); h.T(labelKey); h.Close(Tag.Span);
                h.Open(Tag.Span); h.Class("ur-cut"u8); h.T(shortKey); h.Close(Tag.Span);
            }
        }
        h.Close(Tag.Button);
    }

    private static void Link(ref Html h, string href, string labelKey, ButtonKind kind, bool mini, string? icon, bool iconOnly, bool newTab)
    {
        h.Open(Tag.A); ButtonLook.Classes(ref h, kind, iconOnly, false); if (mini) h.Class("sm"u8); h.Set(Attr.Href, href); if (newTab) h.NewTab();
        ButtonLook.Content(ref h, labelKey, icon, iconOnly);
        ButtonLook.Inside(ref h, labelKey, icon, iconOnly);
        h.Close(Tag.A);
    }
}
