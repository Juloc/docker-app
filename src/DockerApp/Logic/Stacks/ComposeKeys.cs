using System.Text;

namespace DockerApp.Stacks;

/// <summary>
/// Reads the quoted names and values of a Compose text the way YAML means them (own code, no YAML package). A double-quoted scalar is decoded (<c>\x65</c>, <c>e</c>, <c>\U00000065</c>, the one-letter escapes and line folding), a
/// single-quoted one turns <c>''</c> into <c>'</c>; so a key written with escapes is read as the key it means. A quote opens a scalar only where a scalar can start (after <c>-</c>, <c>:</c>, <c>,</c>, <c>[</c>, <c>{</c>, <c>?</c>, a tag or an anchor, or at the
/// start of a line), a comment and the lines of a block scalar are left out. <see cref="ComposeCheck.Source"/> checks the decoded text for the words that must not stand in a file and refuses a quoted key that needs an escape or a line break to be written,
/// and a key that is a tag, an alias or a merge.
/// </summary>
internal static class ComposeKeys
{
    /// <summary>One quoted scalar: what it means, the line it starts on, whether it is a key (a colon follows), and whether it was written with an escape or over a line break.</summary>
    internal sealed record Quoted(string Value, int Line, bool IsKey, bool Escaped, bool Broken);

    internal sealed record Scan(IReadOnlyList<Quoted> Scalars, IReadOnlyList<(int Line, string Kind)> Keys);

    public static Scan Read(string text)
    {
        var scalars = new List<Quoted>();
        var keys = new List<(int, string)>();
        int i = 0, n = text.Length, line = 1;
        var skipBelow = -1;                       // inside a block scalar: lines indented deeper than this are its text
        var lineStart = true;
        while (i < n)
        {
            if (lineStart)
            {
                lineStart = false;
                var e = text.IndexOf('\n', i); if (e < 0) e = n;
                var indent = 0; while (i + indent < e && text[i + indent] == ' ') indent++;
                var blank = text[i..e].Trim().Length == 0;
                if (skipBelow >= 0)
                {
                    if (blank || indent > skipBelow) { i = e; continue; }
                    skipBelow = -1;
                }
                if (!blank && BlockIndicator(text[i..e]))
                {
                    // the indent that counts is the one of the key (or of the dash) that holds the indicator
                    skipBelow = indent;
                }
            }
            var c = text[i];
            if (c == '\n') { line++; i++; lineStart = true; continue; }
            if (c == '#' && (i == 0 || text[i - 1] is ' ' or '\t' or '\n' or '\r')) { while (i < n && text[i] != '\n') i++; continue; }
            if ((c == '"' || c == '\'') && TokenStart(text, i))
            {
                var startLine = line;
                var (value, end, escaped, broken, lines) = c == '"' ? Double(text, i) : Single(text, i);
                var k = end; while (k < n && text[k] is ' ' or '\t') k++;
                scalars.Add(new Quoted(value, startLine, k < n && text[k] == ':', escaped, broken));
                line += lines;
                i = end;
                continue;
            }
            if (TokenStart(text, i))
            {
                if (c == '<' && i + 1 < n && text[i + 1] == '<' && ColonAfter(text, i + 2)) keys.Add((line, "merge"));
                else if (c == '*') { var t = TokenEnd(text, i); if (ColonAfter(text, t)) keys.Add((line, "alias")); }
                else if (c == '!')
                {
                    // a tag in front of a plain name that is a key (a tag in front of a quoted key is read with the quoted key)
                    var t = TokenEnd(text, i); var w = t; while (w < n && text[w] is ' ' or '\t') w++;
                    if (w > t && w < n && text[w] is not ('"' or '\''))
                    {
                        var s2 = TokenEnd(text, w);
                        if (s2 > w && (text[s2 - 1] == ':' ? s2 - 1 > w : ColonAfter(text, s2))) keys.Add((line, "tag"));
                    }
                }
            }
            i++;
        }
        return new Scan(scalars, keys);
    }

    private static bool ColonAfter(string text, int from)
    {
        var k = from; while (k < text.Length && text[k] is ' ' or '\t') k++;
        return k < text.Length && text[k] == ':' && (k + 1 >= text.Length || text[k + 1] is ' ' or '\t' or '\n' or '\r');
    }

    private static int TokenEnd(string text, int from)
    {
        var k = from; while (k < text.Length && text[k] is not (' ' or '\t' or '\n' or '\r' or ',' or '[' or ']' or '{' or '}')) k++;
        return k;
    }

    /// <summary>Whether a scalar can start at this place: after the start of a line, a sequence dash, a colon, a comma, a bracket, a question mark, or a tag or an anchor.</summary>
    private static bool TokenStart(string text, int i)
    {
        var p = i - 1; while (p >= 0 && text[p] is ' ' or '\t') p--;
        if (p < 0 || text[p] is '\n' or '\r') return true;
        var c = text[p];
        if (c is ',' or '[' or '{' or '?' or ':') return true;
        if (c == '-') return p == 0 || text[p - 1] is ' ' or '\t' or '\n' or '\r';
        var t = p; while (t >= 0 && text[t] is not (' ' or '\t' or '\n' or '\r')) t--;
        return t + 1 <= p && text[t + 1] is '!' or '&' && i - 1 >= 0 && text[i - 1] is ' ' or '\t';
    }

    /// <summary>A line whose value is a block scalar (<c>key: |</c>, <c>- &gt;-</c>): its deeper lines are text, not keys.</summary>
    private static bool BlockIndicator(string line)
    {
        var s = line.TrimEnd();
        var h = s.IndexOf(" #", StringComparison.Ordinal); if (h >= 0) s = s[..h].TrimEnd();
        var k = s.Length - 1;
        while (k >= 0 && (s[k] is '+' or '-' || char.IsAsciiDigit(s[k]))) k--;
        if (k < 0 || s[k] is not ('|' or '>')) return false;
        return k == 0 || s[k - 1] is ' ' or '\t';
    }

    private static (string Value, int End, bool Escaped, bool Broken, int Lines) Single(string text, int start)
    {
        var sb = new StringBuilder(); var broken = false; var lines = 0; var j = start + 1;
        while (j < text.Length)
        {
            var c = text[j];
            if (c == '\'') { if (j + 1 < text.Length && text[j + 1] == '\'') { sb.Append('\''); j += 2; continue; } return (sb.ToString(), j + 1, false, broken, lines); }
            if (c == '\n') { broken = true; lines += Fold(sb, text, ref j); continue; }
            sb.Append(c); j++;
        }
        return (sb.ToString(), j, false, broken, lines);
    }

    private static (string Value, int End, bool Escaped, bool Broken, int Lines) Double(string text, int start)
    {
        var sb = new StringBuilder(); bool escaped = false, broken = false; var lines = 0; var j = start + 1;
        while (j < text.Length)
        {
            var c = text[j];
            if (c == '"') return (sb.ToString(), j + 1, escaped, broken, lines);
            if (c == '\n') { broken = true; lines += Fold(sb, text, ref j); continue; }
            if (c != '\\') { sb.Append(c); j++; continue; }
            escaped = true;
            if (j + 1 >= text.Length) { j++; break; }
            var e = text[j + 1]; j += 2;
            switch (e)
            {
                case '0': sb.Append('\0'); break;
                case 'a': sb.Append('\a'); break;
                case 'b': sb.Append('\b'); break;
                case 't' or '\t': sb.Append('\t'); break;
                case 'n': sb.Append('\n'); break;
                case 'v': sb.Append('\v'); break;
                case 'f': sb.Append('\f'); break;
                case 'r': sb.Append('\r'); break;
                case 'e': sb.Append('\u001b'); break;
                case ' ': sb.Append(' '); break;
                case '"': sb.Append('"'); break;
                case '/': sb.Append('/'); break;
                case '\\': sb.Append('\\'); break;
                case 'N': sb.Append('\u0085'); break;
                case '_': sb.Append('\u00a0'); break;
                case 'L': sb.Append('\u2028'); break;
                case 'P': sb.Append('\u2029'); break;
                case 'x' or 'u' or 'U':
                    var len = e == 'x' ? 2 : e == 'u' ? 4 : 8;
                    if (j + len <= text.Length && int.TryParse(text.AsSpan(j, len), System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out var code) && code is >= 0 and <= 0x10FFFF && code is not (>= 0xD800 and <= 0xDFFF))
                    { sb.Append(char.ConvertFromUtf32(code)); j += len; }
                    else sb.Append('\uFFFD');
                    break;
                case '\r' or '\n':
                    if (e == '\r' && j < text.Length && text[j] == '\n') j++;
                    lines++; broken = true;
                    while (j < text.Length && text[j] is ' ' or '\t') j++;      // an escaped line break joins the lines with nothing between them
                    break;
                default: sb.Append(e); break;
            }
        }
        return (sb.ToString(), j, escaped, broken, lines);
    }

    /// <summary>An unescaped line break inside a quoted scalar folds to one space (blank lines to line breaks); the spaces around it go.</summary>
    private static int Fold(StringBuilder sb, string text, ref int j)
    {
        while (sb.Length > 0 && sb[^1] is ' ' or '\t') sb.Length--;
        var breaks = 0;
        while (j < text.Length && text[j] is ' ' or '\t' or '\r' or '\n')
        {
            if (text[j] == '\n') breaks++;
            j++;
        }
        sb.Append(breaks <= 1 ? " " : new string('\n', breaks - 1));
        return breaks;
    }
}
