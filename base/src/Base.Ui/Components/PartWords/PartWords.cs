namespace Base.Ui;

/// <summary>
/// What the small parts share (step 7a): a word a part writes is a text KEY of the page (translated, encoded once at start) or, for a word that comes from data (a name, a category), a text that is
/// encoded when it is written. A key wins when both are given.
/// </summary>
internal static class PartWords
{
    public static void Put(ref Html h, string? key, string? text)
    {
        if (key is not null) h.T(key);
        else if (text is not null) h.Text(text);
    }

    public static void Attribute(ref Html h, Attr attr, string? key, string? text)
    {
        if (key is not null) h.AttrT(attr, key);
        else if (text is not null) h.Set(attr, text);
    }

    /// <summary>Extra data attributes a part carries for an app's script: each name must start with <c>data-</c> and pass the <see cref="Attr"/> check (no style, no handler); the value is escaped. Null or empty writes nothing.</summary>
    public static void Data(ref Html h, (string Name, string Value)[]? data)
    {
        if (data is null) return;
        foreach (var (name, value) in data)
        {
            if (!name.StartsWith("data-", StringComparison.Ordinal)) throw new ArgumentException($"The attribute '{name}' must start with data-.", nameof(data));
            h.Set(Attr.Of(name), value);
        }
    }

    public static bool Has(string? key, string? text) => key is not null || text is not null;

    /// <summary>The name of an attribute some of these parts use (not in the fixed list of <see cref="Attr"/>).</summary>
    public static readonly Attr AriaValueMin = Attr.Of("aria-valuemin"), AriaValueMax = Attr.Of("aria-valuemax"), AriaValueNow = Attr.Of("aria-valuenow"), AriaValueText = Attr.Of("aria-valuetext"),
        AriaExpanded = Attr.Of("aria-expanded"), EnterKeyHint = Attr.Of("enterkeyhint");

    /// <summary>The class names <c>prefix-0</c> to <c>prefix-100</c>, made once (a size is a class, never a style, SEC-02).</summary>
    public static string[] Steps(string prefix)
    {
        var names = new string[101];
        for (var i = 0; i < names.Length; i++) names[i] = prefix + "-" + i;
        return names;
    }

    /// <summary>The whole percent of <paramref name="value"/> in <paramref name="max"/>, from 0 to 100 (a max of zero or less is 0).</summary>
    public static int Percent(long value, long max) => max <= 0 || value <= 0 ? 0 : value >= max ? 100 : (int)Math.Round(value * 100.0 / max, MidpointRounding.AwayFromZero);

    /// <summary>The whole numbers 0 to 100 as texts, for an attribute (so no string is made per part).</summary>
    public static readonly string[] PercentText = BuildPercentText();

    private static string[] BuildPercentText()
    {
        var all = new string[101];
        for (var i = 0; i < all.Length; i++) all[i] = i + " %";
        return all;
    }

    private static readonly string[] Small = BuildSmall();

    private static string[] BuildSmall()
    {
        var all = new string[1024];
        for (var i = 0; i < all.Length; i++) all[i] = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return all;
    }

    /// <summary>A whole number as text for an attribute; the small ones (a count, a percent) are made once, so a part in every row of a table allocates nothing for them.</summary>
    public static string Number(int n) => (uint)n < (uint)Small.Length ? Small[n] : n.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The category class of 0.x (<c>cat-0</c> to <c>cat-9</c>) for a number; any whole number is taken modulo ten.</summary>
    public static readonly string[] CategoryClass = ["cat-0", "cat-1", "cat-2", "cat-3", "cat-4", "cat-5", "cat-6", "cat-7", "cat-8", "cat-9"];

    public static string Category(int cat) => CategoryClass[((cat % 10) + 10) % 10];
}
