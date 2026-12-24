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

    internal void Write(ref Html h, Func<string, string> address)
    {
        h.Open(Tag.Div); h.Class("view-switch"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "viewswitch.label");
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
