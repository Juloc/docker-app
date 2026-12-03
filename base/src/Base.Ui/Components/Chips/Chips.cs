namespace Base.Ui;

/// <summary>
/// A chip: a link that says where choosing (or leaving) it leads. <paramref name="On"/> is a state of the page, read from its own address, so it shows the same after a reload. The words are a key or,
/// for a word from data, a text.
/// </summary>
public readonly record struct Chip(string Href, string? TextKey, bool On = false, string? Text = null, string? IconName = null, bool Add = false);

/// <summary>
/// A row of filter chips (<c>chips()</c> of 0.x): wraps on a wide screen, one row you swipe on a phone. Every chip is a link, so it works without script and the choice lives in the address; the chosen
/// ones are drawn as in 0.x (<c>on</c>) and marked for a screen reader (<c>aria-current</c>). A single choice links each chip to its own value (<see cref="Pick"/>); several choices link each chip to the
/// state with itself switched (<see cref="Toggle"/>).
/// </summary>
public sealed class Chips(string labelKey, params Chip[] items) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("chips"u8); h.Class("swipe"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, labelKey);
        for (var i = 0; i < items.Length; i++)
        {
            ref readonly var c = ref items[i];
            h.Open(Tag.A); h.Class("chip"u8); if (c.On) h.Class("on"u8); if (c.Add) h.Class("add"u8);
            h.Set(Attr.Href, c.Href); if (c.On) h.Set(Attr.AriaCurrent, "true");
            if (c.IconName is not null) Icon.Write(ref h, c.IconName);
            PartWords.Put(ref h, c.TextKey, c.Text);
            h.Close(Tag.A);
        }
        h.Close(Tag.Div);
    }

    /// <summary>The address of a single choice: the path and the one value of <paramref name="name"/>; a null value is the address without it ("all").</summary>
    public static string Pick(string path, string name, string? value) =>
        value is null ? path : Join(path, name + "=" + Uri.EscapeDataString(value));

    /// <summary>
    /// The address for several choices: the chosen values with <paramref name="value"/> switched (taken out when it is chosen, added at the end when it is not). The name repeats for each value
    /// (<c>?tag=a&amp;tag=b</c>); nothing chosen is the path alone.
    /// </summary>
    public static string Toggle(string path, string name, IReadOnlyList<string> chosen, string value)
    {
        var pairs = new List<string>(chosen.Count + 1);
        var found = false;
        for (var i = 0; i < chosen.Count; i++)
        {
            if (chosen[i] == value) { found = true; continue; }
            pairs.Add(name + "=" + Uri.EscapeDataString(chosen[i]));
        }
        if (!found) pairs.Add(name + "=" + Uri.EscapeDataString(value));
        return pairs.Count == 0 ? path : Join(path, string.Join('&', pairs));
    }

    private static string Join(string path, string query) => path + (path.Contains('?') ? "&" : "?") + query;
}
