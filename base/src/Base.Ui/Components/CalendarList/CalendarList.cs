using System.Globalization;

namespace Base.Ui;

/// <summary>
/// The colour of a calendar (decision 910): one of the ten category colours (0 to 9), or a free colour of data, such as the one Google gives its calendar. A free colour is drawn with the presentation attributes of an SVG
/// (<c>fill</c>, <c>stroke</c>), never with a <c>style</c> attribute, which the page's policy forbids (SEC-02). <c>default</c> is category 0.
/// </summary>
public readonly record struct CalendarColour
{
    private CalendarColour(int category, string? hex) { Index = category; Hex = hex; }

    /// <summary>The category, when <see cref="Hex"/> is null.</summary>
    public int Index { get; }

    /// <summary>The free colour as <c>#rrggbb</c>, lower case; null for a category colour.</summary>
    public string? Hex { get; }

    public static CalendarColour Category(int index) => new(index is >= 0 and <= 9 ? index : 0, null);

    /// <summary>A colour of data. Only <c>#rrggbb</c> is taken; anything else (null, a name, a short form) is the category <paramref name="fallback"/>.</summary>
    public static CalendarColour Free(string? hex, int fallback = 0) =>
        hex is { Length: 7 } && hex[0] == '#' && hex.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0 ? new(0, hex.ToLowerInvariant()) : Category(fallback);

    /// <summary>The colour of the tick on a filled box of a free colour: dark or white, whichever reads better (the relative luminance of WCAG; 0.179 is where the two contrasts are equal).</summary>
    internal static string Ink(string hex)
    {
        static double Channel(string hex, int at)
        {
            var c = int.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(hex, 1) + 0.7152 * Channel(hex, 3) + 0.0722 * Channel(hex, 5) > 0.179 ? "#14202c" : "#ffffff";
    }
}

/// <summary>
/// One calendar of a <see cref="CalendarList"/>. It is either a small form that posts to <see cref="Action"/> (with the session's token, the <see cref="Fields"/> and <c>on=true|false</c>, read with <see cref="CalendarList.Wanted"/>)
/// or a link to <see cref="Href"/>; exactly one of the two is given.
/// </summary>
/// <param name="Key">A name of the row that stays the same between two loads: a-z, 0-9, dot, dash, underscore.</param>
/// <param name="Name">The calendar's name (data).</param>
/// <param name="On">Whether it is shown.</param>
public sealed record CalendarRow(string Key, string Name, bool On, CalendarColour Colour)
{
    public string? Action { get; init; }
    public (string Name, string Value)[] Fields { get; init; } = [];
    public string? Href { get; init; }

    /// <summary>A small danger mark at the end of the row, with these words as its tooltip and for a screen reader ("no longer read"); null for none.</summary>
    public string? Mark { get; init; }

    /// <summary>What a right click, a long press or the Menu key on the row opens; null: the settings alone (<see cref="SettingsHref"/>), or no menu without one.</summary>
    public MenuItem[]? Menu { get; init; }

    /// <summary>The page of this calendar's settings; a "⋮" at the end of the row that shows on hover and with the keyboard's focus (never drawn for a finger, whose long press opens the menu). Null for none.</summary>
    public string? SettingsHref { get; init; }
}

/// <summary>A foldable group of calendars: an account, or the app's own.</summary>
/// <param name="Name">The group's name (data); ignored when <see cref="NameKey"/> is set.</param>
public sealed record CalendarGroup(string Name, IReadOnlyList<CalendarRow> Rows)
{
    /// <summary>A text key in place of <see cref="Name"/>.</summary>
    public string? NameKey { get; init; }

    public bool Open { get; init; } = true;

    /// <summary>As <see cref="CalendarRow.Mark"/>, on the group's head.</summary>
    public string? Mark { get; init; }

    public string? SettingsHref { get; init; }
}

/// <summary>
/// The calendars of a person in foldable groups (decision 910), for the side menu and the view menu of a phone: a row for each with a box in the calendar's colour (ticked while it is shown) and its name. A row is a small form
/// or a link, so it works without script; with <c>Swap.js</c> a post changes the row and the parts the page names in <see cref="SwapParts"/> in place (decision 731), and the group stays as the person left it because only the row is swapped.
/// </summary>
/// <param name="id">The id of this list, the start of the names of its swapped rows. A page that writes the same list twice gives each its own id.</param>
public sealed class CalendarList(string id, params CalendarGroup[] groups) : IComponent
{
    /// <summary>The name of the posted field.</summary>
    public const string Field = "on";

    /// <summary>What the person asked for: true to show the calendar, false to hide it.</summary>
    public static bool Wanted(FormData form) => form.Get(Field) == "true";

    /// <summary>The last line, "add an account or calendar": its address; null for none.</summary>
    public string? AddHref { get; init; }

    /// <summary>The words of the last line.</summary>
    public string AddKey { get; init; } = "callist.add";

    /// <summary>The parts of the page to swap together with the ticked row (the calendar itself); empty swaps the row alone.</summary>
    public IReadOnlyList<string> SwapParts { get; init; } = [];

    private static readonly Attr Stroke = Attr.Of("stroke"), StrokeWidth = Attr.Of("stroke-width"), StrokeCap = Attr.Of("stroke-linecap"), StrokeJoin = Attr.Of("stroke-linejoin");

    public void Write(ref Html h)
    {
        h.Use("c/CalendarList.css");
        h.Open(Tag.Div); h.Class("callist"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "callist.label");
        foreach (var group in groups) Group(ref h, group);
        if (AddHref is { } add)
        {
            h.Open(Tag.A); h.Class("cl-add"u8); h.Set(Attr.Href, add);
            Icon.Write(ref h, Ic.Plus);
            h.Open(Tag.Span); h.T(AddKey); h.Close(Tag.Span);
            h.Close(Tag.A);
        }
        h.Close(Tag.Div);
    }

    private void Group(ref Html h, CalendarGroup group)
    {
        if (group.SettingsHref is { } gs) BeginContext(ref h);
        h.Open(Tag.Div); h.Class("cl-gw"u8); if (group.SettingsHref is not null) h.Class("has-set"u8);
        h.Open(Tag.Details); h.Class("cl-g"u8); if (group.Open) h.Flag(Attr.Open);
        h.Open(Tag.Summary); h.Class("cl-h"u8);
        h.Open(Tag.Span); h.Class("cl-n"u8); PartWords.Put(ref h, group.NameKey, group.Name); h.Close(Tag.Span);
        Mark(ref h, group.Mark);
        Icon.Write(ref h, Ic.Down, "cl-chev");
        h.Close(Tag.Summary);
        h.Open(Tag.Div); h.Class("cl-l"u8); if (group.SettingsHref is not null) h.Flag(DataNoContext);
        foreach (var row in group.Rows) Row(ref h, row);
        h.Close(Tag.Div);
        h.Close(Tag.Details);
        // beside the summary, not in it: a link inside a button-like summary is not reachable
        if (group.SettingsHref is { } settings) Settings(ref h, settings, group.NameKey is null ? group.Name : null);
        h.Close(Tag.Div);
        if (group.SettingsHref is { } href) EndContext(ref h, [MenuItem.Link("callist.settings", href, Ic.Settings)]);
    }

    private void Row(ref Html h, CalendarRow row)
    {
        if ((row.Action is null) == (row.Href is null)) throw new ArgumentException($"The calendar row '{row.Key}' takes an Action or an Href, exactly one.");
        var part = id + "-" + row.Key;
        if (!Swap.IsName(part)) throw new ArgumentException($"'{part}' is not a name: the list's id and the row's key are a-z, 0-9, dot, dash, underscore, together at most 40.");

        h.Open(Tag.Div); h.Class("cl-item"u8); h.Set(Swap.PartAttr, part);
        var menu = row.Menu ?? (row.SettingsHref is { } page ? [MenuItem.Link("callist.settings", page, Ic.Settings)] : null);
        if (menu is not null) BeginContext(ref h);
        if (row.Href is { } href)
        {
            h.Open(Tag.A); RowClasses(ref h, row);
            h.Set(Attr.Href, href); h.Set(Attr.Role, "checkbox"); h.Set(Attr.AriaChecked, row.On ? "true" : "false");
            Inside(ref h, row);
            h.Close(Tag.A);
        }
        else
        {
            var swap = Swap.Open(ref h, [part, .. SwapParts]);
            Form.Begin(ref h, row.Action!, "");
            foreach (var f in row.Fields) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, f.Name); h.Set(Attr.Value, f.Value); }
            h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, Field); h.Set(Attr.Value, row.On ? "false" : "true");
            h.Open(Tag.Button); RowClasses(ref h, row);
            h.Set(Attr.Type, "submit"); h.Set(Attr.AriaPressed, row.On ? "true" : "false"); h.Set(Swap.FocusAttr, part);
            Inside(ref h, row);
            h.Close(Tag.Button);
            h.Close(Tag.Form);
            if (swap) h.Close(Tag.BSwap);
        }
        if (row.SettingsHref is { } settings) Settings(ref h, settings, row.Name);
        if (menu is not null) EndContext(ref h, menu);
        h.Close(Tag.Div);
    }

    private static readonly Attr DataContext = Attr.Data("context"), DataNoContext = Attr.Data("no-context");

    // the menu of a row or a group at the pointer (ContextMenu.js): the list only; its own button is not drawn, the "⋮" beside it is the way without script
    private static void BeginContext(ref Html h)
    {
        h.Use("c/ContextMenu.js");
        h.Open(Tag.BContext); h.Class("cl-ctx"u8); h.Set(DataContext, "app");
    }

    private static void EndContext(ref Html h, MenuItem[] items)
    {
        new Menu("callist.settings", items).Write(ref h);
        h.Close(Tag.BContext);
    }

    private static void RowClasses(ref Html h, CalendarRow row)
    {
        h.Class("cl-row"u8); if (row.On) h.Class("on"u8);
        if (row.Colour.Hex is null) h.Class("cat-" + row.Colour.Index.ToString(CultureInfo.InvariantCulture));
    }

    private static void Inside(ref Html h, CalendarRow row)
    {
        if (row.Colour.Hex is { } hex) FreeBox(ref h, hex, row.On);
        else
        {
            h.Open(Tag.Span); h.Class("cl-box"u8); h.Set(Attr.AriaHidden, "true");
            if (row.On) Icon.Write(ref h, Ic.Check);
            h.Close(Tag.Span);
        }
        h.Open(Tag.Span); h.Class("cl-n"u8); h.Text(row.Name); h.Close(Tag.Span);
        Mark(ref h, row.Mark);
    }

    // the same box as .cl-box: 18 px, a border of 2 px, outer corners of 6 px
    private static void FreeBox(ref Html h, string hex, bool on)
    {
        h.Open(Tag.Svg); h.Class("cl-box"u8); h.Class("cl-free"u8); h.Set(Attr.Viewbox, "0 0 18 18"); h.Set(Attr.AriaHidden, "true");
        h.Open(Tag.Rect); h.Set(Attr.X, "1"); h.Set(Attr.Y, "1"); h.Set(Attr.Width, "16"); h.Set(Attr.Height, "16"); h.Set(Attr.Rx, "5");
        h.Set(Attr.Fill, on ? hex : "none"); h.Set(Stroke, hex); h.Set(StrokeWidth, "2");
        h.Close(Tag.Rect);
        if (on)
        {
            h.Open(Tag.Path); h.Set(Attr.D, "M4.8 9.4l2.8 2.8 5.6-6"); h.Set(Attr.Fill, "none"); h.Set(Stroke, CalendarColour.Ink(hex)); h.Set(StrokeWidth, "2.2");
            h.Set(StrokeCap, "round"); h.Set(StrokeJoin, "round");
            h.Close(Tag.Path);
        }
        h.Close(Tag.Svg);
    }

    private static void Mark(ref Html h, string? words)
    {
        if (words is null) return;
        h.Open(Tag.Span); h.Class("cl-mark"u8); h.Set(Attr.Title, words);
        Icon.Write(ref h, Ic.Alert);
        h.Open(Tag.Span); h.Class("sr-only"u8); h.Text(words); h.Close(Tag.Span);
        h.Close(Tag.Span);
    }

    private static void Settings(ref Html h, string href, string? name)
    {
        h.Open(Tag.A); h.Class("cl-set"u8); h.Set(Attr.Href, href);
        if (name is null) { h.AttrT(Attr.AriaLabel, "callist.settings"); h.AttrT(Attr.Title, "callist.settings"); }
        else { (string Name, string Value)[] values = [("name", name)]; h.AttrT(Attr.AriaLabel, "callist.settings_of", values); h.AttrT(Attr.Title, "callist.settings_of", values); }
        Icon.Write(ref h, Ic.More);
        h.Close(Tag.A);
    }
}
