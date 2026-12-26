using System.Globalization;
using System.Text;

namespace Base.Ui;

/// <summary>
/// The mark of a machine or another thing a person keeps several of (decision 963): a square in one of the ten category colours with a short label and, in its corner, a sign (an icon of the sprite). What the person chose wins; else the
/// colour is made from a stable key (an id) and the label from the name. <c>ServerMark.js</c> draws the same mark in the browser; both are checked against <c>tests/Base.Tests/js/server-mark-examples.json</c>. The label is drawn by the
/// stylesheet from <c>data-l</c>, so it is never part of the text of a link or a row; the mark is decoration (the name stands beside it).
/// </summary>
public sealed class ServerMark(string key, string name, string sign) : IComponent
{
    /// <summary>The most visible characters of a label, and the most UTF-16 units a field of a form takes for them.</summary>
    public const int MaxLabel = 3, MaxLabelUnits = 12;

    /// <summary>The person's colour, 0 to 9; null: made from the key.</summary>
    public int? Colour { get; init; }

    /// <summary>The person's label; empty or too long: made from the name.</summary>
    public string Label { get; init; } = "";

    /// <summary>The small mark of a row of a list.</summary>
    public bool Small { get; init; }

    /// <summary>A label as it may be kept: at most three visible characters (what a reader counts as one, also an emoji) and no control character; else empty.</summary>
    public static string CleanLabel(string? text)
    {
        var label = (text ?? "").Trim();
        if (label.Length is 0 or > MaxLabelUnits || label.Any(char.IsControl)) return "";
        return new StringInfo(label).LengthInTextElements <= MaxLabel ? label : "";
    }

    /// <summary>The colour: the chosen one, else a stable hash (FNV-1a, 32 bit) over the UTF-16 units of the key.</summary>
    public static int ColourOf(string key, int? chosen = null)
    {
        if (chosen is >= 0 and <= 9) return chosen.Value;
        var hash = 2166136261u;
        foreach (var ch in key) hash = unchecked((hash ^ ch) * 16777619u);
        return (int)(hash % 10);
    }

    /// <summary>Words that say nothing about a machine and give no letter (German and English); <c>ServerMark.js</c> has the same list.</summary>
    internal static readonly HashSet<string> Fillers = new(StringComparer.Ordinal)
    {
        "auf", "am", "an", "bei", "im", "in", "von", "vom", "zu", "zum", "zur", "für", "mit", "und", "der", "die", "das", "den", "dem", "mein", "meine", "on", "at", "of", "the", "a", "and", "for", "to", "with", "my",
    };

    /// <summary>
    /// The label: the chosen one, else the first letter or digit of each of the first two words of the name (words stand apart by a space: "Home Assistant" is HA; a filler word gives none: "Claude auf cubi" is CC), or the first three
    /// letters and digits of a single one ("Dev-Desktop" is DEV), in capitals; "?" for a name without any. A list whose machines must differ: <see cref="LabelsOf"/>.
    /// </summary>
    public static string LabelOf(string name, string? chosen = null)
    {
        if (CleanLabel(chosen) is { Length: > 0 } own) return own;
        var words = Words(name, atSpaces: true);
        if (words.Count == 0) return "?";
        return Capitals(words.Count > 1 ? [words[0][0], words[1][0]] : words[0].Take(MaxLabel));
    }

    /// <summary>
    /// The labels of the machines of one list, in the order given: a chosen label always stands; of the others no two are the same (capitals and small letters count as one). A machine whose whole name is the label comes first ("dev" is DEV
    /// also beside an older "dev-ssh"); of the rest an earlier one keeps its label, so give them in an order that stays (when they were made), not in the one they are shown in. One that would repeat takes the first letters of its parts
    /// ("dev-ssh": DS), its first letters with its own last digit ("server2" beside "server1": SE2), its first letter with another of its name ("devon" beside "dev": DV), and only then a number.
    /// </summary>
    public static IReadOnlyList<string> LabelsOf(IReadOnlyList<(string Name, string? Chosen)> machines)
    {
        var taken = machines.Select(m => CleanLabel(m.Chosen)).Where(l => l.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var labels = new string?[machines.Count];
        for (var i = 0; i < labels.Length; i++)
        {
            var (name, chosen) = machines[i];
            if (CleanLabel(chosen) is { Length: > 0 } own) labels[i] = own;
            else if (LabelOf(name) is var whole && string.Equals(whole, name.Trim(), StringComparison.OrdinalIgnoreCase) && taken.Add(whole)) labels[i] = whole;
        }
        for (var i = 0; i < labels.Length; i++) labels[i] ??= Candidates(machines[i].Name).FirstOrDefault(taken.Add) ?? LabelOf(machines[i].Name);
        return labels!;
    }

    private static IEnumerable<string> Candidates(string name)
    {
        yield return LabelOf(name);
        var parts = Words(name, atSpaces: false);
        if (parts.Count > 1) yield return Capitals(parts.Take(MaxLabel).Select(p => p[0]));
        var all = parts.SelectMany(p => p).ToList();
        var first = all.Count == 0 ? "?" : Capitals(all.Take(1));
        var two = all.Count < 2 ? first : Capitals(all.Take(2));
        if (all.Count > 2 && Rune.IsDigit(all[^1])) yield return two + all[^1];
        // another letter of the name reads as a name, a number as a second one of the same
        foreach (var rune in all.Skip(2).Where(r => !Rune.IsDigit(r))) yield return Capitals([all[0], rune]);
        for (var n = 2; n <= 9; n++) yield return two + n.ToString(CultureInfo.InvariantCulture);
        for (var n = 10; n <= 99; n++) yield return first + n.ToString(CultureInfo.InvariantCulture);
    }

    private static string Capitals(IEnumerable<Rune> runes) => string.Concat(runes.Select(r => Rune.ToUpperInvariant(r).ToString()));

    /// <summary>The words of a name as their letters and digits, without the fillers (all of them when there is nothing else); atSpaces: only a space parts them, else every other sign does too.</summary>
    private static List<List<Rune>> Words(string name, bool atSpaces)
    {
        var words = new List<List<Rune>>();
        var open = false;
        foreach (var rune in name.Normalize(NormalizationForm.FormC).EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune)) { open = false; continue; }
            if (!Rune.IsLetter(rune) && Rune.GetUnicodeCategory(rune) != UnicodeCategory.DecimalDigitNumber) { if (!atSpaces) open = false; continue; }
            if (!open) { words.Add([]); open = true; }
            words[^1].Add(rune);
        }
        var telling = words.Where(w => !Fillers.Contains(string.Concat(w.Select(r => Rune.ToLowerInvariant(r).ToString())))).ToList();
        return telling.Count > 0 ? telling : words;
    }

    /// <summary>The same mark written straight into a cell (no object per row).</summary>
    public static void Write(ref Html h, string key, string name, string sign, int? colour = null, string? label = null, bool small = false)
    {
        h.Open(Tag.Span); h.Class("mk"u8); h.Class("cat-" + ColourOf(key, colour).ToString(CultureInfo.InvariantCulture)); if (small) h.Class("mk-s"u8);
        h.Set(Attr.Data("l"), LabelOf(name, label)); h.Set(Attr.AriaHidden, "true");
        h.Open(Tag.I); Icon.Write(ref h, sign); h.Close(Tag.I);
        h.Close(Tag.Span);
    }

    public void Write(ref Html h) => Write(ref h, key, name, sign, Colour, Label, Small);
}
