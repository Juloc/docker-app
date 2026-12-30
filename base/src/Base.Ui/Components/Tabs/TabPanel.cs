namespace Base.Ui;

/// <summary>
/// Tabs that are joined to what they show: the bar (<see cref="Tabs"/>) and the content of the chosen one are ONE tray, the chosen tab is the notch of the tray itself, so nobody takes the tabs for buttons that lie about. For a page whose parts are
/// read one at a time (a title: episodes, overview, similar, AniList). The tabs are links and the choice lives in the address, so the page works without script and a reload shows the same; on a phone the bar swipes when it is too long.
/// A link inside (another tab, a season, the view) is a plain link that loads its page (decision 1091): the address, Back and a reload behave as on any site; <c>Swipe.js</c> opens a long row with the chosen tab in sight.
/// </summary>
/// <param name="tabs">The bar. Null for a page with only one part (one tab is no choice): the same tray without a bar, so the pages of one app look alike.</param>
/// <param name="children">What the chosen tab shows. The tray is set in: put cards, tiles or rows into it, which stand raised on it.</param>
public sealed class TabPanel(Tabs? tabs, params IComponent[] children) : IComponent
{
    /// <summary>The name of the panel as a part of the page (<see cref="Swap.PartAttr"/>): a form posted from inside (<see cref="Swap"/>) may name it. Null: no part.</summary>
    public string? Name { get; init; }

    /// <summary>True (the default): one tray, the chosen tab is its notch. False: the bar is the family's own set-in track with the raised chosen part, as everywhere else, and what it shows stands on the page under it, without a tray round it.</summary>
    public bool Tray { get; init; } = true;

    /// <summary>
    /// From 900 px the panel fills the window and its tray is the ground of what it shows: a <see cref="ColumnBoard"/> or <see cref="TaskDays"/>, which then scroll for themselves. For the one part a page is about. false (the default): as high as its content.
    /// </summary>
    public bool Fill { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/TabPanel.css");
        if (Fill) { h.Use("c/ColumnBoard.css"); h.Use("c/TabFill.css"); }
        h.Open(Tag.Section); h.Class("tab-panel"u8); if (!Tray) h.Class("open"u8); if (Fill) h.Class("fill"u8);
        if (Name is { } name)
        {
            if (!Swap.IsName(name)) throw new ArgumentException("A part name is 1 to 40 characters of a-z, 0-9, dot, dash, underscore.", nameof(Name));
            h.Set(Swap.PartAttr, name);
        }
        tabs?.Write(ref h);
        if (tabs is { Wrap: false }) new RowEnds().Write(ref h);
        h.Open(Tag.Div); h.Class("tab-panel-body"u8); h.Class("stack"u8);
        foreach (var c in children) c.Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Section);
    }
}
