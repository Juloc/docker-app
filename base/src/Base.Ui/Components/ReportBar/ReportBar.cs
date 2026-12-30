namespace Base.Ui;

/// <summary>
/// The one row of choices over a report: the tabs of the period, then what else is chosen (<paramref name="choose"/>: a form with a select, a <see cref="SwitchGroup"/>). On a phone the choices go behind <paramref name="key"/>
/// (a key that opens a sheet with them) and what is chosen there is said under the row (<see cref="Chosen"/>, usually <see cref="Chips"/>).
/// </summary>
public sealed class ReportBar(IComponent tabs, IComponent key, IComponent[] choose) : IComponent
{
    public IComponent? Chosen { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/ReportBar.css");
        h.Open(Tag.Div); h.Class("report-bar"u8);
        tabs.Write(ref h);
        h.Open(Tag.Div); h.Class("report-key"u8); key.Write(ref h); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("report-choose"u8); foreach (var c in choose) c.Write(ref h); h.Close(Tag.Div);
        h.Close(Tag.Div);
        if (Chosen is { } chosen) { h.Open(Tag.Div); h.Class("report-chosen"u8); chosen.Write(ref h); h.Close(Tag.Div); }
    }
}

/// <summary>Switches side by side; they stay together when the row around them wraps.</summary>
public sealed class SwitchGroup(params IComponent[] switches) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/ReportBar.css");
        h.Open(Tag.Div); h.Class("switch-group"u8);
        foreach (var s in switches) s.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>A switch that is a link: it applies at once by loading the address, and works without script. <see cref="Leave"/> loads the whole page (out of a sheet).</summary>
public sealed class SwitchLink(string href, string labelKey, bool on) : IComponent
{
    public bool Leave { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/SwitchLink.css");
        h.Open(Tag.A); h.Class("switch"u8); h.Class("reverse"u8); h.Class("switch-link"u8); h.Set(Attr.Role, "switch"); h.Set(Attr.AriaChecked, on ? "true" : "false"); h.Set(Attr.Href, href); if (Leave) h.Set(Attr.Target, "_self");
        h.Open(Tag.Span); h.Class("sw"u8); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("switch-text"u8); h.T(labelKey); h.Close(Tag.Span);
        h.Close(Tag.A);
    }
}

/// <summary>
/// Two panels of lists side by side from 900 px (<see cref="TabPanel"/>s without tray), and on a very wide window (1600 px) a <paramref name="third"/> one; the tab of the second panel that is then needless is marked
/// <see cref="NavLink.Spare"/>. A <see cref="RowList"/> name in a <see cref="CutText"/> ends in an ellipsis.
/// </summary>
public sealed class ReportPanels(IComponent first, IComponent second, IComponent? third = null) : IComponent
{
    /// <summary>The id of the grid, for a link that comes back to it.</summary>
    public string? Id { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/ReportPanels.css");
        h.Open(Tag.Div); if (Id is not null) h.Set(Attr.Id, Id); h.Class("report-panels"u8); if (third is not null) h.Class("three"u8);
        first.Write(ref h);
        second.Write(ref h);
        if (third is not null) { h.Open(Tag.Div); h.Class("panel-third"u8); third.Write(ref h); h.Close(Tag.Div); }
        h.Close(Tag.Div);
    }
}

/// <summary>A quiet small line that belongs to what stands above it: pulled up to it.</summary>
public sealed class TightNote(IComponent words) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/ReportPanels.css");
        h.Open(Tag.Div); h.Class("tight-note"u8);
        new Muted(words).Write(ref h);
        h.Close(Tag.Div);
    }
}
