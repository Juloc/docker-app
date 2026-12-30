using System.Globalization;
using System.Text;

namespace Base.Ui;

/// <summary>
/// One layer of a <see cref="Chart"/>: the name that stands in the legend, the tip and the chart's sentence, and the category colour 0 to 9 (<c>--cat-n</c>); without one the series takes its own index. The name is words of the data (a plain text, encoded
/// when written) or, made with <see cref="Keyed"/>, a text key of the person's language (the page's <c>Define</c> has no text set; the sentence of the chart takes the key's words as a value).
/// </summary>
public readonly record struct ChartSeries(string Label, int Colour = -1, string Tone = "")
{
    /// <summary>The key of the name, when it is a text of the base or the app; it wins over <see cref="Label"/>.</summary>
    public string? LabelKey { get; init; }

    /// <summary>A series whose name is a text key: <c>ChartSeries.Keyed("stats.allowed", 1)</c>.</summary>
    public static ChartSeries Keyed(string labelKey, int colour = -1, string tone = "") => new("", colour, tone) { LabelKey = labelKey };

    /// <summary>A category colour 0 to 9 (<c>--cat-n</c>, as <c>Spark</c> and <c>Lead</c> take it) in place of the chart colour; null keeps <see cref="Colour"/>. A <see cref="Tone"/> wins over both.</summary>
    public int? Cat { get; init; }

    internal void WriteName(ref Html h) => PartWords.Put(ref h, LabelKey, Label);

    /// <summary>The name as plain text, for the sentence of the chart.</summary>
    internal string NameIn(in Html h) => LabelKey is { } key ? h.Plain(key) : Label;
}

/// <summary>How a <see cref="Chart"/> draws its series: stacked <see cref="Area"/> layers (the default), <see cref="Bars"/> (a group of vertical bars per point, one bar per series side by side), <see cref="BarsHorizontal"/> (one row per point, a bar per series), their stacked forms <see cref="BarsStacked"/> and <see cref="BarsHorizontalStacked"/> (one bar per point, the series on top of each other), <see cref="Lines"/> (one smooth line per series with dots) and <see cref="Donut"/> (one ring: each series is a slice of its total over all points).</summary>
public enum ChartKind { Area, Bars, BarsHorizontal, BarsStacked, BarsHorizontalStacked, Lines, Donut }

/// <summary>
/// The two forms of a chart of parts of a whole (<see cref="ChartKind.Donut"/>, decision 1012): one straight <see cref="Groove"/> with the parts side by side and their values large under it, the standard,
/// or a <see cref="Ring"/> in a set-in groove with a raised disc in the middle, for a place that is about as high as it is wide.
/// </summary>
public enum ChartParts { Groove, Ring }

/// <summary>Where the legend of a <see cref="Chart"/> stands: over the plot (default), under it, under it with the last series first (read in the order of the series), or not at all (the page says in words what the series are).</summary>
public enum ChartLegend { Over, Under, UnderReversed, None }

/// <summary>One place on the x axis: its label, the title the tip shows (the label when null) and one value per series, in the order of the series. In a chart of lines a value that is not a number (<see cref="double.NaN"/>) is a gap: no value on that day (decision 948).</summary>
public readonly record struct ChartPoint(string Label, double[] Values, string? Title = null)
{
    /// <summary>The title of the tip as a text key of the person's language (an hour "00-01" from <c>{from}</c> and <c>{to}</c>); wins over <see cref="Title"/>. Translated when written, so the page's <c>Define</c> needs no text set.</summary>
    public string? TitleKey { get; init; }

    /// <summary>The words of the data in the text of <see cref="TitleKey"/>, each encoded: <c>TitleValues = [("from", "00:00"), ("to", "01:00")]</c>. The array is the page's.</summary>
    public (string Name, string Value)[]? TitleValues { get; init; }

    /// <summary>The day this place stands for (decision 522): the chart writes its label as the axis form of the language (<c>19 Oct</c>, German <c>19. Okt.</c>) and, when <see cref="TitleKey"/> has no <see cref="TitleValues"/>, the tip's <c>{date}</c> as the short date. <see cref="Label"/> is then only a fallback.</summary>
    public DateOnly? Day { get; init; }
}

/// <summary>
/// Where the value axis of a chart of lines (<see cref="ChartKind.Lines"/>) starts and ends, when it is not from zero: <see cref="Close"/> to the values, or <see cref="Between"/> two numbers. Other kinds add up from zero and take no scale.
/// The axis then writes its numbers at the bottom and the top too, so a scale that does not begin at zero is plain to see.
/// </summary>
public sealed class ChartScale
{
    private ChartScale(double? from, double? to) { From = from; To = to; }

    /// <summary>The lower end that was asked for; null for <see cref="Close"/>.</summary>
    public double? From { get; }

    /// <summary>The upper end that was asked for; null for <see cref="Close"/>.</summary>
    public double? To { get; }

    /// <summary>Round steps around the values and the target lines, with some room above and below; never below zero when no value is negative.</summary>
    public static ChartScale Close { get; } = new(null, null);

    /// <summary>From <paramref name="from"/> to <paramref name="to"/>. A value or a target outside makes the scale wider (to a round number), so nothing is ever outside the picture.</summary>
    public static ChartScale Between(double from, double to)
    {
        if (!double.IsFinite(from) || !double.IsFinite(to) || !(from < to)) throw new ArgumentException("A scale goes from a number to a larger one.", nameof(to));
        return new(from, to);
    }
}

/// <summary>
/// A line across the plot of a <see cref="Chart"/> at one value (a goal, a limit), with its name: plain words of the data (encoded when written) or, made with <see cref="Keyed"/>, a text key. Without a name it is called "Target".
/// In a horizontal bar chart the values run to the right, so the line stands upright.
/// </summary>
public readonly record struct ChartTarget(double Value, string Label = "")
{
    /// <summary>The key of the name, when it is a text of the base or the app; it wins over <see cref="Label"/>.</summary>
    public string? LabelKey { get; init; }

    /// <summary>A target whose name is a text key: <c>ChartTarget.Keyed("goal.weight", 80)</c>.</summary>
    public static ChartTarget Keyed(string labelKey, double value) => new(value) { LabelKey = labelKey };

    internal string NameIn(in Html h) => LabelKey is { } key ? h.Plain(key) : string.IsNullOrEmpty(Label) ? h.Plain("chart.goal") : Label;
}

/// <summary>
/// The arithmetic of a chart, pure and tested: the top of the scale, the smooth curve through the points and the closed path of a layer. Ported from <c>chart()</c> of 0.x; the same numbers draw the same picture.
/// </summary>
public static class ChartMath
{
    /// <summary>
    /// The top of the scale: four equal steps, each a round number (1 to 10 times a power of ten, in round steps); whole numbers when the data are whole (counts), so no guide reads "1.5".
    /// A chart of nothing (no value above zero) has the scale 0 to 4.
    /// </summary>
    public static double NiceMax(double value, bool whole)
    {
        if (!(value > 0)) return 4;
        var raw = value / 4;
        var e = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        foreach (var m in Steps)
        {
            var step = m * e;
            if (step < raw || (whole && Math.Abs(step - Math.Round(step)) > 1e-9)) continue;
            return 4 * step;
        }
        return 4 * 10 * e;
    }

    /// <summary>
    /// The top of the scale with air above the highest value: <see cref="NiceMax"/> of the value plus 8 %, so the tallest bar or line never touches the top edge of the plot.
    /// </summary>
    public static double TopWithRoom(double value, bool whole) => NiceMax(value * 1.08, whole);

    /// <summary>
    /// The scale close to the values from <paramref name="low"/> to <paramref name="high"/>: four equal round steps, the lower end a multiple of the step, some room (8 % of the span) above and below. When <paramref name="low"/> is not negative the scale is not either.
    /// </summary>
    public static (double From, double To) CloseScale(double low, double high, bool whole)
    {
        if (!double.IsFinite(low) || !double.IsFinite(high)) (low, high) = (0, 0);
        var size = Math.Max(Math.Abs(low), Math.Abs(high));
        // all equal (or different only in the last digits): room by the size of the value
        var pad = high - low > size * 1e-9 ? (high - low) * 0.08 : size * 0.05;
        if (!(pad > 0)) pad = 1;
        var bottom = low - pad;
        if (low >= 0 && bottom < 0) bottom = 0;
        return RoundScale(bottom, high + pad, whole);
    }

    /// <summary>The smallest four round steps that hold <paramref name="low"/> to <paramref name="high"/> (which is above it), the lower end a multiple of the step.</summary>
    public static (double From, double To) RoundScale(double low, double high, bool whole)
    {
        var raw = high / 4 - low / 4;
        var first = raw > 0 ? (int)Math.Floor(Math.Log10(raw)) : 0;
        for (var k = first; k <= 308; k++)
        {
            var e = Math.Pow(10, k);
            foreach (var m in Steps)
            {
                var step = m * e;
                if (step < raw || (whole && (step < 1 || Math.Abs(step - Math.Round(step)) > 1e-9))) continue;
                var from = Math.Floor(low / step) * step;
                var to = from + 4 * step;
                if (from <= low && to >= high && to > from) return (from, to);
            }
        }
        return (low, high);        // the edge of what a double holds
    }

    /// <summary>
    /// Which points of a line or area chart get an axis label: from the first, at one even step (12 points: every 3rd; 7 points: every 2nd), at most <see cref="Chart.MaxLabels"/>,
    /// and always the last one, today mostly: beside the one before it when at least half a step lies between, else in its place.
    /// </summary>
    public static int[] AxisIndices(int n)
    {
        if (n <= 1) return n == 1 ? [0] : [];
        var step = (n - 1 + Chart.MaxLabels - 2) / (Chart.MaxLabels - 1);
        var at = Enumerable.Range(0, (n - 1) / step + 1).Select(k => k * step).ToList();
        var left = n - 1 - at[^1];
        if (left == 0) return [.. at];
        if (left * 2 < step) at.RemoveAt(at.Count - 1);
        at.Add(n - 1);
        return [.. at];
    }

    private static readonly double[] Steps = [1, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10];

    /// <summary>
    /// The smooth curve through points (x ascending) as cubic segments <c>[c1x, c1y, c2x, c2y, x, y]</c>: monotone, so a layer never swings below the one under it (Fritsch-Carlson, as 0.x drew it).
    /// Fewer than two points have no segment.
    /// </summary>
    public static double[][] Curve(ReadOnlySpan<(double X, double Y)> pts)
    {
        var n = pts.Length;
        if (n < 2) return [];
        var dx = new double[n - 1];
        var slope = new double[n - 1];
        var m = new double[n];
        for (var i = 0; i < n - 1; i++) { dx[i] = pts[i + 1].X - pts[i].X; slope[i] = (pts[i + 1].Y - pts[i].Y) / dx[i]; }
        m[0] = slope[0];
        m[n - 1] = slope[n - 2];
        for (var i = 1; i < n - 1; i++) m[i] = slope[i - 1] * slope[i] <= 0 ? 0 : (slope[i - 1] + slope[i]) / 2;
        for (var i = 0; i < n - 1; i++)
        {
            if (slope[i] == 0) { m[i] = 0; m[i + 1] = 0; continue; }
            var a = m[i] / slope[i];
            var b = m[i + 1] / slope[i];
            var s = a * a + b * b;
            if (s > 9) { var k = 3 / Math.Sqrt(s); m[i] = k * a * slope[i]; m[i + 1] = k * b * slope[i]; }
        }
        var result = new double[n - 1][];
        for (var i = 0; i < n - 1; i++)
            result[i] = [pts[i].X + dx[i] / 3, pts[i].Y + m[i] * dx[i] / 3, pts[i + 1].X - dx[i] / 3, pts[i + 1].Y - m[i + 1] * dx[i] / 3, pts[i + 1].X, pts[i + 1].Y];
        return result;
    }

    /// <summary>Share of a category slot the bars of one point take together; the rest is the gap between two points.</summary>
    public const double BarGroupShare = 0.72;

    /// <summary>
    /// Where one bar stands along the category axis, in the 0 to 100 of the plot: the axis is cut in <paramref name="groups"/> equal slots, the bars of a point share <see cref="BarGroupShare"/> of its slot, centred, side by side in the order of the series.
    /// </summary>
    public static (double Start, double Size) BarSlot(int group, int groups, int bar, int bars)
    {
        var slot = 100.0 / groups;
        var width = slot * BarGroupShare;
        var size = width / bars;
        return (group * slot + (slot - width) / 2 + bar * size, size);
    }

    /// <summary>
    /// The length of every part of a whole on a path of 100: its share, but never shorter than <paramref name="min"/> (a part of 1 % is still seen; with too many parts for that, all get the same). The others give the room in proportion, the lengths add up to 100;
    /// a value of nothing (or below) has no length.
    /// </summary>
    public static double[] PartLengths(IReadOnlyList<double> values, double min)
    {
        var result = new double[values.Count];
        var count = values.Count(v => v > 0);
        if (count == 0) return result;
        min = Math.Min(min, 100.0 / count);
        var small = new bool[values.Count];
        for (var again = true; again;)
        {
            again = false;
            var rest = 100 - min * small.Count(x => x);
            var sum = 0.0;
            for (var i = 0; i < values.Count; i++) if (values[i] > 0 && !small[i]) sum += values[i];
            for (var i = 0; i < values.Count; i++)
            {
                if (!(values[i] > 0)) continue;
                result[i] = small[i] ? min : values[i] / sum * rest;
                if (!small[i] && result[i] < min) { small[i] = true; again = true; }
            }
        }
        return result;
    }

    /// <summary>The share of every part in whole percent, adding up to 100 (the largest remainders are rounded up); all 0 for a whole of nothing.</summary>
    public static int[] PartShares(IReadOnlyList<double> values)
    {
        var result = new int[values.Count];
        var sum = values.Sum(v => Math.Max(0, v));
        if (!(sum > 0)) return result;
        var exact = values.Select(v => Math.Max(0, v) / sum * 100).ToArray();
        for (var i = 0; i < result.Length; i++) result[i] = (int)Math.Floor(exact[i]);
        foreach (var i in Enumerable.Range(0, result.Length).OrderByDescending(i => exact[i] - result[i]).Take(100 - result.Sum())) result[i]++;
        return result;
    }

    /// <summary>A column is 54 % as wide as its slot, at least 8 and at most 56 px (decision 1012); two series side by side share it. <c>ChartForms.css</c> writes the same numbers.</summary>
    public const double ColumnShare = 0.54, ColumnMin = 8, ColumnMax = 56;

    /// <summary>The width in px of the column (or of the columns together) in a slot <paramref name="slot"/> px wide.</summary>
    public static double ColumnWidth(double slot) => Math.Clamp(slot * ColumnShare, ColumnMin, ColumnMax);

    /// <summary>The top of a chart of columns: just above the highest value (8 % of the plot stays air), so the grooves of form B are never mostly empty. It is no round number; <see cref="ColumnGuides"/> are. A chart of nothing has 0 to 4.</summary>
    public static double ColumnTop(double value) => value > 0 ? value / 0.92 : 4;

    /// <summary>The guide lines of a chart of columns: the multiples of one round step (whole for counts) up to <paramref name="top"/>, about four of them.</summary>
    public static double[] ColumnGuides(double top, bool whole)
    {
        var raw = top / 4;
        var e = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var step = 0.0;
        for (; step == 0; e *= 10)
            foreach (var m in Steps)
                if (m * e >= raw * (1 - 1e-9) && (!whole || (m * e >= 1 && Math.Abs(m * e - Math.Round(m * e)) <= 1e-9))) { step = m * e; break; }
        var count = (int)Math.Floor(top / step + 1e-9);
        return Enumerable.Range(1, count).Select(k => k * step).ToArray();
    }

    /// <summary>The length of a bar along the value axis, in the 0 to 100 of the plot (a value below zero has none, one above the top is cut at it).</summary>
    public static double BarLength(double value, double top) => value > 0 ? Math.Min(100, value / top * 100) : 0;

    /// <summary>A number in a path: two decimals at most, no trailing zeros, always with a point.</summary>
    public static string Num(double v)
    {
        var r = Math.Round(v, 2);
        return (r == 0 ? 0 : r).ToString("0.##", CultureInfo.InvariantCulture);
    }

    /// <summary>The closed path of one layer: along its top, back along its bottom.</summary>
    public static string LayerPath(ReadOnlySpan<(double X, double Y)> top, ReadOnlySpan<(double X, double Y)> bottom)
    {
        var sb = new StringBuilder(64 + top.Length * 48);
        sb.Append('M').Append(Num(top[0].X)).Append(' ').Append(Num(top[0].Y));
        foreach (var s in Curve(top)) { sb.Append('C'); for (var i = 0; i < 6; i++) { if (i > 0) sb.Append(' '); sb.Append(Num(s[i])); } }
        var last = bottom[^1];
        sb.Append('L').Append(Num(last.X)).Append(' ').Append(Num(last.Y));
        var back = Curve(bottom);
        for (var i = back.Length - 1; i >= 0; i--)
        {
            var s = back[i];
            var from = bottom[i];
            sb.Append('C').Append(Num(s[2])).Append(' ').Append(Num(s[3])).Append(' ').Append(Num(s[0])).Append(' ').Append(Num(s[1])).Append(' ').Append(Num(from.X)).Append(' ').Append(Num(from.Y));
        }
        return sb.Append('Z').ToString();
    }

    /// <summary>
    /// A plate (form Plate of an area, decision 953): along the top curve with a rounded shoulder at both ends (2.5 wide, <paramref name="ry"/> high, in the 0 to 100 of the plot), down to the floor (100) with rounded corners
    /// (1.2 wide, half as high). <c>ChartStack.js</c> draws the same.
    /// </summary>
    public static string PlatePath(ReadOnlySpan<(double X, double Y)> top, double ry)
    {
        const double rx = 2.5, low = 1.2;
        var curve = Curve(top);
        var segs = new (double X, double Y)[curve.Length][];
        var from = top[0];
        for (var i = 0; i < curve.Length; i++)
        {
            var c = curve[i];
            segs[i] = [from, (c[0], c[1]), (c[2], c[3]), (c[4], c[5])];
            from = (c[4], c[5]);
        }
        var first = top[0];
        var last = top[^1];
        segs[0] = Cut(segs[0], Math.Min(0.5, rx / (segs[0][3].X - segs[0][0].X)), keepRight: true);
        segs[^1] = Cut(segs[^1], 1 - Math.Min(0.5, rx / (segs[^1][3].X - segs[^1][0].X)), keepRight: false);
        var down = Math.Max(0, Math.Min(ry, 100 - first.Y));
        var downEnd = Math.Max(0, Math.Min(ry, 100 - last.Y));
        var round = Math.Max(0, Math.Min(ry / 2, 100 - first.Y - down));
        var roundEnd = Math.Max(0, Math.Min(ry / 2, 100 - last.Y - downEnd));
        var sb = new StringBuilder(160 + top.Length * 48);
        sb.Append('M').Append(Num(first.X)).Append(' ').Append(Num(first.Y + down));
        sb.Append('Q').Append(Num(first.X)).Append(' ').Append(Num(first.Y)).Append(' ').Append(Num(segs[0][0].X)).Append(' ').Append(Num(segs[0][0].Y));
        foreach (var g in segs) { sb.Append('C'); for (var k = 1; k < 4; k++) { if (k > 1) sb.Append(' '); sb.Append(Num(g[k].X)).Append(' ').Append(Num(g[k].Y)); } }
        sb.Append('Q').Append(Num(last.X)).Append(' ').Append(Num(last.Y)).Append(' ').Append(Num(last.X)).Append(' ').Append(Num(last.Y + downEnd));
        sb.Append('L').Append(Num(last.X)).Append(' ').Append(Num(100 - roundEnd));
        sb.Append('Q').Append(Num(last.X)).Append(" 100 ").Append(Num(last.X - low)).Append(" 100");
        sb.Append('L').Append(Num(first.X + low)).Append(" 100");
        sb.Append('Q').Append(Num(first.X)).Append(" 100 ").Append(Num(first.X)).Append(' ').Append(Num(100 - round));
        return sb.Append('Z').ToString();
    }

    // one half of a cubic cut at t (de Casteljau)
    private static (double X, double Y)[] Cut((double X, double Y)[] p, double t, bool keepRight)
    {
        static (double X, double Y) Mid((double X, double Y) a, (double X, double Y) b, double t) => (a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
        var q0 = Mid(p[0], p[1], t); var q1 = Mid(p[1], p[2], t); var q2 = Mid(p[2], p[3], t);
        var r0 = Mid(q0, q1, t); var r1 = Mid(q1, q2, t);
        var s = Mid(r0, r1, t);
        return keepRight ? [s, r1, q2, p[3]] : [p[0], q0, r0, s];
    }

    /// <summary>The open path of a smooth line through the points (the same curve as a layer's edge).</summary>
    public static string LinePath(ReadOnlySpan<(double X, double Y)> pts)
    {
        var sb = new StringBuilder(32 + pts.Length * 48);
        sb.Append('M').Append(Num(pts[0].X)).Append(' ').Append(Num(pts[0].Y));
        foreach (var c in Curve(pts)) { sb.Append('C'); for (var i = 0; i < 6; i++) { if (i > 0) sb.Append(' '); sb.Append(Num(c[i])); } }
        return sb.ToString();
    }

    /// <summary>As <see cref="Format(double, string)"/>, with up to <paramref name="decimals"/> decimals: a scale with steps below a hundredth would else write the same number on every guide.</summary>
    internal static string Format(double value, string language, int decimals) =>
        decimals <= 2 ? Format(value, language) : value.ToString("#,##0." + new string('#', decimals), language is "de" or "id" ? German : NumberFormatInfo.InvariantInfo);

    /// <summary>How many decimals (2 to 15) it takes to write a step of a scale.</summary>
    internal static int Decimals(double step)
    {
        var d = 2;
        while (d < 15 && Math.Abs(step - Math.Round(step, d)) > step * 1e-6) d++;
        return d;
    }

    private static readonly NumberFormatInfo German = new() { NumberDecimalSeparator = ",", NumberGroupSeparator = "." };

    /// <summary>A value as the chart writes it when the page gave no format: whole numbers without decimals, else two at most, in the language's own way (a comma in German and Indonesian). Written by hand because the app may run without globalization data.</summary>
    public static string Format(double value, string language)
    {
        var info = language is "de" or "id" ? German : NumberFormatInfo.InvariantInfo;
        return Math.Abs(value - Math.Round(value)) < 1e-9 ? Math.Round(value).ToString("#,##0", info) : value.ToString("#,##0.##", info);
    }
}

/// <summary>
/// A chart (<c>chart()</c> of 0.x) drawn on the server, by default stacked areas; with <see cref="Kind"/> it is vertical or horizontal bars, one per series side by side, scaled by the highest single value: smooth layers (the first series is the bottom one), three faint guide lines with their numbers, an axis of up to five labels, a legend and
/// a sentence that sums it up for a screen reader, with a table of every value (hidden, read by a screen reader and by the script). The colours are the category colours (<c>--cat-n</c>), as classes.
/// Without script that is the whole chart. With script (<c>Chart.js</c>) a dark tip with every value of a place follows the pointer, a tap and the arrow keys, with a dashed cursor. The legend keys become buttons
/// that hide or show the layer of a series (<c>aria-pressed</c>, keyboard); the scale stays as the server drew it and the layers that stay are stacked again from 0 (decision 534: data-top on the svg, data-v on a layer), and the hidden table keeps every value. Without script the legend is plain text.
/// A page that wants the scale recomputed for other series still does it on the server (a link with another query, D1).
/// </summary>
/// <param name="id">The id of the chart on its page (the summary is tied to the plot by it).</param>
/// <param name="series">The layers, the first at the bottom.</param>
/// <param name="points">The places on the x axis in order, each with one value per series.</param>
public sealed partial class Chart(string id, IReadOnlyList<ChartSeries> series, IReadOnlyList<ChartPoint> points) : IComponent
{
    public const int MinHeight = 100, MaxHeight = 400, HeightStep = 10, DefaultHeight = 190, MaxLabels = 5, MaxBarLabels = 12;

    /// <summary>The title (a text key); null for a chart without a head.</summary>
    public string? TitleKey { get; init; }

    /// <summary>What stands at the right of the title: tabs, a link bar.</summary>
    public IComponent? Actions { get; init; }

    /// <summary>Opt-in: the head wraps with its actions behind the title (a <see cref="TagRow"/>), and the plot grows on a very wide window (280 px from 1600 px, 380 px from 2200 px).</summary>
    public bool Tall { get; init; }

    /// <summary>What stands in place of the plot when there is no value: the app's own sentence (an <see cref="EmptyState"/> with Compact), else the base's (decision 810).</summary>
    public IComponent? Empty { get; init; }

    /// <summary>How a value is written (the legend, the guide numbers, the tip). Null: whole numbers or two decimals, in the language of the request.</summary>
    public Func<double, string>? Format { get; init; }

    /// <summary>How the series are drawn (default stacked areas). The bars start at zero and are scaled by the highest single value, not by the sum.</summary>
    public ChartKind Kind { get; init; } = ChartKind.Area;

    /// <summary>The form of bars, horizontal bars decision 953: <c>App</c> (default) reads <see cref="Look.Forms"/>.</summary>
    public PartForm Form { get; init; } = PartForm.App;

    /// <summary>The highest column of a chart of columns with one series is orange (decision 1012); off unless the page asks.</summary>
    public bool MarkHighest { get; init; }

    /// <summary>The look of a chart of parts (<see cref="ChartKind.Donut"/>): see <see cref="ChartParts"/>.</summary>
    public ChartParts Parts { get; init; }

    /// <summary>The form of an area chart (decision 953): <c>App</c> (default) reads <see cref="Look.Forms"/>, which says <c>Plate</c> unless the app says else.</summary>
    public AreaForm AreaForm { get; init; } = AreaForm.App;

    /// <summary>The chart stands on a card of the page's own and has no plate of its own: no ground, no shadow, no room around it (decision 1152). Default false.</summary>
    public bool Bare { get; init; }

    /// <summary>A <see cref="Bare"/> chart lets what reaches out of it be seen (a tip, a name of a line). True cuts it at the edge of the chart, as the plate does: for a chart with many places in a narrow column, whose hidden
    /// table would else widen the page. Default false; without <see cref="Bare"/> the plate cuts anyway.</summary>
    public bool Clipped { get; init; }

    /// <summary>Where the legend stands (decision 1152), see <see cref="ChartLegend"/>. A chart of parts (<see cref="ChartKind.Donut"/>) keeps its own.</summary>
    public ChartLegend Legend { get; init; }

    /// <summary>The data selector under the chart (<see cref="ChartSelect"/>): range and series as links, swapped in place with script.</summary>
    public IComponent? Select { get; init; }

    /// <summary>Where the value axis starts and ends, only for <see cref="ChartKind.Lines"/> (another kind throws when written); null starts at zero. <c>Scale = ChartScale.Close</c> for a course that would be a flat line from zero.</summary>
    public ChartScale? Scale { get; init; }

    /// <summary>Lines across the plot with their names (a goal, a limit), at most <see cref="MaxTargets"/>; the scale holds them. Not for a donut, and below zero only with a <see cref="Scale"/>.</summary>
    public IReadOnlyList<ChartTarget>? Targets { get; init; }

    /// <summary>The most target lines of one chart: more names do not fit beside each other on the lowest plot.</summary>
    public const int MaxTargets = 6;

    /// <summary>The height of the plot in px: a multiple of 10 from 100 to 400 (a class of the stylesheet, since a page may not write a style).</summary>
    public int Height { get; init; } = DefaultHeight;

    public static bool IsHeight(int px) => px is >= MinHeight and <= MaxHeight && px % HeightStep == 0;

    public void Write(ref Html h)
    {
        // places that stand for a day get their labels in the language of the page (decision 522): the chart is written again with those
        var withDays = false;
        for (var i = 0; i < points.Count && !withDays; i++) withDays = points[i].Day is not null;
        if (withDays)
        {
            var spec = h.Texts.Format;
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(h.Context.Now, h.Context.Zone).DateTime);
            var made = new ChartPoint[points.Count];
            Span<char> b = stackalloc char[Base.Ui.Format.BufferSize];
            for (var i = 0; i < made.Length; i++)
            {
                var p = points[i];
                if (p.Day is not { } day) { made[i] = p; continue; }
                var label = new string(b[..Base.Ui.Format.Axis(b, day, spec)]);
                var shortDate = new string(b[..Base.Ui.Format.ShortDate(b, day, today, spec)]);
                made[i] = p with { Label = label, TitleValues = p.TitleValues ?? (p.TitleKey is not null ? [("date", shortDate)] : null), Day = null };
            }
            new Chart(id, series, made) { TitleKey = TitleKey, Actions = Actions, Format = Format, Kind = Kind, Height = Height, Select = Select, Empty = Empty, Scale = Scale, Targets = Targets, Form = Form, AreaForm = AreaForm, Parts = Parts, MarkHighest = MarkHighest, Bare = Bare, Clipped = Clipped, Legend = Legend, Tall = Tall }.Write(ref h);
            return;
        }
        if (series.Count == 0) throw new ArgumentException("A chart has at least one series.", nameof(series));
        if (!IsHeight(Height) && Height != DefaultHeight) throw new ArgumentOutOfRangeException(nameof(Height), "The plot is a multiple of 10 px from 100 to 400.");
        for (var i = 0; i < points.Count; i++)
            if (points[i].Values.Length != series.Count) throw new ArgumentException($"The point '{points[i].Label}' has {points[i].Values.Length} values for {series.Count} series.", nameof(points));

        if (Scale is not null && Kind != ChartKind.Lines) throw new ArgumentException($"Only a chart of lines can start away from zero: a chart of kind {Kind} takes no Scale.", nameof(Scale));
        var targets = Targets ?? [];
        if (targets.Count > 0 && Kind == ChartKind.Donut) throw new ArgumentException("A donut has no axis for a target line.", nameof(Targets));
        if (targets.Count > MaxTargets) throw new ArgumentException($"A chart has at most {MaxTargets} target lines.", nameof(Targets));
        foreach (var t in targets)
            if (!double.IsFinite(t.Value) || (Scale is null && t.Value < 0)) throw new ArgumentException("A target is a number; one below zero needs a chart of lines with a Scale.", nameof(Targets));
        for (var s = 0; s < series.Count; s++)
            if (series[s].Cat is < 0 or > 9) throw new ArgumentOutOfRangeException(nameof(series), "A category colour is 0 to 9.");

        var lang = h.Texts.Language;
        var format = Format ?? (v => ChartMath.Format(v, lang));
        var n = points.Count;
        var whole = true;
        var topSum = 0.0;
        for (var i = 0; i < n && whole; i++) foreach (var v in points[i].Values) if (Math.Abs(v - Math.Round(v)) > 1e-9) { whole = false; break; }
        var bars = Kind is ChartKind.Bars or ChartKind.BarsHorizontal or ChartKind.BarsStacked or ChartKind.BarsHorizontalStacked;
        var area = PartForms.Of(AreaForm, h.Forms.Area);
        var stacked = Kind is ChartKind.BarsStacked or ChartKind.BarsHorizontalStacked || (Kind == ChartKind.Area && area != AreaForm.Band);      // a band draws every series on its own
        var lines = Kind == ChartKind.Lines;
        var horizontal = Kind is ChartKind.BarsHorizontal or ChartKind.BarsHorizontalStacked;
        // one series stands in grooves, several side by side are plates (decision 1012), unless the app or the chart says else
        var formB = bars && PartForms.Of(Form, horizontal ? h.Forms.Rows : h.Forms.Bars, series.Count == 1 ? PartForm.B : PartForm.A) == PartForm.B;
        for (var i = 0; i < n; i++) { var sum = 0.0; foreach (var v in points[i].Values) { if (!stacked) { if (v > sum) sum = v; } else sum += v; } if (sum > topSum) topSum = sum; }
        foreach (var t in targets) { if (t.Value > topSum) topSum = t.Value; whole &= Math.Abs(t.Value - Math.Round(t.Value)) <= 1e-9; }
        var from = 0.0;
        double top;
        var columns = Kind is ChartKind.Bars or ChartKind.BarsStacked;
        if (columns) top = ChartMath.ColumnTop(topSum);
        else if (Scale is null || n == 0) top = ChartMath.TopWithRoom(topSum, whole);
        else
        {
            (from, top) = ScaleOf(Scale, targets, whole);
            if (Format is null)
            {
                var decimals = ChartMath.Decimals(top / 4 - from / 4);
                format = v => ChartMath.Format(v, lang, decimals);
            }
        }

        var guides = columns && n > 0 ? ChartMath.ColumnGuides(top, whole) : null;       // the guides of columns stand at round values, the top is just above the highest one

        h.Use("c/Chart.js");
        h.Use("c/ChartForms.css");
        h.Open(Tag.Figure); h.Class("panel"u8); h.Class("chart"u8);
        if (Tall) { h.Use("c/ChartTall.css"); h.Class("plot-tall"u8); }
        if (Bare || Legend is ChartLegend.Under or ChartLegend.UnderReversed) h.Use("c/ChartPlace.css");
        if (Bare) h.Class("ch-bare"u8);
        if (Bare && Clipped) h.Class("ch-clip"u8);
        if (Legend is ChartLegend.Under or ChartLegend.UnderReversed) h.Class("ch-under"u8);
        if (Legend == ChartLegend.UnderReversed) h.Class("ch-under-rev"u8);
        h.Set(Attr.Id, id);
        if (TitleKey is not null || Actions is not null)
        {
            h.Open(Tag.Figcaption); h.Class("ch-head"u8);
            h.Open(Tag.Strong); if (TitleKey is not null) h.T(TitleKey); h.Close(Tag.Strong);
            Actions?.Write(ref h);
            h.Close(Tag.Figcaption);
        }

        // D6 (decision 425): a chart without a place says so with the compact EmptyState, not as an empty plot with its guides (decision 810)
        if (n == 0)
        {
            h.Open(Tag.Div); h.Class("ch-empty"u8); if (Kind is ChartKind.Donut or ChartKind.BarsHorizontal or ChartKind.BarsHorizontalStacked) h.Class("ch-low"u8); else if (Height != DefaultHeight) h.Class("ch-h-" + Height); (Empty ?? new EmptyState(Ic.Activity, "chart.empty") { Compact = true }).Write(ref h); h.Close(Tag.Div);
            Select?.Write(ref h);
            h.Close(Tag.Figure);
            return;
        }

        if (Kind == ChartKind.Donut)
        {
            WriteParts(ref h, format, n, Parts);
            Select?.Write(ref h);
            h.Close(Tag.Figure);
            return;
        }

        // the legend: what each colour is (plain text; with script the keys work as buttons that hide a layer, data-k ties a key to its layer)
        // (a selector whose chips pick the series is the legend: the keys are then not written twice)
        // (one series alone needs no key either: the title, or in a ranking the row's name, says what it is)
        if (Legend != ChartLegend.None && Select is not ChartSelect { PicksSeries: true } && !(series.Count == 1 && (TitleKey is not null && !MarkHighest || formB && horizontal)))
        {
            h.Open(Tag.Div); h.Class("ch-legend"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "chart.legend");
            for (var s = 0; s < series.Count; s++)
            {
                h.Open(Tag.Span); h.Class("ch-key"u8); h.Set(DataKey, s.ToString(CultureInfo.InvariantCulture));
                h.Open(Tag.I); h.Class("ch-swatch"u8); h.Class(SeriesClass(s)); h.Close(Tag.I);
                series[s].WriteName(ref h);
                h.Close(Tag.Span);
            }
            h.Close(Tag.Div);
        }

        var summaryId = id + "-summary";
        h.Open(Tag.P); h.Class("sr-only"u8); h.Set(Attr.Id, summaryId);
        WriteSummary(ref h, format, n, from, top, targets);
        h.Close(Tag.P);

        // the y numbers (a horizontal chart: the values at the ends of the bars): the widest of them decides the room for them (a class, as the script of 0.x measured it)
        var widest = 1;
        if (horizontal)
            for (var i = 0; i < n; i++)
            {
                var sum = 0.0;
                foreach (var v in points[i].Values) { sum += v; widest = Math.Max(widest, format(v).Length); }
                if (stacked) widest = Math.Max(widest, format(sum).Length);
            }
        else if (guides is not null) foreach (var g in guides) widest = Math.Max(widest, format(g).Length);
        else for (var g = 1; g <= 3; g++) widest = Math.Max(widest, format(Scale is null ? top * g * 25 / 100 : from + (top - from) * g / 4).Length);
        if (Scale is not null) widest = Math.Max(widest, Math.Max(format(from).Length, format(top).Length));
        var isArea = Kind == ChartKind.Area;
        var columnsArea = isArea && area == AreaForm.Columns;
        h.Open(Tag.BChart); h.Class("ch-body"u8);
        h.Class("ch-yw-" + (horizontal ? 2 : Math.Clamp(widest, 2, 12)));
        if (horizontal) h.Class("ch-bars-h"u8); else if (bars || columnsArea) h.Class("ch-bars"u8);
        if (bars && stacked) h.Class("ch-stack"u8);
        if (lines) h.Class("ch-lines"u8);
        if (isArea) { h.Class("ch-area"u8); if (area == AreaForm.Band) { h.Class("f-band"u8); if (series.Count > 1) h.Class("ch-room-" + TagRoom(format, n)); } else if (area == AreaForm.Columns) h.Class("f-cols"u8); }
        if (formB) h.Class("f-b"u8);
        h.Open(Tag.Div); h.Class("ch-plot"u8); if (Height != DefaultHeight && !horizontal) h.Class("ch-h-" + Height); if (horizontal) h.Class("ch-fit"u8); if (formB) h.Class("ch-bare"u8);
        h.Set(Attr.Role, "group"); if (TitleKey is not null) h.AttrT(Attr.AriaLabel, TitleKey); h.Set(Attr.AriaDescribedBy, summaryId);
        if (horizontal) WriteRows(ref h, format, top, n, stacked, formB, targets, widest);
        else
        {
            h.Open(Tag.Div); h.Class("ch-y"u8); h.Set(Attr.AriaHidden, "true");
            if (guides is not null)
                foreach (var g in guides) { h.Open(Tag.Span); h.Class(YAt[(int)Math.Round(g / top * 100)]); h.Text(format(g)); h.Close(Tag.Span); }
            else
                for (int g = Scale is null ? 25 : 0, last = Scale is null ? 75 : 100; g <= last; g += 25) { h.Open(Tag.Span); h.Class("ch-y-" + g); h.Text(format(Scale is null ? top * g / 100 : from + (top - from) * g / 100)); h.Close(Tag.Span); }
            h.Close(Tag.Div);
            if (!formB)
            {
                h.Open(Tag.Svg); h.Class("ch-svg"u8); h.Set(Attr.Viewbox, "0 0 100 100"); h.Set(PreserveAspectRatio, "none"); h.Set(Attr.AriaHidden, "true");
                // what Chart.js needs to stack a plate again when a layer is hidden (decision 534): the top of the scale and the radius of the plate's shoulders
                if (isArea && area == AreaForm.Plate) { h.Set(DataTop, top.ToString("R", CultureInfo.InvariantCulture)); h.Set(DataRadius, ChartMath.Num(ShoulderY)); }
                foreach (var g in guides is null ? [25, 50, 75] : guides.Select(v => (int)Math.Round(v / top * 100)))
                {
                    h.Open(Tag.Path); h.Class("ch-guide"u8); h.Set(Attr.D, "M0 " + (100 - g) + "H100"); h.Close(Tag.Path);
                }
                if (lines) WriteLines(ref h, from, top, n);
                h.Close(Tag.Svg);
            }
            if (bars) WriteColumns(ref h, top, n, stacked, false, formB, targets.Count > 0);
            else if (columnsArea) WriteColumns(ref h, top, n, true, true, false, targets.Count > 0);
            else if (isArea && area == AreaForm.Plate) WritePlates(ref h, top, n);
            else if (isArea) WriteBands(ref h, format, top, n);
            if (targets.Count > 0) WriteTargets(ref h, format, targets, from, top, n, false);
        }
        h.Close(Tag.Div);

        // the axis: up to five labels at their place on the line; on a phone every second one is dropped by the stylesheet (first, middle and last stay)
        if (!horizontal)
        {
        h.Open(Tag.Div); h.Class("ch-axis"u8); if (bars && n <= MaxBarLabels) h.Class("ch-cells"u8); h.Set(Attr.AriaHidden, "true");      // as many cells as columns: a label stands exactly under its own
        if (bars)
        {
            // a label under the middle of each group of bars (at most twelve; on a phone every second one is dropped when there are more than six)
            var shown = Math.Min(n, MaxBarLabels);
            for (var k = 0; k < shown; k++)
            {
                var i = shown == n ? k : (int)Math.Round((double)k * (n - 1) / (shown - 1));
                h.Open(Tag.Span); h.Class("ch-x-" + (int)Math.Round((i + 0.5) / n * 100)); h.Class("mid"u8); if (shown > 6 && k % 2 == 1) h.Class("ch-opt"u8);
                h.Text(points[i].Label); h.Close(Tag.Span);
            }
        }
        else
        {
            var every = n <= MaxBarLabels && points.All(p => p.Label.Length <= 4);      // twelve months have room for all their names, as under columns
            var at = every ? [.. Enumerable.Range(0, n)] : ChartMath.AxisIndices(n);
            for (var k = 0; k < at.Length; k++)
            {
                var i = at[k];
                h.Open(Tag.Span);
                h.Class("ch-x-" + (n == 1 ? 50 : (int)Math.Round((double)i / (n - 1) * 100)));
                if (at.Length > 1) { if (k == 0) h.Class("first"u8); else if (i == n - 1) h.Class("last"u8); }      // one label stands in the middle
                if (at.Length > (every ? 6 : 3) && (every ? (at.Length - 1 - k) % 2 == 1 : i != n - 1 && (k % 2 == 1 || k == at.Length - 2))) h.Class("ch-opt"u8);                                               // a narrow card drops every second one, never the last
                h.Text(points[i].Label);
                h.Close(Tag.Span);
            }
        }
        h.Close(Tag.Div);
        }

        WriteData(ref h, format, targets, stacked);
        h.Close(Tag.BChart);
        Select?.Write(ref h);
        h.Close(Tag.Figure);
    }

    private static readonly string[] YAt = PartWords.Steps("ch-y");

    private static readonly Attr PreserveAspectRatio = Attr.Of("preserveaspectratio"), DataSeries = Attr.Data("s"), DataTitle = Attr.Data("title"), DataTotal = Attr.Data("total"), DataKey = Attr.Data("k"), DataValues = Attr.Data("v"), DataTop = Attr.Data("top");

    private string SeriesClass(int s) => series[s].Tone switch
    {
        "" when series[s].Cat is { } cat => "ch-scat" + cat,
        "" => "ch-s" + (series[s].Colour is >= 0 and <= 9 ? series[s].Colour : s % 10),
        "ok" => "ch-sok",
        "warn" => "ch-swarn",
        "danger" => "ch-sdanger",
        "neutral" => "ch-sneutral",
        _ => throw new ArgumentException("A series has no tone '" + series[s].Tone + "' (empty, ok, warn, danger or neutral)."),
    };

    /// <summary>The ends of the axis for a <see cref="ChartScale"/>: around (or wide enough for) every value and every target.</summary>
    private (double From, double To) ScaleOf(ChartScale scale, IReadOnlyList<ChartTarget> targets, bool whole)
    {
        double low = double.PositiveInfinity, high = double.NegativeInfinity;
        for (var i = 0; i < points.Count; i++)
            foreach (var v in points[i].Values)
                if (double.IsFinite(v)) { low = Math.Min(low, v); high = Math.Max(high, v); }
        foreach (var t in targets) { low = Math.Min(low, t.Value); high = Math.Max(high, t.Value); }
        if (scale.From is not { } from || scale.To is not { } to) return ChartMath.CloseScale(low, high, whole);
        return low >= from && high <= to || low > high ? (from, to) : ChartMath.RoundScale(Math.Min(from, low), Math.Max(to, high), whole);
    }

    /// <summary>The height of a name of a target line, in px: two names are never closer.</summary>
    private const int TargetRow = 13;

    /// <summary>
    /// The target lines over the plot, in an svg without a viewBox: the line stands in percent of the plot and the name in px (the plot is <see cref="Height"/> px high), so the words are not stretched at any width.
    /// A name stands at the left end above its line (the last value is at the right end), below it when there is no room above, and moved as far as it takes to stay clear of the other names. A long name is cut; the sentence and the table keep it whole.
    /// </summary>
    private void WriteTargets(ref Html h, Func<double, string> format, IReadOnlyList<ChartTarget> targets, double from, double top, int n, bool horizontal)
    {
        var count = targets.Count;
        var share = new double[count];                     // where the value stands on its axis, 0 to 1
        var baseline = new double[count];
        var order = new int[count];
        for (var t = 0; t < count; t++)
        {
            share[t] = Math.Clamp((targets[t].Value - from) / (top - from), 0, 1);
            order[t] = t;
            if (horizontal) { baseline[t] = 11 + t * TargetRow; continue; }
            var y = (1 - share[t]) * Height;
            baseline[t] = y - 4 >= 11 ? y - 4 : y + TargetRow;
            // one place only: its dot stands in the middle, where a long name reaches on a narrow plot
            if (n == 1 && points[0].Values.Any(v => Math.Abs((1 - (v - from) / (top - from)) * Height - (baseline[t] - 4)) < 10)) baseline[t] = y + TargetRow;
        }
        if (!horizontal)
        {
            Array.Sort(order, (a, b) => baseline[a].CompareTo(baseline[b]));
            for (var k = 1; k < count; k++) baseline[order[k]] = Math.Max(baseline[order[k]], baseline[order[k - 1]] + TargetRow);
            baseline[order[^1]] = Math.Min(baseline[order[^1]], Height - 3);
            for (var k = count - 2; k >= 0; k--) baseline[order[k]] = Math.Min(baseline[order[k]], baseline[order[k + 1]] - TargetRow);
        }

        h.Open(Tag.Svg); h.Class("ch-svg"u8); h.Class("ch-target"u8); h.Set(Attr.AriaHidden, "true");
        string At(int t) => ChartMath.Num(horizontal ? share[t] * 100 : 100 - share[t] * 100) + "%";
        for (var t = 0; t < count; t++)           // all lines first: a name is drawn over a line that runs through it
        {
            var at = At(t);
            for (var pass = 0; pass < 2; pass++)      // a halo in the card's colour under the dashes, so they stand on any mark
            {
                h.Open(Tag.Line);
                h.Set(X1, horizontal ? at : "0"); h.Set(Y1, horizontal ? "0" : at); h.Set(X2, horizontal ? at : "100%"); h.Set(Y2, horizontal ? "100%" : at);
                if (pass == 0) h.Class("ch-halo"u8);
                h.Close(Tag.Line);
            }
        }
        for (var t = 0; t < count; t++)
        {
            var at = At(t);
            var right = horizontal && share[t] >= 0.5;      // a name right of a line near the right end would leave the picture
            var name = targets[t].NameIn(h) + " " + format(targets[t].Value);
            var max = horizontal ? 18 : 28;
            if (name.Length > max) name = name[..(char.IsHighSurrogate(name[max - 2]) ? max - 2 : max - 1)].TrimEnd() + "\u2026";
            if (!horizontal)
            {
                h.Open(Tag.Rect); h.Set(Attr.X, "2"); h.Set(Attr.Y, ChartMath.Num(baseline[t] - 13)); h.Set(Attr.Width, ChartMath.Num(name.Length * 6.3 + 10)); h.Set(Attr.Height, "17"); h.Set(CornerX, "8"); h.Close(Tag.Rect);
            }
            h.Open(Tag.SvgText);
            h.Set(Attr.X, horizontal ? at : "7"); h.Set(Attr.Y, ChartMath.Num(baseline[t]));
            if (horizontal) { h.Set(Dx, right ? "-4" : "4"); if (right) h.Set(TextAnchor, "end"); }
            h.Text(name);
            h.Close(Tag.SvgText);
        }
        h.Close(Tag.Svg);
    }

    private static readonly Attr X1 = Attr.Of("x1"), Y1 = Attr.Of("y1"), X2 = Attr.Of("x2"), Y2 = Attr.Of("y2"), Dx = Attr.Of("dx"), TextAnchor = Attr.Of("text-anchor"), DataGoal = Attr.Data("goal"), CornerX = Attr.Of("rx"), DataRadius = Attr.Data("r");

    private void WriteSummary(ref Html h, Func<double, string> format, int n, double from = 0, double top = 0, IReadOnlyList<ChartTarget>? targets = null)
    {
        // the same sentence as 0.x (the plot's own label names the chart): how many values from where to where, then every series with its total and its peak
        h.T("chart.summary", [("n", n.ToString(CultureInfo.InvariantCulture)), ("from", points[0].Label), ("to", points[n - 1].Label)]);
        if (Scale is not null) { h.Text(" "); h.T("chart.scale", [("from", format(from)), ("to", format(top))]); }
        for (var s = 0; s < series.Count; s++)
        {
            if (Kind == ChartKind.Lines)          // a course does not add up: where it began and ended, how low and how high it went
            {
                double min = double.MaxValue, max = double.MinValue, first = double.NaN, last = double.NaN;
                for (var i = 0; i < n; i++)
                {
                    var v = points[i].Values[s];
                    if (!double.IsFinite(v)) continue;          // a gap
                    if (double.IsNaN(first)) first = v;
                    last = v; min = Math.Min(min, v); max = Math.Max(max, v);
                }
                h.Text(" ");
                if (double.IsNaN(first)) h.T("chart.series.none", [("name", series[s].NameIn(h))]);
                else h.T("chart.series.line", [("name", series[s].NameIn(h)), ("first", format(first)), ("last", format(last)), ("min", format(min)), ("max", format(max))]);
                continue;
            }
            double total = 0, peak = double.MinValue;
            for (var i = 0; i < n; i++) { var v = points[i].Values[s]; total += v; if (v > peak) peak = v; }
            h.Text(" ");
            h.T("chart.series", [("name", series[s].NameIn(h)), ("total", format(total)), ("peak", format(peak))]);
        }
        foreach (var t in targets ?? [])
        {
            h.Text(" ");
            h.T("chart.target", [("name", t.NameIn(h)), ("value", format(t.Value))]);
        }
    }

    // ---- the drawing of the marks (decision 953): everything is written here, the look is ChartForms.css ----

    private double ShoulderY => 10.0 * 100 / Height;

    /// <summary>The x of a place, 0 to 100.</summary>
    private static double PlaceX(int i, int n) => n == 1 ? 50 : (double)i / (n - 1) * 100;

    /// <summary>The height of a bar as a whole percent class (a page may not write a style, SEC-02).</summary>
    private static readonly string[] Share = PartWords.Steps("ch-v");

    private static int Percent(double value, double top) => (int)Math.Round(ChartMath.BarLength(value, top), MidpointRounding.AwayFromZero);

    // a ranking's rows one after the other (the draft of 22 Dec): blue, orange, green, violet, then the rest
    private static readonly string[] RankColours = ["ch-s0", "ch-s4", "ch-s6", "ch-s1", "ch-s2", "ch-s3", "ch-s5", "ch-s7"];

    /// <summary>The segments of one stacked bar: the whole percent of each, rounded on the running sum so they add up to the sum's.</summary>
    private void WriteSegments(ref Html h, double[] values, double top, int only = -1)
    {
        double sum = 0;
        var at = 0;
        for (var s = 0; s < series.Count; s++)
        {
            if (!(values[s] > 0)) continue;
            sum += values[s];
            var end = Percent(sum, top);
            h.Open(Tag.I); h.Class("ch-layer"u8); h.Class("ch-bar"u8); h.Class(SeriesClass(only < 0 ? s : only)); h.Class(Share[Math.Max(0, end - at)]); h.Set(DataKey, s.ToString(CultureInfo.InvariantCulture)); h.Close(Tag.I);
            at = end;
        }
    }

    /// <summary>Vertical bars and the dense columns of an area: one column per place, in it a track per series (stacked: one track with the segments). A track of form A is no box of its own; of form B it is the groove.</summary>
    private void WriteColumns(ref Html h, double top, int n, bool stacked, bool dense, bool formB, bool goals)
    {
        h.Open(Tag.Div); h.Class("ch-cols"u8);
        if (stacked) h.Class("ch-stack"u8);
        if (dense) { h.Class("ch-dense"u8); if (n > 120) h.Class("ch-n2"u8); else if (n > 40) h.Class("ch-n1"u8); }
        if (formB) h.Class("f-b"u8);
        if (goals) h.Class("ch-goals"u8);
        h.Set(Attr.AriaHidden, "true");
        var highest = -1;
        if (MarkHighest && !dense && series.Count == 1)
            for (var i = 0; i < n; i++) if (points[i].Values[0] > 0 && (highest < 0 || points[i].Values[0] > points[highest].Values[0])) highest = i;
        for (var i = 0; i < n; i++)
        {
            h.Open(Tag.Span); h.Class("ch-col"u8);
            if (stacked) { h.Open(Tag.Span); h.Class("ch-track"u8); if (i == highest) h.Class("ch-peak"u8); WriteSegments(ref h, points[i].Values, top); h.Close(Tag.Span); }
            else
                for (var s = 0; s < series.Count; s++)
                {
                    var v = points[i].Values[s];
                    h.Open(Tag.Span); h.Class("ch-track"u8); h.Class("ch-layer"u8); if (i == highest) h.Class("ch-peak"u8); h.Set(DataKey, s.ToString(CultureInfo.InvariantCulture));
                    h.Open(Tag.I); h.Class("ch-bar"u8); h.Class(SeriesClass(s)); h.Class(Share[Percent(v, top)]); if (!(v > 0)) h.Class("ch-zero"u8); h.Close(Tag.I);
                    h.Close(Tag.Span);
                }
            h.Close(Tag.Span);
        }
        h.Close(Tag.Div);
    }

    /// <summary>
    /// Horizontal bars: a row per place with its name; form A the bars in a set-in plot with the value at their end, form B a ranking with the value above a groove. A ranking of one series without a colour of its own gives every row its own.
    /// </summary>
    private void WriteRows(ref Html h, Func<double, string> format, double top, int n, bool stacked, bool formB, IReadOnlyList<ChartTarget> targets, int widest)
    {
        var rank = formB && series.Count == 1 && series[0] is { Colour: -1, Tone: "", Cat: null };
        h.Open(Tag.Div); h.Class("ch-rows"u8); h.Class("ch-yw-" + Math.Clamp(widest, 2, 12)); if (stacked) h.Class("ch-stack"u8); if (series.Count == 1 || stacked) h.Class("ch-one"u8); if (formB) h.Class("f-b"u8);
        if (targets.Count > 0) h.Class("ch-goals-" + targets.Count);
        for (var i = 0; i < n; i++)
        {
            var values = points[i].Values;
            h.Open(Tag.Div); h.Class("ch-row"u8);
            h.Open(Tag.Span); h.Class("ch-name"u8); h.Text(points[i].Label); h.Close(Tag.Span);
            h.Open(Tag.Div); h.Class("ch-hbars"u8);
            if (stacked)
            {
                h.Open(Tag.Div); h.Class("ch-hbar"u8);
                h.Open(Tag.Span); h.Class("ch-track"u8); WriteSegments(ref h, values, top); h.Close(Tag.Span);
                h.Open(Tag.B); h.Class("ch-total"u8); h.Text(format(values.Sum())); h.Close(Tag.B);
                h.Close(Tag.Div);
            }
            else
                for (var s = 0; s < series.Count; s++)
                {
                    h.Open(Tag.Div); h.Class("ch-hbar"u8); h.Class("ch-layer"u8); h.Set(DataKey, s.ToString(CultureInfo.InvariantCulture));
                    h.Open(Tag.Span); h.Class("ch-track"u8);
                    h.Open(Tag.I); h.Class("ch-bar"u8); h.Class(rank ? RankColours[i % RankColours.Length] : SeriesClass(s)); h.Class(Share[Percent(values[s], top)]); if (!(values[s] > 0)) h.Class("ch-zero"u8); h.Close(Tag.I);
                    h.Close(Tag.Span);
                    h.Open(Tag.B); h.Text(format(values[s])); h.Close(Tag.B);
                    h.Close(Tag.Div);
                }
            h.Close(Tag.Div);
            h.Close(Tag.Div);
        }
        if (targets.Count > 0) WriteTargets(ref h, format, targets, 0, top, n, true);
        h.Close(Tag.Div);
    }

    /// <summary>A layer's own svg over the plot: every series has one, so its shadow falls on what is behind it.</summary>
    private void OpenLayer(ref Html h, string shape, int s)
    {
        h.Open(Tag.Svg); h.Class(shape); h.Class("ch-layer"u8); h.Class(SeriesClass(s)); h.Set(DataKey, s.ToString(CultureInfo.InvariantCulture));
        h.Set(Attr.Viewbox, "0 0 100 100"); h.Set(PreserveAspectRatio, "none");
    }

    // the top line once more, moved up by some px: a part of the shade of a plate
    private void Shade(ref Html h, string d, int up)
    {
        h.Open(Tag.Path); h.Class("ch-shade"u8); h.Set(Transform, "translate(0," + ChartMath.Num(-100.0 * up / Height) + ")"); h.Set(Attr.D, d); h.Close(Tag.Path);
    }

    private static readonly Attr Transform = Attr.Of("transform");

    private static void Stroke(ref Html h, string cls, string d) { h.Open(Tag.Path); h.Class(cls); h.Set(Attr.D, d); h.Close(Tag.Path); }

    private (double X, double Y)[] Curve(int n, Func<int, double> value, double top, double down = 0)
    {
        var pts = new (double X, double Y)[n == 1 ? 2 : n];
        for (var i = 0; i < n; i++)
        {
            var y = 100 - value(i) / top * 100 + down * 100 / Height;
            if (n == 1) { pts[0] = (0, y); pts[1] = (100, y); } else pts[i] = (PlaceX(i, n), y);
        }
        return pts;
    }

    /// <summary>Form Plate: each series a solid plate from the floor to its running sum, the sum first so the lower ones lie in front (the order of the svgs; the stylesheet turns it round).</summary>
    private void WritePlates(ref Html h, double top, int n)
    {
        var sums = new double[n];
        // the darker lower edge: the lowest 3 px of the plate itself, a shape along its bottom corners (1.2 wide, 5 px high), so nothing of it stands out beside the plate
        var edge = ChartMath.Num(100 - 300.0 / Height);
        var low = "M.06 " + edge + "Q.27 100 1.2 100H98.8Q99.73 100 99.94 " + edge + "Z";
        h.Open(Tag.Div); h.Class("ch-layers"u8); h.Set(Attr.AriaHidden, "true");
        for (var s = 0; s < series.Count; s++)
        {
            for (var i = 0; i < n; i++) sums[i] += points[i].Values[s];
            var d = ChartMath.PlatePath(Curve(n, i => sums[i], top), ShoulderY);
            var rim = d[..d.IndexOf('L')];
            OpenLayer(ref h, "ch-plate", s);
            Shade(ref h, rim, 2);
            Shade(ref h, rim, 1);
            h.Open(Tag.Path); h.Class("ch-face"u8); h.Set(DataValues, string.Join(',', Enumerable.Range(0, n).Select(i => points[i].Values[s].ToString("R", CultureInfo.InvariantCulture)))); h.Set(Attr.D, d); h.Close(Tag.Path);
            Stroke(ref h, "ch-edge", low);
            Stroke(ref h, "ch-rim", rim);
            h.Close(Tag.Svg);
        }
        h.Close(Tag.Div);
    }

    private static int TagWidth(string text) => Math.Max(28, text.Length * 7 + 10);

    /// <summary>The room at the right of the plot for the last values of a band (px, in steps of 8): they stand beside the plot, never on the line.</summary>
    private int TagRoom(Func<double, string> format, int n) => Math.Clamp((series.Select((_, s) => TagWidth(format(points[n - 1].Values[s]))).Max() + 8 + 7) / 8 * 8, 40, 128);

    /// <summary>Form Band: each series a thick raised band on the ground (not summed), a knob on its last value; with several series each last value in a chip at the right.</summary>
    private void WriteBands(ref Html h, Func<double, string> format, double top, int n)
    {
        var many = series.Count > 1;
        h.Open(Tag.Div); h.Class("ch-layers"u8); if (many) h.Class("ch-chipped"u8); h.Set(Attr.AriaHidden, "true");
        for (var s = 0; s < series.Count; s++)
        {
            var k = s;
            string At(double down) => ChartMath.LinePath(Curve(n, i => points[i].Values[k], top, down));
            OpenLayer(ref h, "ch-band", s);
            Stroke(ref h, "ch-lo", At(1.5));
            Stroke(ref h, "ch-face", At(-.5));
            Stroke(ref h, "ch-rim", At(-2.5));
            var y = 100 - points[n - 1].Values[s] / top * 100;
            Stroke(ref h, "ch-knob-lo", "M100 " + ChartMath.Num(y + 100.0 / Height) + "h0");
            Stroke(ref h, "ch-knob", "M100 " + ChartMath.Num(y) + "h0");
            h.Close(Tag.Svg);
        }
        h.Close(Tag.Div);
        if (!many) return;
        // the chips never cover each other: from the top down each stands at least one chip below the one before
        var at = new double[series.Count];
        var order = Enumerable.Range(0, series.Count).ToArray();
        for (var s = 0; s < series.Count; s++) at[s] = (1 - points[n - 1].Values[s] / top) * Height;
        Array.Sort(order, (a, b) => at[a].CompareTo(at[b]));
        for (var k = 1; k < order.Length; k++) at[order[k]] = Math.Max(at[order[k]], at[order[k - 1]] + 22);
        at[order[^1]] = Math.Min(at[order[^1]], Height - 10);
        for (var k = order.Length - 2; k >= 0; k--) at[order[k]] = Math.Min(at[order[k]], at[order[k + 1]] - 22);
        h.Open(Tag.Svg); h.Class("ch-chips"u8); h.Set(Attr.AriaHidden, "true");
        for (var s = 0; s < series.Count; s++)
        {
            var text = format(points[n - 1].Values[s]);
            var wide = TagWidth(text);
            h.Open(Tag.Svg); h.Class("ch-layer"u8); h.Class(SeriesClass(s)); h.Set(DataKey, s.ToString(CultureInfo.InvariantCulture)); h.Set(Attr.X, "100%"); h.Set(Attr.Y, ChartMath.Num(at[s]));
            h.Open(Tag.Rect); h.Set(Attr.X, "8"); h.Set(Attr.Y, "-10"); h.Set(Attr.Width, ChartMath.Num(wide)); h.Set(Attr.Height, "20"); h.Set(CornerX, "8"); h.Close(Tag.Rect);
            h.Open(Tag.SvgText); h.Set(Attr.X, ChartMath.Num(8 + wide / 2.0)); h.Set(Attr.Y, "4"); h.Text(text); h.Close(Tag.SvgText);
            h.Close(Tag.Svg);
        }
        h.Close(Tag.Svg);
    }

    /// <summary>One smooth line per series (from zero to the highest single value, or on the chart's <see cref="Scale"/>), with a dot on every point when there are at most 16 places.</summary>
    private void WriteLines(ref Html h, double from, double top, int n)
    {
        var pts = new (double X, double Y)[n == 1 ? 2 : n];
        for (var s = 0; s < series.Count; s++)
        {
            for (var i = 0; i < n; i++)
            {
                var y = 100 - (points[i].Values[s] - from) / (top - from) * 100;
                if (n == 1) { pts[0] = (0, y); pts[1] = (100, y); } else pts[i] = ((double)i / (n - 1) * 100, y);
            }
            var gaps = false;
            for (var i = 0; i < n; i++) gaps |= !double.IsFinite(points[i].Values[s]);
            var d = gaps ? GappedPath(pts, s, n) : ChartMath.LinePath(pts);
            if (d.Length > 0) { h.Open(Tag.Path); h.Class("ch-layer"u8); h.Class("ch-line"u8); h.Class(SeriesClass(s)); h.Set(DataKey, s.ToString(CultureInfo.InvariantCulture)); h.Set(Attr.D, d); h.Close(Tag.Path); }
            if (n > 16) continue;
            for (var i = 0; i < n; i++)
            {
                if (!double.IsFinite(points[i].Values[s])) continue;
                h.Open(Tag.Path); h.Class("ch-layer"u8); h.Class("ch-dot"u8); h.Class(SeriesClass(s)); h.Set(DataKey, s.ToString(CultureInfo.InvariantCulture));
                h.Set(Attr.D, "M" + ChartMath.Num(n == 1 ? 50 : pts[i].X) + " " + ChartMath.Num(pts[n == 1 ? 0 : i].Y) + "h0"); h.Close(Tag.Path);
            }
        }
    }

    /// <summary>The line of a series with gaps: one curve for every run of days that have a value, ending and beginning again at a gap; a day alone between gaps is a dot (the round end of a line of no length).</summary>
    private string GappedPath((double X, double Y)[] pts, int s, int n)
    {
        var sb = new StringBuilder();
        if (n == 1) return "";
        for (var i = 0; i < n; i++)
        {
            if (!double.IsFinite(points[i].Values[s])) continue;
            var end = i;
            while (end + 1 < n && double.IsFinite(points[end + 1].Values[s])) end++;
            sb.Append(ChartMath.LinePath(pts.AsSpan(i, end - i + 1)));
            if (end == i) sb.Append("h0");
            i = end;
        }
        return sb.ToString();
    }

    /// <summary>
    /// A chart of parts of a whole (decision 1012): each series is a part (its total over all points). Two forms (<see cref="ChartParts"/>) with one legend: one straight groove, or a ring in a groove with a raised disc.
    /// The sum stands in the middle of a ring and above the groove. A part of 1 % is still seen, a part of nothing is not drawn (the legend keeps it).
    /// </summary>
    private void WriteParts(ref Html h, Func<double, string> format, int n, ChartParts look)
    {
        var totals = new double[series.Count];
        for (var s = 0; s < series.Count; s++) for (var i = 0; i < n; i++) totals[s] += Math.Max(0, points[i].Values[s]);
        var sum = totals.Sum();
        h.Open(Tag.P); h.Class("sr-only"u8); h.Set(Attr.Id, id + "-summary"); WriteSummary(ref h, format, n); h.Close(Tag.P);
        h.Open(Tag.Div); h.Class("ch-parts"u8);
        h.Open(Tag.Div); h.Class("ch-donut"u8); if (look == ChartParts.Groove) h.Class("ch-straight"u8);
        if (look == ChartParts.Groove) WriteGroove(ref h, format, totals, sum);
        else WriteRing(ref h, format, totals, sum);
        var shares = ChartMath.PartShares(totals);
        h.Open(Tag.Div); h.Class("ch-legend"u8); h.Class("ch-legend-p"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "chart.legend");
        for (var s = 0; s < series.Count; s++)
        {
            h.Open(Tag.Span); h.Class("ch-key"u8);
            h.Open(Tag.I); h.Class("ch-swatch"u8); h.Class(SeriesClass(s)); h.Close(Tag.I);
            h.Open(Tag.Span); h.Class("ch-key-n"u8); series[s].WriteName(ref h); h.Close(Tag.Span);
            h.Open(Tag.Strong); h.Text(format(totals[s])); h.Close(Tag.Strong);
            h.Open(Tag.Span); h.Class("ch-key-p"u8); h.Text(shares[s] == 0 && totals[s] > 0 ? "<1%" : shares[s].ToString(CultureInfo.InvariantCulture) + "%"); h.Close(Tag.Span);
            h.Close(Tag.Span);
        }
        h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    /// <summary>The straight look: the sum above one groove, the parts raised in it side by side; the width of a part is its share (a class), at least 8 px.</summary>
    private void WriteGroove(ref Html h, Func<double, string> format, double[] totals, double sum)
    {
        h.Open(Tag.Div); h.Class("ch-whole"u8); h.Set(Attr.AriaHidden, "true");
        h.Open(Tag.Div); h.Class("ch-sum"u8); h.Open(Tag.Strong); h.Text(format(sum)); h.Close(Tag.Strong); h.Open(Tag.Span); h.T("chart.total"); h.Close(Tag.Span); h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("ch-groove"u8);
        for (var s = 0; s < series.Count; s++)
            if (totals[s] > 0) { h.Open(Tag.I); h.Class("ch-part"u8); h.Class(SeriesClass(s)); h.Class(Share[Percent(totals[s], sum)]); h.Close(Tag.I); }
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    /// <summary>The ring, each part a stroke of a circle of path length 100 with round ends and a gap to the next one; a single part is the whole circle.</summary>
    private void WriteRing(ref Html h, Func<double, string> format, double[] totals, double sum)
    {
        const double radius = 42, stroke = 12;
        var cap = stroke / 2 / (2 * Math.PI * radius) * 100;      // how far a round end reaches along the path
        const double gap = 0.9;
        var lengths = ChartMath.PartLengths(totals, 2 * cap + gap + 0.01);
        var many = totals.Count(v => v > 0) > 1;
        var r = ChartMath.Num(radius);
        h.Open(Tag.Div); h.Class("ch-ring"u8); h.Set(Attr.AriaHidden, "true");
        h.Open(Tag.Svg); h.Set(Attr.Viewbox, "0 0 100 100");
        h.Open(Tag.Circle); h.Class("ch-seg"u8); h.Class("ch-track"u8); h.Set(CircleX, "50"); h.Set(CircleY, "50"); h.Set(CircleR, r); h.Close(Tag.Circle);
        double at = 0;
        for (var s = 0; s < series.Count; s++)
        {
            if (!(totals[s] > 0)) continue;
            var dash = many ? lengths[s] - 2 * cap - gap : 100;
            var from = many ? at + gap / 2 + cap : 0;
            h.Open(Tag.Circle); h.Class("ch-seg"u8); h.Class(SeriesClass(s)); h.Set(CircleX, "50"); h.Set(CircleY, "50"); h.Set(CircleR, r); h.Set(PathLength, "100");
            h.Set(DashArray, ChartMath.Num(dash) + " " + ChartMath.Num(100 - dash)); h.Set(DashOffset, ChartMath.Num(-from));
            h.Close(Tag.Circle);
            at += lengths[s];
        }
        h.Close(Tag.Svg);
        h.Open(Tag.Div); h.Class("ch-ring-c"u8); h.Open(Tag.Strong); h.Text(format(sum)); h.Close(Tag.Strong); h.Open(Tag.Span); h.T("chart.total"); h.Close(Tag.Span); h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    private static readonly Attr CircleX = Attr.Of("cx"), CircleY = Attr.Of("cy"), CircleR = Attr.Of("r"), PathLength = Attr.Of("pathlength"), DashArray = Attr.Of("stroke-dasharray"), DashOffset = Attr.Of("stroke-dashoffset"), Stroke_ = Attr.Of("stroke"), StopOffset = Attr.Of("offset");

    // every value in a table that a screen reader can read and the script of the tip reads too: already formatted, in the language of the request
    private void WriteData(ref Html h, Func<double, string> format, IReadOnlyList<ChartTarget> targets, bool stacked)
    {
        h.Open(Tag.Table); h.Class("sr-only"u8); h.Class("ch-data"u8);
        h.Open(Tag.Thead); h.Open(Tag.Tr); h.Open(Tag.Th); h.Close(Tag.Th);
        for (var s = 0; s < series.Count; s++) { h.Open(Tag.Th); h.Set(Attr.Scope, "col"); h.Set(DataSeries, SeriesClass(s)["ch-s".Length..]); series[s].WriteName(ref h); h.Close(Tag.Th); }
        if (series.Count > 1 && stacked) { h.Open(Tag.Th); h.Set(Attr.Scope, "col"); h.Flag(DataTotal); h.T("chart.total"); h.Close(Tag.Th); }
        foreach (var t in targets) { h.Open(Tag.Th); h.Set(Attr.Scope, "col"); h.Flag(DataGoal); h.Text(t.NameIn(h)); h.Close(Tag.Th); }
        h.Close(Tag.Tr); h.Close(Tag.Thead);
        h.Open(Tag.Tbody);
        for (var i = 0; i < points.Count; i++)
        {
            var p = points[i];
            h.Open(Tag.Tr);
            h.Open(Tag.Th); h.Set(Attr.Scope, "row"); if (p.TitleKey is not null) { if (p.TitleValues is { Length: > 0 } values) h.AttrT(DataTitle, p.TitleKey, values); else h.AttrT(DataTitle, p.TitleKey); }
            else if (p.Title is not null) h.Set(DataTitle, p.Title); h.Text(p.Label); h.Close(Tag.Th);
            double sum = 0;
            foreach (var v in p.Values) { sum += v; h.Open(Tag.Td); if (Kind == ChartKind.Lines && !double.IsFinite(v)) h.T("chart.no_value"); else h.Text(format(v)); h.Close(Tag.Td); }
            if (series.Count > 1 && stacked) { h.Open(Tag.Td); h.Text(format(sum)); h.Close(Tag.Td); }
            foreach (var t in targets) { h.Open(Tag.Td); h.Text(format(t.Value)); h.Close(Tag.Td); }
            h.Close(Tag.Tr);
        }
        h.Close(Tag.Tbody); h.Close(Tag.Table);
    }
}
