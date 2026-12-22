namespace Base.Ui;

/// <summary>What a row of a difference is.</summary>
public enum DiffKind { Same, Added, Removed, Gap }

/// <summary>One row of a difference: the numbers of the line in the old and in the new text (0 where it has none), its text, and for a <see cref="DiffKind.Gap"/> how many unchanged lines it stands for.</summary>
public readonly record struct DiffRow(DiffKind Kind, string Text, int OldNo, int NewNo, int Skipped = 0);

/// <summary>The outcome of <see cref="TextDiff.Compute"/>: every line marked, or <see cref="TooLarge"/> with the sizes (in lines) of both texts and no rows.</summary>
public sealed record TextDiffResult(IReadOnlyList<DiffRow> Rows, bool TooLarge, int OldLines, int NewLines, int Added, int Removed)
{
    public bool Same => !TooLarge && Added == 0 && Removed == 0;
}

/// <summary>
/// The difference of two texts by lines, computed on the server (PURE, no I/O). Myers' algorithm (shortest edit script) after the common start and end are taken off, with two caps so a huge input cannot hang the page:
/// at most <see cref="MaxLines"/> lines in a text and at most <see cref="MaxEdits"/> changed lines; over either the result is <c>TooLarge</c> and carries the sizes. Line ends (LF, CRLF) are not compared; a single final line end is ignored.
/// </summary>
public static class TextDiff
{
    public const int MaxLines = 20_000;
    public const int MaxEdits = 1_000;

    public static string[] Lines(string text) =>
        text.Length == 0 ? [] : text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n').Split('\n');

    public static TextDiffResult Compute(string? before, string? after, int maxLines = MaxLines, int maxEdits = MaxEdits)
    {
        var a = Lines(before ?? "");
        var b = Lines(after ?? "");
        if (a.Length > maxLines || b.Length > maxLines) return new([], true, a.Length, b.Length, 0, 0);
        var start = 0;
        while (start < a.Length && start < b.Length && a[start] == b[start]) start++;
        var endA = a.Length;
        var endB = b.Length;
        while (endA > start && endB > start && a[endA - 1] == b[endB - 1]) { endA--; endB--; }
        var script = Myers(a, start, endA, b, start, endB, maxEdits);
        if (script is null) return new([], true, a.Length, b.Length, 0, 0);
        var rows = new List<DiffRow>(a.Length + b.Length);
        for (var i = 0; i < start; i++) rows.Add(new(DiffKind.Same, a[i], i + 1, i + 1));
        int added = 0, removed = 0;
        foreach (var (op, i, j) in script)
        {
            if (op == '=') rows.Add(new(DiffKind.Same, a[i], i + 1, j + 1));
            else if (op == '-') { rows.Add(new(DiffKind.Removed, a[i], i + 1, 0)); removed++; }
            else { rows.Add(new(DiffKind.Added, b[j], 0, j + 1)); added++; }
        }
        for (var i = 0; i < a.Length - endA; i++) rows.Add(new(DiffKind.Same, a[endA + i], endA + i + 1, endB + i + 1));
        return new(rows, false, a.Length, b.Length, added, removed);
    }

    /// <summary>Only the changed rows with <paramref name="context"/> unchanged rows around each; a run of unchanged rows left out (two or more) becomes one <see cref="DiffKind.Gap"/> row.</summary>
    public static List<DiffRow> Fold(IReadOnlyList<DiffRow> all, int context = 3)
    {
        context = Math.Max(0, context);
        var keep = new bool[all.Count];
        for (var i = 0; i < all.Count; i++)
            if (all[i].Kind != DiffKind.Same)
                for (var k = Math.Max(0, i - context); k <= Math.Min(all.Count - 1, i + context); k++) keep[k] = true;
        var result = new List<DiffRow>();
        for (var i = 0; i < all.Count; i++)
        {
            if (keep[i]) { result.Add(all[i]); continue; }
            var j = i;
            while (j < all.Count && !keep[j]) j++;
            if (j - i >= 2) result.Add(new(DiffKind.Gap, "", 0, 0, j - i));
            else result.Add(all[i]);
            if (j - i >= 2) i = j - 1;
        }
        return result;
    }

    // The script of '=' (both indexes), '-' (index in a) and '+' (index in b) for a[a0..a1) against b[b0..b1), or null when it needs more than maxEdits changes.
    private static List<(char Op, int I, int J)>? Myers(string[] a, int a0, int a1, string[] b, int b0, int b1, int maxEdits)
    {
        var n = a1 - a0;
        var m = b1 - b0;
        var result = new List<(char, int, int)>();
        if (n == 0 && m == 0) return result;
        if (n == 0) { for (var j = 0; j < m; j++) result.Add(('+', 0, b0 + j)); return result; }
        if (m == 0) { for (var i = 0; i < n; i++) result.Add(('-', a0 + i, 0)); return result; }
        var max = Math.Min(n + m, maxEdits);
        var off = max + 1;
        var v = new int[2 * max + 3];
        var trace = new List<int[]>();
        for (var d = 0; d <= max; d++)
        {
            trace.Add((int[])v.Clone());
            for (var k = -d; k <= d; k += 2)
            {
                int x = k == -d || (k != d && v[off + k - 1] < v[off + k + 1]) ? v[off + k + 1] : v[off + k - 1] + 1;
                var y = x - k;
                while (x < n && y < m && a[a0 + x] == b[b0 + y]) { x++; y++; }
                v[off + k] = x;
                if (x >= n && y >= m) return Back(trace, n, m, off, a0, b0);
            }
        }
        return null;
    }

    private static List<(char, int, int)> Back(List<int[]> trace, int n, int m, int off, int a0, int b0)
    {
        var rev = new List<(char, int, int)>();
        int x = n, y = m;
        for (var d = trace.Count - 1; d >= 0; d--)
        {
            var v = trace[d];
            var k = x - y;
            var prevK = k == -d || (k != d && v[off + k - 1] < v[off + k + 1]) ? k + 1 : k - 1;
            var prevX = v[off + prevK];
            var prevY = prevX - prevK;
            while (x > prevX && y > prevY) { rev.Add(('=', a0 + x - 1, b0 + y - 1)); x--; y--; }
            if (d > 0)
            {
                if (x == prevX) rev.Add(('+', 0, b0 + prevY));
                else rev.Add(('-', a0 + prevX, 0));
            }
            x = prevX; y = prevY;
        }
        rev.Reverse();
        return rev;
    }
}
