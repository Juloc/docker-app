using System.Text;

namespace Base.Ui;

/// <summary>
/// What a person chose under a chart, read from the query of the page: the range (<c>{key}-r=30d</c>) and which series are on (<c>{key}-s=10111</c>, one digit per series, all on when absent; never all off). The page builds its chart
/// from <see cref="Range"/> and <see cref="Active"/> and writes <see cref="Select"/> under it: the same links work without script and, with script, swap the chart in place (<see cref="ChartSelect"/>).
/// </summary>
public sealed class ChartPick
{
    /// <summary>The ranges the base knows words for (text keys <c>chart.range.7d</c>, <c>.30d</c>, <c>.12m</c>).</summary>
    public static readonly IReadOnlyList<string> Ranges = ["7d", "30d", "12m"];

    private readonly bool[] _on;

    private ChartPick(string key, string range, bool[] on) { Key = key; Range = range; _on = on; }

    /// <summary>The name of the chart in the query (letters, digits and dashes).</summary>
    public string Key { get; }

    /// <summary>The chosen range, one of <see cref="Ranges"/> (or of the list given to <see cref="Read"/>).</summary>
    public string Range { get; }

    /// <summary>The indexes of the series that are on, in order (never empty).</summary>
    public IReadOnlyList<int> Active => Enumerable.Range(0, _on.Length).Where(i => _on[i]).ToArray();

    /// <summary>Reads the choice: an unknown range is the one at <paramref name="defaultRange"/>, a mask of the wrong length or with no digit 1 is all on.</summary>
    public static ChartPick Read(string key, Func<string, string?> query, int seriesCount, int defaultRange = 2, IReadOnlyList<string>? ranges = null)
    {
        ranges ??= Ranges;
        var r = query(key + "-r");
        var range = r is not null && ranges.Contains(r) ? r : ranges[Math.Clamp(defaultRange, 0, ranges.Count - 1)];
        var on = new bool[seriesCount];
        var m = query(key + "-s");
        if (m is not null && m.Length == seriesCount && m.All(c => c is '0' or '1') && m.Contains('1')) for (var i = 0; i < on.Length; i++) on[i] = m[i] == '1';
        else Array.Fill(on, true);
        return new ChartPick(key, range, on);
    }

    private string Mask(int flip)
    {
        var copy = (bool[])_on.Clone();
        if (flip >= 0) copy[flip] = !copy[flip];
        if (!copy.Contains(true)) copy = (bool[])_on.Clone();            // the last series cannot be switched off
        return new string(copy.Select(b => b ? '1' : '0').ToArray());
    }

    /// <summary>The selector: the ranges, then one chip per series (<paramref name="names"/> in the order of the series; the colour of a chip is its index). <paramref name="path"/> is the page's path, <paramref name="preserve"/> the rest of its query (<c>group=charts</c>) that every link keeps.</summary>
    public ChartSelect Select(string path, string? preserve, IReadOnlyList<string> names, IReadOnlyList<string>? ranges = null, IReadOnlyList<int>? colours = null)
    {
        ranges ??= Ranges;
        string Href(string range, string mask)
        {
            var q = new StringBuilder(path).Append('?');
            if (!string.IsNullOrEmpty(preserve)) q.Append(preserve).Append('&');
            return q.Append(Key).Append("-r=").Append(range).Append('&').Append(Key).Append("-s=").Append(mask).Append('#').Append(Key).ToString();
        }
        var now = Mask(-1);
        var range = ranges.Select(r => new ChartChoice(r, Href(r, now), r == Range) { LabelKey = "chart.range." + r }).ToArray();
        var series = names.Select((n, i) => new ChartChoice(n, Href(Range, Mask(i)), _on[i]) { Colour = colours is not null && i < colours.Count ? colours[i] : i }).ToArray();
        return new ChartSelect(range, series);
    }
}
