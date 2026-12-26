namespace Base.Ui;

/// <summary>One form a list can be shown in (cards, a table): the value in the address, the words (a text key: the name of the button for a screen reader and on hover) and the icon.</summary>
public readonly record struct ViewChoice(string Value, string TextKey, string IconName);

/// <summary>
/// The switch between two or three forms of the same list, in the row of a <see cref="FilterBar"/> (<see cref="FilterBar.Views"/>): small icon buttons that are links, so it works without script. Each link is the bar's
/// address (the kept parts, the search, the filters) with its own value under <see cref="Name"/>; the current one is marked for the eye and for a screen reader (<c>aria-current</c>). The page reads
/// <see cref="Current"/> to write the list in that form; the choice lives in the address and is not remembered.
/// </summary>
public sealed class ViewSwitch
{
    /// <param name="name">The name of the value in the address (<c>view</c>).</param>
    /// <param name="current">What the address says now; anything that is no choice (also nothing) is the first one.</param>
    /// <param name="choices">Two or three forms.</param>
    public ViewSwitch(string name, string? current, params ViewChoice[] choices)
    {
        if (choices.Length is < 2 or > 3) throw new ArgumentException("A view switch has two or three forms.", nameof(choices));
        Name = name;
        Choices = choices;
        Current = choices[0].Value;
        foreach (var c in choices) if (c.Value == current) Current = c.Value;
    }

    public string Name { get; }
    public string Current { get; }
    public IReadOnlyList<ViewChoice> Choices { get; }

    /// <summary>One key with the sign of the present view, in the format of the "Filter" key, and a menu under it with every view's sign, name and a check mark at the present one; null/false: the row of icon buttons.</summary>
    public bool AsMenu { get; init; }

    /// <summary>The same switch as a part of its own, outside a filter bar (<see cref="SplitPane.TitleEnd"/>): each choice leads to <paramref name="address"/> with its value under <see cref="Name"/>.</summary>
    public IComponent At(string address) => new Placed(this, address);

    private sealed class Placed(ViewSwitch views, string address) : IComponent
    {
        public void Write(ref Html h) => views.Write(ref h, value => views.With(address, value));
    }

    /// <summary><paramref name="address"/> with this switch's value: one it already holds is replaced, a fragment stays at the end.</summary>
    internal string With(string address, string value)
    {
        var hash = address.IndexOf('#');
        var (head, tail) = hash < 0 ? (address, "") : (address[..hash], address[hash..]);
        var query = head.IndexOf('?');
        var name = Uri.EscapeDataString(Name) + "=";
        var parts = query < 0 ? [] : head[(query + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries).Where(p => !p.StartsWith(name, StringComparison.Ordinal)).ToList();
        parts.Add(name + Uri.EscapeDataString(value));
        return (query < 0 ? head : head[..query]) + "?" + string.Join('&', parts) + tail;
    }

    /// <summary>The window width under which the switch is not shown: 600, 900 or 1280 px; 0 (the default): always shown.</summary>
    public int HideBelow
    {
        get => _hideBelow;
        init => _hideBelow = value is 0 or 600 or 900 or 1280 ? value : throw new ArgumentOutOfRangeException(nameof(HideBelow), "0, 600, 900 or 1280.");
    }

    private readonly int _hideBelow;

    private void Hiding(ref Html h)
    {
        if (HideBelow == 600) h.Class("view-from-600"u8); else if (HideBelow == 900) h.Class("view-from-900"u8); else if (HideBelow == 1280) h.Class("view-from-1280"u8);
    }

    private void WriteMenu(ref Html h, Func<string, string> address)
    {
        var items = new MenuItem[Choices.Count];
        var icon = Choices[0].IconName;
        for (var i = 0; i < items.Length; i++)
        {
            var c = Choices[i];
            items[i] = MenuItem.Link(c.TextKey, address(c.Value), c.IconName, current: c.Value == Current);
            if (c.Value == Current) icon = c.IconName;
        }
        h.Open(Tag.Div); h.Class("view-menu"u8); Hiding(ref h);
        new Menu("viewswitch.label", items) { IconName = icon, Kind = ButtonKind.Neutral, KeyClasses = "field-h" }.Write(ref h);
        h.Close(Tag.Div);
    }

    internal void Write(ref Html h, Func<string, string> address)
    {
        if (AsMenu || HideBelow > 0) h.Use("c/ViewMenu.css");
        if (AsMenu) { WriteMenu(ref h, address); return; }
        h.Open(Tag.Div); h.Class("view-switch"u8); Hiding(ref h); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "viewswitch.label");
        foreach (var c in Choices)
        {
            h.Open(Tag.A); h.Set(Attr.Href, address(c.Value)); h.AttrT(Attr.AriaLabel, c.TextKey); h.AttrT(Attr.Title, c.TextKey);
            if (c.Value == Current) h.Set(Attr.AriaCurrent, "true");
            Icon.WriteSmall(ref h, c.IconName);
            h.Close(Tag.A);
        }
        h.Close(Tag.Div);
    }
}
