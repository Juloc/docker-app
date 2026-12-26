namespace Base.Ui;

/// <summary>
/// The lanes of one row of days, for a week of the <see cref="MonthGrid"/> and the all-day row of a <see cref="WeekGrid"/>: entries with the same key on days that follow each other are one bar with one lane in all its days.
/// Longer bars first, then earlier ones; then the single entries of each day in the page's order, each in the lowest lane its days leave free. A lane nothing fits in stays empty.
/// </summary>
internal static class SpanLanes
{
    /// <summary>One lane of one day: the index of the entry in that day's list (-1: empty) and the days its bar covers (1 for a single entry, 0 for a day covered by a bar that starts earlier).</summary>
    internal readonly record struct Cell(int Item, int Days);

    private static readonly Cell Empty = new(-1, 0);

    /// <param name="days">For each day the keys of its entries in the page's order; null for an entry that is no part of a bar. A key twice on one day counts once, the second is a single entry.</param>
    /// <returns>For each day its lanes from the top, up to the last one that holds something.</returns>
    internal static Cell[][] Place(IReadOnlyList<IReadOnlyList<string?>> days)
    {
        var runs = new List<(int Start, List<int> Items)>();      // Items: the index on each day of the run
        var open = new Dictionary<string, int>(StringComparer.Ordinal);
        var inRun = new HashSet<(int, int)>();
        for (var d = 0; d < days.Count; d++)
        {
            var here = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < days[d].Count; i++)
            {
                if (days[d][i] is not { } key || !here.Add(key)) continue;
                if (open.TryGetValue(key, out var r) && runs[r].Start + runs[r].Items.Count == d) runs[r].Items.Add(i);
                else { open[key] = runs.Count; runs.Add((d, [i])); }
                inRun.Add((d, i));
            }
        }
        var lanes = new List<Cell>[days.Count];
        for (var d = 0; d < days.Count; d++) lanes[d] = [];
        bool Free(int d, int lane) => lane >= lanes[d].Count || lanes[d][lane] == Empty;
        void Put(int d, int lane, Cell cell)
        {
            while (lanes[d].Count <= lane) lanes[d].Add(Empty);
            lanes[d][lane] = cell;
        }
        foreach (var run in runs.OrderByDescending(r => r.Items.Count).ThenBy(r => r.Start).ThenBy(r => r.Items[0]))
        {
            var lane = 0;
            while (!Enumerable.Range(run.Start, run.Items.Count).All(d => Free(d, lane))) lane++;
            for (var k = 0; k < run.Items.Count; k++) Put(run.Start + k, lane, new(run.Items[k], k == 0 ? run.Items.Count : 0));
        }
        for (var d = 0; d < days.Count; d++)
        {
            var lane = 0;
            for (var i = 0; i < days[d].Count; i++)
            {
                if (inRun.Contains((d, i))) continue;
                while (!Free(d, lane)) lane++;
                Put(d, lane, new(i, 1));
            }
        }
        return [.. lanes.Select(l => l.ToArray())];
    }
}
