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

    internal void WriteName(ref Html h) => PartWords.Put(ref h, LabelKey, Label);

    /// <summary>The name as plain text, for the sentence of the chart.</summary>
    internal string NameIn(in Html h) => LabelKey is { } key ? h.Plain(key) : Label;
}

/// <summary>How a <see cref="Chart"/> draws its series: stacked <see cref="Area"/> layers (the default), <see cref="Bars"/> (a group of vertical bars per point, one bar per series side by side), <see cref="BarsHorizontal"/> (one row per point, a bar per series), their stacked forms <see cref="BarsStacked"/> and <see cref="BarsHorizontalStacked"/> (one bar per point, the series on top of each other), <see cref="Lines"/> (one smooth line per series with dots) and <see cref="Donut"/> (one ring: each series is a slice of its total over all points).</summary>
public enum ChartKind { Area, Bars, BarsHorizontal, BarsStacked, BarsHorizontalStacked, Lines, Donut }

/// <summary>One place on the x axis: its label, the title the tip shows (the label when null) and one value per series, in the order of the series.</summary>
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
    /// Which points of a line or area chart get an axis label: from the first, at one even step, so the labels are evenly spaced (12 points: every 3rd; 7 points: every 2nd), at most <see cref="Chart.MaxLabels"/>.
    /// </summary>
    public static int[] AxisIndices(int n)
    {
        if (n <= 1) return n == 1 ? [0] : [];
        var step = (n - 1 + Chart.MaxLabels - 2) / (Chart.MaxLabels - 1);
        return Enumerable.Range(0, (n - 1) / step + 1).Select(k => k * step).ToArray();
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

    /// <summary>The open path of a smooth line through the points (the same curve as a layer's edge).</summary>
    public static string LinePath(ReadOnlySpan<(double X, double Y)> pts)
    {
        var sb = new StringBuilder(32 + pts.Length * 48);
        sb.Append('M').Append(Num(pts[0].X)).Append(' ').Append(Num(pts[0].Y));
        foreach (var c in Curve(pts)) { sb.Append('C'); for (var i = 0; i < 6; i++) { if (i > 0) sb.Append(' '); sb.Append(Num(c[i])); } }
        return sb.ToString();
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

    /// <summary>What stands in place of the plot when there is no value: the app's own sentence (an <see cref="EmptyState"/> with Compact), else the base's (decision 810).</summary>
    public IComponent? Empty { get; init; }

    /// <summary>How a value is written (the legend, the guide numbers, the tip). Null: whole numbers or two decimals, in the language of the request.</summary>
    public Func<double, string>? Format { get; init; }

    /// <summary>How the series are drawn (default stacked areas). The bars start at zero and are scaled by the highest single value, not by the sum.</summary>
    public ChartKind Kind { get; init; } = ChartKind.Area;

    /// <summary>The data selector under the chart (<see cref="ChartSelect"/>): range and series as links, swapped in place with script.</summary>
    public IComponent? Select { get; init; }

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
            new Chart(id, series, made) { TitleKey = TitleKey, Actions = Actions, Format = Format, Kind = Kind, Height = Height, Select = Select, Empty = Empty }.Write(ref h);
            return;
        }
        if (series.Count == 0) throw new ArgumentException("A chart has at least one series.", nameof(series));
        if (!IsHeight(Height) && Height != DefaultHeight) throw new ArgumentOutOfRangeException(nameof(Height), "The plot is a multiple of 10 px from 100 to 400.");
        for (var i = 0; i < points.Count; i++)
            if (points[i].Values.Length != series.Count) throw new ArgumentException($"The point '{points[i].Label}' has {points[i].Values.Length} values for {series.Count} series.", nameof(points));

        var lang = h.Texts.Language;
        var format = Format ?? (v => ChartMath.Format(v, lang));
        var n = points.Count;
        var whole = true;
        var topSum = 0.0;
        for (var i = 0; i < n && whole; i++) foreach (var v in points[i].Values) if (Math.Abs(v - Math.Round(v)) > 1e-9) { whole = false; break; }
        var bars = Kind is ChartKind.Bars or ChartKind.BarsHorizontal or ChartKind.BarsStacked or ChartKind.BarsHorizontalStacked;
        var stacked = Kind is ChartKind.Area or ChartKind.BarsStacked or ChartKind.BarsHorizontalStacked;
        var lines = Kind == ChartKind.Lines;
        for (var i = 0; i < n; i++) { var sum = 0.0; foreach (var v in points[i].Values) { if (!stacked) { if (v > sum) sum = v; } else sum += v; } if (sum > topSum) topSum = sum; }
        var top = ChartMath.TopWithRoom(topSum, whole);

        h.Use("c/Chart.js");
        h.Open(Tag.Figure); h.Class("panel"u8); h.Class("chart"u8); h.Set(Attr.Id, id);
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
            h.Open(Tag.Div); h.Class("ch-empty"u8); (Empty ?? new EmptyState(Ic.Activity, "chart.empty") { Compact = true }).Write(ref h); h.Close(Tag.Div);
            Select?.Write(ref h);
            h.Close(Tag.Figure);
            return;
        }

        if (Kind == ChartKind.Donut) { WriteDonut(ref h, format, n); Select?.Write(ref h); h.Close(Tag.Figure); return; }

        // the legend: what each colour is (plain text; with script the keys become buttons that hide a layer, data-k ties a key to its layer)
        // (a selector whose chips pick the series is the legend: the keys are then not written twice)
        if (Select is not ChartSelect { PicksSeries: true })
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
        WriteSummary(ref h, format, n);
        h.Close(Tag.P);

        var horizontal = Kind is ChartKind.BarsHorizontal or ChartKind.BarsHorizontalStacked;
        // the y numbers (a horizontal chart: the names of the rows): the widest of them decides the room at the left (a class, as the script of 0.x measured it)
        var widest = 1;
        if (horizontal) for (var i = 0; i < n; i++) widest = Math.Max(widest, points[i].Label.Length);
        else for (var g = 1; g <= 3; g++) widest = Math.Max(widest, format(top * g * 25 / 100).Length);
        h.Open(Tag.BChart); h.Class("ch-body"u8); h.Class("ch-yw-" + Math.Clamp(widest, 2, 12)); if (bars) { h.Class(horizontal ? "ch-bars-h"u8 : "ch-bars"u8); if (stacked) h.Class("ch-stack"u8); } else if (lines) h.Class("ch-lines"u8);
        h.Open(Tag.Div); h.Class("ch-plot"u8); if (Height != DefaultHeight) h.Class("ch-h-" + Height); h.Set(Attr.Role, "group"); if (TitleKey is not null) h.AttrT(Attr.AriaLabel, TitleKey); h.Set(Attr.AriaDescribedBy, summaryId);
        h.Open(Tag.Div); h.Class("ch-y"u8); h.Set(Attr.AriaHidden, "true");
        if (horizontal) for (var i = 0; i < n; i++) { h.Open(Tag.Span); h.Text(points[i].Label); h.Close(Tag.Span); }
        else for (var g = 25; g <= 75; g += 25) { h.Open(Tag.Span); h.Class("ch-y-" + g); h.Text(format(top * g / 100)); h.Close(Tag.Span); }
        h.Close(Tag.Div);
        h.Open(Tag.Svg); h.Class("ch-svg"u8); h.Set(Attr.Viewbox, "0 0 100 100"); h.Set(PreserveAspectRatio, "none"); h.Set(Attr.AriaHidden, "true"); h.Set(Attr.Focusable, "false"); if (Kind == ChartKind.Area) h.Set(DataTop, top.ToString("R", CultureInfo.InvariantCulture));
        for (var g = 25; g <= 75; g += 25) { h.Open(Tag.Path); h.Class("ch-guide"u8); h.Set(Attr.D, horizontal ? "M" + g + " 0V100" : "M0 " + (100 - g) + "H100"); h.Close(Tag.Path); }
        if (bars) WriteBars(ref h, top, n, horizontal, stacked); else if (lines) WriteLines(ref h, top, n); else WriteLayers(ref h, top, n);
        h.Close(Tag.Svg);
        h.Close(Tag.Div);

        // the axis: up to five labels at their place on the line; on a phone every second one is dropped by the stylesheet (first, middle and last stay)
        h.Open(Tag.Div); h.Class("ch-axis"u8); h.Set(Attr.AriaHidden, "true");
        if (horizontal)
        {
            // the values: nought, the three guides and the top, under the plot; a number of six characters or more (32,000) leaves no room between neighbours, so only 0, the middle and the top are written
            var wideLabels = format(top).Length >= 6;
            for (var g = 0; g <= 100; g += 25)
            {
                if (wideLabels && g is 25 or 75) continue;
                h.Open(Tag.Span); h.Class("ch-x-" + g); if (g == 0) h.Class("first"u8); else if (g == 100) h.Class("last"u8); else if (g == 25 || g == 75) h.Class("ch-opt"u8);
                h.Text(format(top * g / 100)); h.Close(Tag.Span);
            }
        }
        else if (bars)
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
            var at = ChartMath.AxisIndices(n);
            for (var k = 0; k < at.Length; k++)
            {
                var i = at[k];
                h.Open(Tag.Span);
                h.Class("ch-x-" + (n == 1 ? 50 : (int)Math.Round((double)i / (n - 1) * 100)));
                if (at.Length > 1) { if (k == 0) h.Class("first"u8); else if (i == n - 1) h.Class("last"u8); }      // one label stands in the middle
                if (at.Length > 3 && k % 2 == 1) h.Class("ch-opt"u8);                                               // a phone drops every second one: still even
                h.Text(points[i].Label);
                h.Close(Tag.Span);
            }
        }
        h.Close(Tag.Div);

        WriteData(ref h, format);
        h.Close(Tag.BChart);
        Select?.Write(ref h);
        h.Close(Tag.Figure);
    }

    private static readonly Attr PreserveAspectRatio = Attr.Of("preserveaspectratio"), DataSeries = Attr.Data("s"), DataTitle = Attr.Data("title"), DataTotal = Attr.Data("total"), DataKey = Attr.Data("k"), DataValues = Attr.Data("v"), DataTop = Attr.Data("top");

    private string SeriesClass(int s) => series[s].Tone switch
    {
        "" => "ch-s" + (series[s].Colour is >= 0 and <= 9 ? series[s].Colour : s % 10),
        "ok" => "ch-sok",
        "warn" => "ch-swarn",
        "danger" => "ch-sdanger",
        "neutral" => "ch-sneutral",
        _ => throw new ArgumentException("A series has no tone '" + series[s].Tone + "' (empty, ok, warn, danger or neutral)."),
    };

    private void WriteSummary(ref Html h, Func<double, string> format, int n)
    {
        // the same sentence as 0.x (the plot's own label names the chart): how many values from where to where, then every series with its total and its peak
        h.T("chart.summary", [("n", n.ToString(CultureInfo.InvariantCulture)), ("from", points[0].Label), ("to", points[n - 1].Label)]);
        for (var s = 0; s < series.Count; s++)
        {
            double total = 0, peak = double.MinValue;
            for (var i = 0; i < n; i++) { var v = points[i].Values[s]; total += v; if (v > peak) peak = v; }
            h.Text(" ");
            h.T("chart.series", [("name", series[s].NameIn(h)), ("total", format(total)), ("peak", format(peak))]);
        }
    }

    private void WriteLayers(ref Html h, double top, int n)
    {
        var xs = new double[n];
        for (var i = 0; i < n; i++) xs[i] = n == 1 ? 50 : (double)i / (n - 1) * 100;
        var baseline = new double[n];
        var lower = new (double X, double Y)[n == 1 ? 2 : n];
        var upper = new (double X, double Y)[n == 1 ? 2 : n];
        for (var s = 0; s < series.Count; s++)
        {
            for (var i = 0; i < n; i++)
            {
                var low = baseline[i];
                baseline[i] += points[i].Values[s];
                if (n == 1) { lower[0] = (0, 100 - low / top * 100); lower[1] = (100, lower[0].Y); upper[0] = (0, 100 - baseline[i] / top * 100); upper[1] = (100, upper[0].Y); }
                else { lower[i] = (xs[i], 100 - low / top * 100); upper[i] = (xs[i], 100 - baseline[i] / top * 100); }
            }
            h.Open(Tag.Path); h.Class("ch-layer"u8); h.Class(SeriesClass(s)); h.Set(DataKey, s.ToString(CultureInfo.InvariantCulture)); h.Set(DataValues, string.Join(',', Enumerable.Range(0, n).Select(i => points[i].Values[s].ToString("R", CultureInfo.InvariantCulture)))); h.Set(Attr.D, ChartMath.LayerPath(upper, lower)); h.Close(Tag.Path);
        }
    }

    /// <summary>The bars: for every point a group of bars, one per series in the order of the series (stacked: one bar per point, the series on top of each other); a vertical bar grows from the bottom, a horizontal one from the left. A value of nought has no bar.</summary>
    private void WriteBars(ref Html h, double top, int n, bool horizontal, bool stacked)
    {
        for (var i = 0; i < n; i++)
        {
            var from = 0.0;
            for (var s = 0; s < series.Count; s++)
            {
                var length = ChartMath.BarLength(points[i].Values[s], top);
                if (length <= 0) continue;
                var (start, size) = stacked ? ChartMath.BarSlot(i, n, 0, 1) : ChartMath.BarSlot(i, n, s, series.Count);
                var at = from;
                if (stacked) { length = Math.Min(length, 100 - from); from += length; }
                h.Open(Tag.Rect); h.Class("ch-layer"u8); h.Class("ch-bar"u8); h.Class(SeriesClass(s)); h.Set(DataKey, s.ToString(CultureInfo.InvariantCulture));
                if (horizontal) { h.Set(Attr.X, ChartMath.Num(at)); h.Set(Attr.Y, ChartMath.Num(start)); h.Set(Attr.Width, ChartMath.Num(length)); h.Set(Attr.Height, ChartMath.Num(size)); }
                else { h.Set(Attr.X, ChartMath.Num(start)); h.Set(Attr.Y, ChartMath.Num(100 - at - length)); h.Set(Attr.Width, ChartMath.Num(size)); h.Set(Attr.Height, ChartMath.Num(length)); }
                h.Close(Tag.Rect);
            }
        }
    }

    /// <summary>One smooth line per series (the highest single value sets the scale), with a dot on every point when there are at most 16 places.</summary>
    private void WriteLines(ref Html h, double top, int n)
    {
        var pts = new (double X, double Y)[n == 1 ? 2 : n];
        for (var s = 0; s < series.Count; s++)
        {
            for (var i = 0; i < n; i++)
            {
                var y = 100 - points[i].Values[s] / top * 100;
                if (n == 1) { pts[0] = (0, y); pts[1] = (100, y); } else pts[i] = ((double)i / (n - 1) * 100, y);
            }
            h.Open(Tag.Path); h.Class("ch-layer"u8); h.Class("ch-line"u8); h.Class(SeriesClass(s)); h.Set(DataKey, s.ToString(CultureInfo.InvariantCulture)); h.Set(Attr.D, ChartMath.LinePath(pts)); h.Close(Tag.Path);
            if (n > 16) continue;
            for (var i = 0; i < n; i++)
            {
                h.Open(Tag.Path); h.Class("ch-layer"u8); h.Class("ch-dot"u8); h.Class(SeriesClass(s)); h.Set(DataKey, s.ToString(CultureInfo.InvariantCulture));
                h.Set(Attr.D, "M" + ChartMath.Num(n == 1 ? 50 : pts[i].X) + " " + ChartMath.Num(pts[n == 1 ? 0 : i].Y) + "h0"); h.Close(Tag.Path);
            }
        }
    }

    /// <summary>The ring: each series is a slice (its total over all points) as a stroke of a circle of path length 100; the middle says the sum, the legend every slice with value and share.</summary>
    private void WriteDonut(ref Html h, Func<double, string> format, int n)
    {
        var totals = new double[series.Count];
        for (var s = 0; s < series.Count; s++) for (var i = 0; i < n; i++) totals[s] += Math.Max(0, points[i].Values[s]);
        var sum = totals.Sum();
        h.Open(Tag.P); h.Class("sr-only"u8); h.Set(Attr.Id, id + "-summary"); WriteSummary(ref h, format, n); h.Close(Tag.P);
        h.Open(Tag.Div); h.Class("ch-donut"u8);
        h.Open(Tag.Div); h.Class("ch-ring"u8); h.Set(Attr.AriaHidden, "true");
        h.Open(Tag.Svg); h.Set(Attr.Viewbox, "0 0 100 100"); h.Set(Attr.Focusable, "false");
        h.Open(Tag.Circle); h.Class("ch-seg"u8); h.Class("ch-track"u8); h.Set(CircleX, "50"); h.Set(CircleY, "50"); h.Set(CircleR, "38"); h.Close(Tag.Circle);
        double at = 0;
        for (var s = 0; s < series.Count; s++)
        {
            if (!(totals[s] > 0)) continue;
            var len = totals[s] / sum * 100;
            var gap = len < 100 ? Math.Min(1.2, len / 2) : 0;
            double dash = len - gap, from = at;
            h.Open(Tag.Circle); h.Class("ch-seg"u8); h.Class(SeriesClass(s)); h.Set(CircleX, "50"); h.Set(CircleY, "50"); h.Set(CircleR, "38"); h.Set(PathLength, "100");
            h.Set(DashArray, ChartMath.Num(dash) + " " + ChartMath.Num(100 - dash)); h.Set(DashOffset, ChartMath.Num(-from)); h.Close(Tag.Circle);
            at += len;
        }
        h.Close(Tag.Svg);
        h.Open(Tag.Div); h.Class("ch-ring-c"u8); h.Open(Tag.Strong); h.Text(format(sum)); h.Close(Tag.Strong); h.Open(Tag.Span); h.T("chart.total"); h.Close(Tag.Span); h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("ch-legend"u8); h.Class("ch-legend-v"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "chart.legend");
        for (var s = 0; s < series.Count; s++)
        {
            h.Open(Tag.Span); h.Class("ch-key"u8);
            h.Open(Tag.I); h.Class("ch-swatch"u8); h.Class(SeriesClass(s)); h.Close(Tag.I);
            h.Open(Tag.Span); h.Class("ch-key-n"u8); series[s].WriteName(ref h); h.Close(Tag.Span);
            h.Open(Tag.Strong); h.Text(format(totals[s])); h.Close(Tag.Strong);
            h.Open(Tag.Span); h.Class("ch-key-p"u8); h.Text((sum > 0 ? Math.Round(totals[s] / sum * 100) : 0).ToString("0", CultureInfo.InvariantCulture) + "%"); h.Close(Tag.Span);
            h.Close(Tag.Span);
        }
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    private static readonly Attr CircleX = Attr.Of("cx"), CircleY = Attr.Of("cy"), CircleR = Attr.Of("r"), PathLength = Attr.Of("pathlength"), DashArray = Attr.Of("stroke-dasharray"), DashOffset = Attr.Of("stroke-dashoffset");

    // every value in a table that a screen reader can read and the script of the tip reads too: already formatted, in the language of the request
    private void WriteData(ref Html h, Func<double, string> format)
    {
        h.Open(Tag.Table); h.Class("sr-only"u8); h.Class("ch-data"u8);
        h.Open(Tag.Thead); h.Open(Tag.Tr); h.Open(Tag.Th); h.Close(Tag.Th);
        for (var s = 0; s < series.Count; s++) { h.Open(Tag.Th); h.Set(Attr.Scope, "col"); h.Set(DataSeries, SeriesClass(s)["ch-s".Length..]); series[s].WriteName(ref h); h.Close(Tag.Th); }
        if (series.Count > 1 && Kind is ChartKind.Area or ChartKind.BarsStacked or ChartKind.BarsHorizontalStacked) { h.Open(Tag.Th); h.Set(Attr.Scope, "col"); h.Flag(DataTotal); h.T("chart.total"); h.Close(Tag.Th); }
        h.Close(Tag.Tr); h.Close(Tag.Thead);
        h.Open(Tag.Tbody);
        for (var i = 0; i < points.Count; i++)
        {
            var p = points[i];
            h.Open(Tag.Tr);
            h.Open(Tag.Th); h.Set(Attr.Scope, "row"); if (p.TitleKey is not null) { if (p.TitleValues is { Length: > 0 } values) h.AttrT(DataTitle, p.TitleKey, values); else h.AttrT(DataTitle, p.TitleKey); }
            else if (p.Title is not null) h.Set(DataTitle, p.Title); h.Text(p.Label); h.Close(Tag.Th);
            double sum = 0;
            foreach (var v in p.Values) { sum += v; h.Open(Tag.Td); h.Text(format(v)); h.Close(Tag.Td); }
            if (series.Count > 1 && Kind is ChartKind.Area or ChartKind.BarsStacked or ChartKind.BarsHorizontalStacked) { h.Open(Tag.Td); h.Text(format(sum)); h.Close(Tag.Td); }
            h.Close(Tag.Tr);
        }
        h.Close(Tag.Tbody); h.Close(Tag.Table);
    }
}
