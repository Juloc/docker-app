namespace Base.Ui;

/// <summary>
/// A chip: a link that says where choosing (or leaving) it leads. <paramref name="On"/> is a state of the page, read from its own address, so it shows the same after a reload. The words are a key or,
/// for a word from data, a text. <paramref name="Count"/> is the number of entries behind it, written small after the words (decision 439, from the To-Do app's NumberChips). A <paramref name="Disabled"/> chip
/// cannot be chosen now: it has no address (so no tap and no tab stop), says so for a screen reader (<c>aria-disabled</c>) and is drawn faded (decision 810). A <paramref name="Tone"/> (<c>ok</c>, <c>warn</c> or <c>danger</c>; null for none)
/// tints the chip with the tone tokens of the notice and the badge; the words and an icon still say it, colour is never the only sign. A <paramref name="Cat"/> (0 to 7, a category colour; with an icon) draws the icon in that colour and the chosen chip
/// tinted with it and ringed (decision 956).
/// </summary>
public readonly record struct Chip(string Href, string? TextKey, bool On = false, string? Text = null, string? IconName = null, bool Add = false, int? Count = null, bool Disabled = false, string? Tone = null, int? Cat = null)
{
    /// <summary>What the chip stands for is still being worked on (a source that is asked): the small ring of a <see cref="StateChip"/> turns before its words, in the place of the icon.</summary>
    public bool Waiting { get; init; }
}

/// <summary>
/// A row of filter chips (<c>chips()</c> of 0.x): wraps on a wide screen, one row you swipe on a phone. Every chip is a link, so it works without script and the choice lives in the address; the chosen
/// ones are drawn as in 0.x (<c>on</c>) and marked for a screen reader (<c>aria-current</c>). A single choice links each chip to its own value (<see cref="Pick"/>); several choices link each chip to the
/// state with itself switched (<see cref="Toggle"/>). With <see cref="Wrap"/> the chips wrap onto more lines on a phone too, instead of swiping.
/// </summary>
public sealed class Chips(string labelKey, params Chip[] items) : IComponent
{
    /// <summary>The label is also written as a small word in front of the chips ("Kind", "Area"), for a bar with several groups (decision 439). A screen reader reads it once, from the group.</summary>
    public bool ShowLabel { get; init; }

    /// <summary>The chips wrap onto more lines on a phone instead of being one row you swipe (for a few, long chips); the row is then <c>chips wraps</c> (no swipe class, no script). Default: false (swipe).</summary>
    public bool Wrap { get; init; }

    public void Write(ref Html h)
    {
        if (!Wrap) h.Use("c/Swipe.js");
        h.Open(Tag.Div); h.Class("chips"u8); h.Class(Wrap ? "wraps"u8 : "swipe"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, labelKey);
        if (ShowLabel) { h.Open(Tag.Span); h.Class("chips-label"u8); h.Set(Attr.AriaHidden, "true"); h.T(labelKey); h.Close(Tag.Span); }
        for (var i = 0; i < items.Length; i++)
        {
            ref readonly var c = ref items[i];
            h.Gap(); h.Open(Tag.A); h.Class("chip"u8); if (c.On) h.Class("on"u8); if (c.Add) h.Class("add"u8);
            if (c.Tone is not null) h.Class(c.Tone is "ok" or "warn" or "danger" ? c.Tone : throw new ArgumentException("A chip has no tone '" + c.Tone + "' (ok, warn or danger).", nameof(c.Tone)));
            if (c.Cat is { } cat) { h.Class("hue"u8); h.Class(cat is >= 0 and <= 7 ? "cat-" + cat.ToString(System.Globalization.CultureInfo.InvariantCulture) : throw new ArgumentException("A chip's category colour is 0 to 7.", nameof(c.Cat))); }
            if (c.Disabled) h.Set(Attr.AriaDisabled, "true"); else h.Set(Attr.Href, c.Href); if (c.On) h.Set(Attr.AriaCurrent, "true");
            if (c.Waiting) { h.Open(Tag.I); h.Close(Tag.I); } else if (c.IconName is not null) Icon.WriteSmall(ref h, c.IconName);
            PartWords.Put(ref h, c.TextKey, c.Text);
            if (c.Count is { } n) { h.Gap(); h.Open(Tag.Span); h.Class("chip-count"u8); h.Number(n); h.Close(Tag.Span); }
            h.Close(Tag.A);
        }
        if (!Wrap) { h.Open(Tag.BSwipe); h.Close(Tag.BSwipe); }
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
