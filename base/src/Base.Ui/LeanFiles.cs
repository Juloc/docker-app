using System.Text;

namespace Base.Ui;

/// <summary>
/// What the browser gets of a stylesheet or a script: the file without its comments (decision 1082). They are for the people who read the source, and they were
/// nearly half of what a phone loaded. Nothing else is changed: no names, no order, no values.
/// </summary>
internal static class LeanFiles
{
    /// <summary>A stylesheet without comments; what stands in quotes or in <c>url(...)</c> stays as it is, and so does a comment that begins with <c>/*!</c> (a licence).</summary>
    public static string Style(string css)
    {
        var sb = new StringBuilder(css.Length);
        for (var i = 0; i < css.Length;)
        {
            var c = css[i];
            if (c is '"' or '\'')
            {
                var end = i + 1;
                while (end < css.Length && css[end] != c) end += css[end] == '\\' ? 2 : 1;
                end = Math.Min(end + 1, css.Length);
                sb.Append(css, i, end - i); i = end;
            }
            else if (c == 'u' && string.CompareOrdinal(css, i, "url(", 0, 4) == 0 && i + 4 < css.Length && css[i + 4] is not ('"' or '\''))
            {
                var end = css.IndexOf(')', i); end = end < 0 ? css.Length : end + 1;
                sb.Append(css, i, end - i); i = end;
            }
            else if (c == '/' && i + 1 < css.Length && css[i + 1] == '*' && !(i + 2 < css.Length && css[i + 2] == '!'))
            {
                var end = css.IndexOf("*/", i + 2, StringComparison.Ordinal);
                sb.Append(' '); i = end < 0 ? css.Length : end + 2;          // a comment parts two words, so a space takes its place
            }
            else { sb.Append(c); i++; }
        }
        return Lines(sb.ToString());
    }

    /// <summary>
    /// A script without the comments that stand on lines of their own. One behind code stays: telling it from a regular expression or an address would take a parser.
    /// A file with a text over several lines (a template) is left alone, because a line in it may look like a comment and be content.
    /// </summary>
    public static string Script(string js)
    {
        var kept = new StringBuilder(js.Length);
        var inside = false;
        foreach (var line in js.Split('\n'))
        {
            var t = line.AsSpan().Trim();
            if (inside)
            {
                var close = t.IndexOf("*/", StringComparison.Ordinal);
                if (close < 0) continue;
                if (close + 2 != t.Length) return js;                         // code behind the end of a comment: not worth a guess
                inside = false; continue;
            }
            if (t.StartsWith("//", StringComparison.Ordinal)) continue;
            if (t.StartsWith("/*", StringComparison.Ordinal) && !t.StartsWith("/*!", StringComparison.Ordinal))
            {
                var close = t[2..].IndexOf("*/", StringComparison.Ordinal);
                if (close < 0) { inside = true; continue; }
                if (close + 4 == t.Length) continue;
            }
            if (t.Count('`') % 2 != 0) return js;
            kept.Append(line).Append('\n');
        }
        return inside ? js : Lines(kept.ToString());
    }

    private static string Lines(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var line in text.Split('\n'))
            if (!string.IsNullOrWhiteSpace(line)) sb.Append(line.TrimEnd()).Append('\n');
        return sb.ToString();
    }
}
