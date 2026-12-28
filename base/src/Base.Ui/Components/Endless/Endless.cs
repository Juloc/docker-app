namespace Base.Ui;

/// <summary>
/// One stretch of an <see cref="Endless"/> view (a week, a month): its <paramref name="Key"/> (the first day as yyyy-MM-dd), its name in the two wordings of a <see cref="CalendarBar"/> and the address of the page at this stretch.
/// <see cref="Today"/> is the day of today (yyyy-MM-dd) when it lies in the stretch.
/// </summary>
public sealed record Stretch(string Key, string Long, string Short, string Href)
{
    private static readonly Attr DataKey = Attr.Data("key"), DataLong = Attr.Data("long"), DataShort = Attr.Data("short"), DataHref = Attr.UrlOf("data-href"), DataToday = Attr.Data("today");

    public string? Today { get; init; }

    /// <summary>The marks of the stretch on the element just opened: the key on every element of it, the names and the address on the first.</summary>
    internal void Mark(ref Html h, bool first)
    {
        h.Set(DataKey, Key);
        if (!first) return;
        h.Set(DataLong, Long); h.Set(DataShort, Short); h.Set(DataHref, Href);
        if (Today is not null) h.Set(DataToday, Today);
    }
}

/// <summary>A stretch as one box (a month, a week of a list): the part a page puts into an <see cref="Endless"/> that runs down.</summary>
public sealed class EndlessItem(Stretch stretch, params IComponent[] children) : IComponent
{
    /// <summary>The view opens here, when the page writes stretches before it too (short ones, of which more than one is seen); without it at the first. How much of the one before it stays in sight is the <c>scroll-padding-top</c> of the view.</summary>
    public bool Opens { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Section); h.Class("endless-item"u8); if (Opens) h.Class("opens"u8); stretch.Mark(ref h, first: true); h.Set(Attr.AriaLabel, stretch.Long);
        foreach (var c in children) c.Write(ref h);
        h.Close(Tag.Section);
    }
}

/// <summary>
/// A view that goes on without an end in both directions, sideways (days side by side) or down (months, weeks of a list): it scrolls inside a box as high as the window leaves, and with script (<c>Endless.js</c>) the stretch before and the one after load
/// when the edge comes near, from <see cref="Before"/> and <see cref="After"/> (parts of this server that answer an <see cref="EndlessMore"/>); what the person looks at stays where it is. A <see cref="CalendarBar"/> with <see cref="CalendarBar.For"/> = the id
/// of this view follows it: its date names the stretch in the middle, its arrows and the keys left and right move by one stretch, Today goes back to today, and the address of the page is always the stretch on the screen. Without script the arrows and Today
/// are plain links and the view shows the one stretch of the page (PAGE-01).
/// </summary>
public sealed class Endless(string id, string labelKey, params IComponent[] items) : IComponent
{
    private static readonly Attr DataAxis = Attr.Data("axis"), DataPhone = Attr.Data("phone-axis"), DataWheel = Attr.Data("wheel"), DataBefore = Attr.UrlOf("data-before"), DataAfter = Attr.UrlOf("data-after");

    /// <summary>The stretches stand side by side and scroll sideways; else one under the other.</summary>
    public bool Sideways { get; init; }

    /// <summary>A view that runs down on a wide window stands sideways on a phone, one stretch filling the screen and scrolling by itself, so a swipe leads to the next (the days of a calendar). Its <see cref="Strip"/> shows at every width.</summary>
    public bool PhoneSideways { get; init; }

    /// <summary>The mouse wheel and a trackpad's way down scroll this sideways view: a notch goes on by one <c>.rb-day</c>, a trackpad follows the fingers and rests at the nearest day. For a view that never scrolls down (a week of releases).</summary>
    public bool WheelSideways { get; init; }

    /// <summary>The address of the part with the stretch before; null at the end.</summary>
    public string? Before { get; init; }

    /// <summary>The address of the part with the stretch after; null at the end.</summary>
    public string? After { get; init; }

    /// <summary>A part that stands still at the start of a sideways view (the hours of a time axis).</summary>
    public IComponent? Rail { get; init; }

    /// <summary>For a phone, where a sideways view shows one day at a time: the days of the stretch as a strip to swipe and press (a <see cref="WeekStrip"/> whose addresses are the days' <c>#id</c>).</summary>
    public IComponent? Strip { get; init; }

    /// <summary>A part that stands before the view, outside its scrolling (a check box, say: a control that gets the focus inside the view would make the browser scroll it).</summary>
    public IComponent? Lead { get; init; }

    public string? Class { get; init; }

    internal static void Ends(ref Html h, string? before, string? after)
    {
        if (before is not null) h.Set(DataBefore, before);
        if (after is not null) h.Set(DataAfter, after);
    }

    internal static void WriteStrip(ref Html h, IComponent strip) { h.Open(Tag.Div); h.Class("endless-strip"u8); strip.Write(ref h); h.Close(Tag.Div); }

    public void Write(ref Html h)
    {
        if (!BottomSheet.IsId(id)) throw new ArgumentException("An id is 1 to 40 characters of a-z, 0-9, dash, underscore.", nameof(id));
        h.Use("c/Endless.js"); h.Use("c/Endless.css");
        h.Open(Tag.BEndless); h.Class("endless"u8); h.Class(Sideways ? "sideways"u8 : "down"u8); if (PhoneSideways) h.Class("phone-x"u8); if (Class is not null) h.Class(Class); h.Set(Attr.Id, id); h.Set(DataAxis, Sideways ? "x" : "y"); if (PhoneSideways) h.Set(DataPhone, "x"); if (WheelSideways) h.Flag(DataWheel);
        Ends(ref h, Before, After);
        Lead?.Write(ref h);
        if (Strip is not null) { h.Open(Tag.Div); h.Class("endless-strips"u8); WriteStrip(ref h, Strip); h.Close(Tag.Div); }
        h.Open(Tag.Div); h.Class("endless-view"u8); h.Set(Attr.Role, "region"); h.AttrT(Attr.AriaLabel, labelKey); h.Set(Attr.Tabindex, "0");
        h.Open(Tag.Div); h.Class("endless-items"u8);
        Rail?.Write(ref h);
        foreach (var item in items) item.Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.BEndless);
    }
}

/// <summary>What the part behind <see cref="Endless.Before"/> or <see cref="Endless.After"/> answers: the next stretch and the address of the one behind it (null at the end).</summary>
public sealed class EndlessMore(params IComponent[] items) : IComponent
{
    public string? Before { get; init; }
    public string? After { get; init; }
    public IComponent? Strip { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Div); Endless.Ends(ref h, Before, After);
        if (Strip is not null) Endless.WriteStrip(ref h, Strip);
        foreach (var item in items) item.Write(ref h);
        h.Close(Tag.Div);
    }
}
