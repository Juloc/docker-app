namespace Base.Ui;

public enum MenuKind { Link, Post, Separator, Heading, Submit }

/// <summary>
/// One line of a <see cref="Menu"/>: a link, a button that posts (a small form), a line between groups, or a heading. Make them with <see cref="Link"/>, <see cref="Post"/>, <see cref="Separator"/> and <see cref="Heading"/>.
/// </summary>
public readonly record struct MenuItem(MenuKind Kind, string? TextKey = null, string? Target = null, string? IconName = null, bool Danger = false, bool Current = false, string? Text = null, (string Name, string Value)[]? Fields = null, bool Dialog = false, bool Disabled = false, string? Needs = null, string? If = null, string? Unless = null, bool InRow = false, string? FormId = null, string? Name = null, string? Value = null, bool NewTab = false)
{
    /// <summary>A link only: the same as <see cref="LinkButton.InDesk"/> (decision 1049). Default false.</summary>
    public bool InDesk { get; init; }

    /// <summary>A link that saves a file (the server answers with an attachment): the browser's own <c>download</c> attribute, so no loading bar starts for it (decision 1176). Never for a file that opens in the browser.</summary>
    public bool Download { get; init; }

    /// <summary>The key of <see cref="PageKeys"/> that presses this entry's action, shown at its end on a computer (decision 950); not written where the person turned the keys off.</summary>
    public string? Key { get; init; }

    /// <summary>In the menu of a table's row (<see cref="TableMenu{TRow}.Flags"/>): the entry stands only in a row that has this word.</summary>
    public MenuItem Only(string flag) => this with { If = flag };

    /// <summary>In the menu of a table's row: the entry stands only in a row that does not have this word.</summary>
    public MenuItem Not(string flag) => this with { Unless = flag };

    /// <summary>In the menu of a table's row: the entry also stands as an icon in the row itself, where the table is wide enough (<see cref="TableMenu{TRow}.KeepColumn"/>). It needs an icon.</summary>
    public MenuItem Icon() => this with { InRow = true };

    /// <summary>A link. <paramref name="current"/> marks the choice the page is on (a check mark and <c>aria-current</c>); <paramref name="text"/> is words from data and is used when no key is given.</summary>
    public static MenuItem Link(string? textKey, string href, string? icon = null, bool danger = false, bool current = false, string? text = null, bool dialog = false) =>
        new(MenuKind.Link, textKey, href, icon, danger, current, text, null, dialog);

    /// <summary>A button that posts to <paramref name="action"/> (with the session's token), with the given hidden fields.</summary>
    public static MenuItem Post(string textKey, string action, string? icon = null, bool danger = false, params (string Name, string Value)[] fields) =>
        new(MenuKind.Post, textKey, action, icon, danger, false, null, fields);

    /// <summary>
    /// A button that sends a form standing elsewhere on the page (<paramref name="formId"/>, the browser's own <c>form</c> attribute) with its own <paramref name="name"/> and <paramref name="value"/>: several lines share one form, so a list of a hundred rows does not
    /// carry a form with its hidden fields for every line of every menu. <see cref="EpisodeCard.MenuItems"/> gives its own form's id to a line without one.
    /// </summary>
    public static MenuItem Submit(string textKey, string name, string value, string? icon = null, string? formId = null, bool danger = false) =>
        new(MenuKind.Submit, textKey, null, icon, danger, FormId: formId, Name: name, Value: value);

    /// <summary>The same line when it cannot be used now (decision 810): faded, no tap; a link loses its address, a post button is <c>disabled</c>.</summary>
    public MenuItem Off() => this with { Disabled = true };

    public static MenuItem Separator() => new(MenuKind.Separator);
    public static MenuItem Heading(string textKey) => new(MenuKind.Heading, textKey);
}

/// <summary>
/// A small menu at a button (<c>openMenu()</c> of 0.x), made of the browser's own <c>&lt;details&gt;</c>: the button opens it and closes it again, by mouse, touch and keyboard, with no script. Tab moves through the
/// entries. It is no ARIA menu (no arrow keys): it is a list of links and buttons, which every screen reader and keyboard handles. It opens under the button, at its right edge (<see cref="AlignStart"/>: at its left),
/// so a button at the left of a phone does not push it off the screen. Script is not needed; with it (<c>Menu.js</c>, a <c>&lt;b-menu&gt;</c> around the <c>details</c>) the menu also closes on a press outside, on Escape and when focus leaves it.
/// </summary>
public sealed class Menu(string labelKey, params MenuItem[] items) : IComponent
{
    public string IconName { get; init; } = Ic.More;
    public ButtonKind Kind { get; init; } = ButtonKind.Quiet;
    public bool AlignStart { get; init; }

    /// <summary>The key shows its words beside the icon ("More"), for a key that stands in a row of labelled keys; false (the default): the icon alone, the words for a screen reader.</summary>
    public bool ShowLabel { get; init; }

    /// <summary>What the menu belongs to (the name of the row): on a phone, where the menu of a row is a sheet, it stands as the first line, so the sheet says whose it is. Words of the data, written escaped; null for none.</summary>
    public string? RowName { get; init; }

    /// <summary>The size or look of the button that opens the menu, as classes of the button (<c>tbl</c> in a row of a table, <c>dot chrome</c> on the desk); null: the normal size.</summary>
    public string? KeyClasses { get; internal set; }

    /// <summary>A class for a box round each entry, by its place (null: none): <see cref="RowKeys"/> leaves out of its "⋯" what stands as a key at the row's width.</summary>
    internal string?[]? LineClasses { get; init; }

    /// <summary>The entries, for a frame that shows them in another place (a page's toolbar on a phone: they move into the top bar's one "⋮").</summary>
    internal MenuItem[] Entries => items;

    public void Write(ref Html h)
    {
        h.Use("c/Menu.js");
        h.Use("c/PointerMenu.js");          // whatever has a "⋯" opens it at the pointer too (decision 1179)
        h.Open(Tag.BMenu);
        Begin(ref h, AlignStart);
        h.Open(Tag.Summary); ButtonLook.Classes(ref h, Kind, iconOnly: !ShowLabel, wide: false); if (KeyClasses is not null) h.Class(KeyClasses);
        if (!ShowLabel) { h.AttrT(Attr.AriaLabel, labelKey); h.AttrT(Attr.Title, labelKey); }
        if (KeyClasses is null) Icon.Write(ref h, IconName); else Icon.WriteSmall(ref h, IconName);      // the normal key draws 20 px, the keys of a row or the desk less
        if (ShowLabel) { h.Open(Tag.Span); h.T(labelKey); h.Close(Tag.Span); }
        h.Close(Tag.Summary);
        h.Open(Tag.Div); h.Class("menu"u8);
        if (RowName is not null) { h.Open(Tag.Div); h.Class("menu-label"u8); h.Class("menu-row-name"u8); h.Text(RowName); h.Close(Tag.Div); }
        if (LineClasses is null) Lines(ref h, items);
        else
            for (var i = 0; i < items.Length; i++)
            {
                if (LineClasses[i] is { } at) { h.Open(Tag.Div); h.Class("rks-at"u8); h.Class(at); }
                Lines(ref h, [items[i]]);
                if (LineClasses[i] is not null) h.Close(Tag.Div);
            }
        h.Close(Tag.Div);
        h.Close(Tag.Details);
        h.Close(Tag.BMenu);
    }

    /// <summary>Opens the <c>details</c> of a menu (for a part that has its own button: the name of the period stepper).</summary>
    internal static void Begin(ref Html h, bool alignStart)
    {
        h.Open(Tag.Details); h.Class("menu-wrap"u8); if (alignStart) h.Class("start"u8);
    }

    /// <summary>The panel with the entries.</summary>
    internal static void Items(ref Html h, MenuItem[] items)
    {
        h.Open(Tag.Div); h.Class("menu"u8);
        Lines(ref h, items);
        h.Close(Tag.Div);
    }

    /// <summary>
    /// The empty group a page's script fills with its own lines of the head's "⋮" (<c>PageBody.HeadMenuSlot</c>, <c>HeadLines.js</c>): hidden until <c>window.baseHeadMenu.set</c> gives it lines. It carries the icon file, as a table does,
    /// so the script draws icons the way the server does. Written only when the page asked; without script it stays hidden.
    /// </summary>
    internal static void ScriptGroup(ref Html h)
    {
        h.Use("c/HeadLines.js");
        h.Open(Tag.BHeadLines); h.Class("menu-group"u8); h.Flag(DataScriptLines); h.Flag(Attr.Hidden);
        h.Set(DataIcons, h.Icons.File); if (h.Icons.Filled) h.Set(DataPack, "filled");
        h.Close(Tag.BHeadLines);
    }

    private static readonly Attr DataScriptLines = Attr.Data("script-lines"), DataIcons = Attr.Data("icons"), DataPack = Attr.Data("pack");

    /// <summary>The lines alone, with no panel round them (the bar's "⋮" has a panel of its own and starts with the page's lines).</summary>
    internal static void Lines(ref Html h, MenuItem[] items)
    {
        for (var i = 0; i < items.Length; i++)
        {
            ref readonly var it = ref items[i];
            if (it.Needs is { } needs && !FilePick.Offers(ref h, needs)) continue;      // a line the app has no use for here (the save in Files without a connection) is not written
            switch (it.Kind)
            {
                case MenuKind.Separator: h.Open(Tag.Div); h.Class("menu-sep"u8); h.Set(Attr.Role, "separator"); h.Close(Tag.Div); break;
                case MenuKind.Heading: h.Open(Tag.Div); h.Class("menu-label"u8); h.T(it.TextKey!); h.Close(Tag.Div); break;
                case MenuKind.Link:
                    h.Open(Tag.A); Look(ref h, it); Row(ref h, it); if (it.Disabled) h.Set(Attr.AriaDisabled, "true"); else h.Set(Attr.Href, it.Target!); if (it.Dialog && !it.Disabled) { h.Use("c/DialogHost.js"); h.Flag(Attr.DataDialog); } if (it.Current) h.Set(Attr.AriaCurrent, "true"); if (it.Download && !it.Disabled) h.Flag(Attr.Download); if (it.NewTab && !it.Disabled) h.NewTab(); if (it.InDesk && !it.Disabled) DeskLink.Mark(ref h);
                    Inside(ref h, it);
                    h.Close(Tag.A);
                    break;
                case MenuKind.Submit:
                    h.Open(Tag.Button); Look(ref h, it); Row(ref h, it); h.Set(Attr.Type, "submit"); if (it.FormId is not null) h.Set(Attr.FormId, it.FormId); h.Set(Attr.NameOf, it.Name!); h.Set(Attr.Value, it.Value ?? ""); if (it.Disabled) h.Flag(Attr.Disabled);
                    Inside(ref h, it);
                    h.Close(Tag.Button);
                    break;
                default:
                    Form.Begin(ref h, it.Target!, "");
                    if (it.Fields is { } fields) for (var f = 0; f < fields.Length; f++) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, fields[f].Name); h.Set(Attr.Value, fields[f].Value); }
                    h.Open(Tag.Button); Look(ref h, it); Row(ref h, it); h.Set(Attr.Type, "submit"); if (it.Disabled) h.Flag(Attr.Disabled);
                    Inside(ref h, it);
                    h.Close(Tag.Button);
                    h.Close(Tag.Form);
                    break;
            }
        }
    }

    private static readonly Attr DataIf = Attr.Data("if"), DataUnless = Attr.Data("unless"), DataInRow = Attr.Data("inrow");

    // what the table's script reads on an entry of a row menu
    private static void Row(ref Html h, in MenuItem it)
    {
        if (it.If is { } only) h.Set(DataIf, only);
        if (it.Unless is { } not) h.Set(DataUnless, not);
        if (it.InRow) h.Flag(DataInRow);
    }

    private static void Look(ref Html h, in MenuItem it) { h.Class("menu-item"u8); if (it.Danger) h.Class("danger"u8); }

    private static void Inside(ref Html h, in MenuItem it)
    {
        if (it.IconName is not null) Icon.WriteSmall(ref h, it.IconName);
        h.Open(Tag.Span); h.Class("grow"u8); PartWords.Put(ref h, it.TextKey, it.Text); h.Close(Tag.Span);
        if (it.Key is { } key && !h.KeysOff) { h.Use("c/PageKeys.css"); h.Open(Tag.Kbd); h.Class("menu-key"u8); h.Set(Attr.AriaHidden, "true"); h.Text(Shortcut.Cap(key)); h.Close(Tag.Kbd); }
        if (it.Current) Icon.WriteSmall(ref h, Ic.Check);
    }
}
