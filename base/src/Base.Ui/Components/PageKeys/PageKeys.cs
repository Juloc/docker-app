namespace Base.Ui;

/// <summary>
/// One keyboard shortcut of a page (<see cref="PageKeys"/>): the key, the words that say what it does, and what it presses: an address (<see cref="Go"/>) or a control of the page by its id (<see cref="Press"/>: its normal click, so a
/// dialog link opens its dialog). A key is one letter <c>a</c> to <c>z</c> or an arrow (<c>left</c>, <c>right</c>, <c>up</c>, <c>down</c>); <c>?</c> is the base's own (the list of keys).
/// </summary>
public readonly record struct Shortcut
{
    private Shortcut(string key, string textKey, string? href, string? control)
    {
        if (!IsKey(key)) throw new ArgumentException($"'{key}' is not a key of a page: one letter a to z, or left, right, up, down.", nameof(key));
        Key = key; TextKey = textKey; Href = href; Control = control;
    }

    public string Key { get; }
    public string TextKey { get; }
    public string? Href { get; }
    public string? Control { get; }

    /// <summary>The address of <see cref="Go"/> is a dialog page: the key opens it over the page, as <see cref="LinkButton.Dialog"/> does.</summary>
    public bool Dialog { get; init; }

    public static Shortcut Go(string key, string textKey, string href) => new(key, textKey, href, null);

    public static Shortcut Press(string key, string textKey, string controlId) =>
        new(key, textKey, null, controlId.Length > 0 ? controlId : throw new ArgumentException("The id of the control is empty.", nameof(controlId)));

    internal static bool IsKey(string key) => key is "left" or "right" or "up" or "down" || key is [>= 'a' and <= 'z'];

    /// <summary>The key as it is printed on a keyboard (<c>T</c>, an arrow).</summary>
    internal static string Cap(string key) => key switch { "left" => "←", "right" => "→", "up" => "↑", "down" => "↓", _ => key.ToUpperInvariant() };
}

/// <summary>
/// The keyboard shortcuts of a page (decision 950): the page names keys and what each presses, <c>PageKeys.js</c> presses it. It never acts while the person types or a dialog, sheet or menu is open, with Ctrl, Cmd or Alt held, on a
/// repeating key, or in a window of the desk that is not the active one. <c>?</c> opens the sheet <see cref="SheetId"/>, which lists the keys in words and holds the switch that turns single-key shortcuts off for this person
/// (WCAG 2.1.4). A page can also open that sheet from a menu (<see cref="Entry"/>). Without script nothing acts; the sheet still opens by its link. Write it once per page.
/// </summary>
public sealed class PageKeys(params Shortcut[] keys) : IComponent
{
    public const string SheetId = "page-keys";

    /// <summary>The person's setting; stored only when false.</summary>
    public const string Setting = "page_keys";

    /// <summary>The line of a menu that opens the list of keys.</summary>
    public static MenuItem Entry() => MenuItem.Link("keys.title", BottomSheet.Opener(SheetId), Ic.Keyboard);

    private static readonly Attr DataKey = Attr.Data("key"), DataPress = Attr.Data("press"), DataHelp = Attr.Data("help");

    public void Write(ref Html h)
    {
        for (var i = 0; i < keys.Length; i++)
            for (var j = 0; j < i; j++)
                if (keys[i].Key == keys[j].Key) throw new ArgumentException($"The key '{keys[i].Key}' is named twice.");
        h.Use("c/PageKeys.js"); h.Use("c/PageKeys.css");
        h.Open(Tag.BKeys); h.Flag(Attr.Hidden);
        foreach (var k in keys)
        {
            // an address is a real link the script clicks (so the address is checked as every address is, and a soft page change takes it); a control is named by its id
            h.Open(k.Href is null ? Tag.Span : Tag.A); h.Set(DataKey, k.Key);
            if (k.Href is not null) h.Set(Attr.Href, k.Href); else h.Set(DataPress, k.Control!);
            if (k is { Href: not null, Dialog: true }) { h.Use("c/DialogHost.js"); h.Flag(Attr.DataDialog); }
            h.Close(k.Href is null ? Tag.Span : Tag.A);
        }
        h.Open(Tag.A); h.Flag(DataHelp); h.Set(Attr.Href, BottomSheet.Opener(SheetId)); h.Close(Tag.A);
        h.Close(Tag.BKeys);
        new BottomSheet(SheetId, "keys.title", new Sheet(keys)).Write(ref h);
    }

    private sealed class Sheet(Shortcut[] keys) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Dl); h.Class("keys-list"u8);
            foreach (var k in keys) Line(ref h, Shortcut.Cap(k.Key), k.TextKey);
            Line(ref h, "?", "keys.help");
            h.Close(Tag.Dl);
            if (h.FormToken is null) return;        // nobody is signed in: nothing to keep
            Form.Begin(ref h, ShellFrame.PreferencesPath, "keys-switch");
            AutoSave.Mark(ref h, "");
            Hidden(ref h, Setting + "_form", "1");
            Hidden(ref h, "next", h.Here);
            h.Open(Tag.Label); h.Class("switch"u8); h.Class("reverse"u8);
            h.Open(Tag.Input); h.Set(Attr.Type, "checkbox"); h.Set(Attr.Role, "switch"); h.Set(Attr.NameOf, Setting); h.Set(Attr.Value, "1"); if (!h.KeysOff) h.Flag(Attr.Checked);
            h.Open(Tag.Span); h.Class("sw"u8); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("switch-text"u8); h.Open(Tag.Span); h.T("keys.switch"); h.Close(Tag.Span); h.Close(Tag.Span);
            h.Close(Tag.Label);
            AutoSave.Tail(ref h, small: true);
            h.Close(Tag.Form);
        }

        private static void Hidden(ref Html h, string name, string value)
        {
            h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value);
        }

        private static void Line(ref Html h, string cap, string textKey)
        {
            h.Open(Tag.Div); h.Class("keys-row"u8);
            h.Open(Tag.Dt); h.Open(Tag.Kbd); h.Text(cap); h.Close(Tag.Kbd); h.Close(Tag.Dt);
            h.Open(Tag.Dd); h.T(textKey); h.Close(Tag.Dd);
            h.Close(Tag.Div);
        }
    }
}
