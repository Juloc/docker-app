using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>
/// Sample data for the charts of the catalogue and the start app's overview: five series (Web, Mobile, Shop, Partner, Other) over 7 days, 30 days or 12 months, whole numbers, always the same (no random), with a rise, a season and a dip
/// so a chart has something to show. An app takes its real numbers instead; this only keeps every demo equal.
/// </summary>
public static class ChartSample
{
    /// <summary>The names of the five series.</summary>
    public static readonly IReadOnlyList<string> Names = ["Web", "Mobile", "Shop", "Partner", "Other"];

    private static readonly string[] Months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    /// <summary>The last day of the sample data: today.</summary>
    public static DateOnly Today => DateOnly.FromDateTime(TimeProvider.System.GetUtcNow().UtcDateTime);

    /// <summary>The series that are on (their colour is their place in <see cref="Names"/>, so it does not change when another is switched off).</summary>
    public static ChartSeries[] Series(IReadOnlyList<int> on) => on.Select(i => new ChartSeries(Names[i], i)).ToArray();

    /// <summary>The points of a range (<c>7d</c>, <c>30d</c>, <c>12m</c>) with the values of the series that are on; <paramref name="today"/> is the last day.</summary>
    public static ChartPoint[] Points(string range, IReadOnlyList<int> on, DateOnly today)
    {
        var n = range switch { "7d" => 7, "30d" => 30, _ => 12 };
        var scale = range == "12m" ? 30.0 : 1.0;
        var points = new ChartPoint[n];
        for (var i = 0; i < n; i++)
        {
            var values = new double[on.Count];
            for (var k = 0; k < on.Count; k++)
            {
                var s = on[k];
                var wave = Math.Sin(i * (range == "12m" ? 0.55 : 0.8) + s * 1.7);
                var rise = 1 + (s % 3 == 0 ? 0.04 : 0.015) * i * (range == "12m" ? 1 : 0.4);
                values[k] = Math.Round((24 + s * 9) * (1 + 0.32 * wave) * rise * scale * (range == "7d" ? 1.6 : 1));
            }
            points[i] = range == "12m"
                ? new ChartPoint(Months[(today.Month - n + i + 24) % 12], values)
                : new ChartPoint("", values) { Day = today.AddDays(i - n + 1) };
        }
        return points;
    }

    /// <summary>A ranking for horizontal bars: one row per channel with two series, this range and the one before it (the second a little different per channel); the total of the points over the range.</summary>
    public static ChartPoint[] Compare(string range, IReadOnlyList<int> on, DateOnly today)
    {
        var all = Points(range, [0, 1, 2, 3, 4], today);
        var rows = new ChartPoint[Names.Count];
        for (var s = 0; s < rows.Length; s++)
        {
            double now = all.Sum(p => p.Values[s]);
            var before = Math.Round(now * (0.72 + 0.11 * ((s * 3 + 1) % 5)));
            rows[s] = new ChartPoint(Names[s], on.Select(k => k == 0 ? now : before).ToArray());
        }
        return rows;
    }
}
