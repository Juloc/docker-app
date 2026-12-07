namespace DockerApp.Stacks;

/// <summary>One line of a difference: <c>Op</c> is ' ' (same), '+' (new), '-' (gone) or '~' (a gap of <c>Skipped</c> same lines that are not shown). The numbers are the line's number in the old and in the new text (0 where it has none).</summary>
public sealed record DiffLine(char Op, string Text, int OldNo, int NewNo, int Skipped = 0);

/// <summary>The difference of two texts by lines (PURE): a longest common subsequence, with a cheap fallback (the common start and end) for files too large for it. The lines are compared as written, without the line ends.</summary>
public static class LineDiff
{
    public const int MaxCells = 4_000_000;

    public static string[] Lines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n').Split('\n');

    /// <summary>The whole difference: every line, marked.</summary>
    public static List<DiffLine> Compute(string before, string after)
    {
        var a = before.Length == 0 ? [] : Lines(before);
        var b = after.Length == 0 ? [] : Lines(after);
        var start = 0;
        while (start < a.Length && start < b.Length && a[start] == b[start]) start++;
        var endA = a.Length;
        var endB = b.Length;
        while (endA > start && endB > start && a[endA - 1] == b[endB - 1]) { endA--; endB--; }
        var result = new List<DiffLine>();
        for (var i = 0; i < start; i++) result.Add(new(' ', a[i], i + 1, i + 1));
        var n = endA - start;
        var m = endB - start;
        if ((long)n * m <= MaxCells)
        {
            var table = new int[n + 1, m + 1];
            for (var i = n - 1; i >= 0; i--)
                for (var j = m - 1; j >= 0; j--)
                    table[i, j] = a[start + i] == b[start + j] ? table[i + 1, j + 1] + 1 : Math.Max(table[i + 1, j], table[i, j + 1]);
            int x = 0, y = 0;
            while (x < n && y < m)
            {
                if (a[start + x] == b[start + y]) { result.Add(new(' ', a[start + x], start + x + 1, start + y + 1)); x++; y++; }
                else if (table[x + 1, y] >= table[x, y + 1]) { result.Add(new('-', a[start + x], start + x + 1, 0)); x++; }
                else { result.Add(new('+', b[start + y], 0, start + y + 1)); y++; }
            }
            for (; x < n; x++) result.Add(new('-', a[start + x], start + x + 1, 0));
            for (; y < m; y++) result.Add(new('+', b[start + y], 0, start + y + 1));
        }
        else
        {
            for (var i = 0; i < n; i++) result.Add(new('-', a[start + i], start + i + 1, 0));
            for (var j = 0; j < m; j++) result.Add(new('+', b[start + j], 0, start + j + 1));
        }
        for (var i = 0; i < a.Length - endA; i++) result.Add(new(' ', a[endA + i], endA + i + 1, endB + i + 1));
        return result;
    }

    /// <summary>Only the changed lines with <paramref name="context"/> lines around them; a run of same lines that is left out becomes one gap line.</summary>
    public static List<DiffLine> Hunks(IReadOnlyList<DiffLine> all, int context = 3)
    {
        var keep = new bool[all.Count];
        for (var i = 0; i < all.Count; i++)
            if (all[i].Op != ' ')
                for (var k = Math.Max(0, i - context); k <= Math.Min(all.Count - 1, i + context); k++) keep[k] = true;
        var result = new List<DiffLine>();
        for (var i = 0; i < all.Count; i++)
        {
            if (keep[i]) { result.Add(all[i]); continue; }
            var j = i;
            while (j < all.Count && !keep[j]) j++;
            result.Add(new('~', "", 0, 0, j - i));
            i = j - 1;
        }
        return result;
    }

    public static (int Added, int Removed) Counts(IReadOnlyList<DiffLine> all) => (all.Count(l => l.Op == '+'), all.Count(l => l.Op == '-'));
}
