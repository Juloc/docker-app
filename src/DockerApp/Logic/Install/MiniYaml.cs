using System.Text;

namespace DockerApp.Install;

/// <summary>A node of a read YAML text: a scalar (text null for a null), a mapping in the order written, or a list. Every node knows its line, so a refusal can name it.</summary>
internal abstract class Y(int line)
{
    public int Line { get; } = line;
}

internal sealed class YScalar(string? text, bool quoted, int line) : Y(line)
{
    /// <summary>The text of the scalar; null for an empty value, <c>null</c> and <c>~</c>.</summary>
    public string? Text { get; } = text;

    public bool Quoted { get; } = quoted;

    /// <summary>true or false as an unquoted word (YAML 1.2 core); null for anything else.</summary>
    public bool? Bool => !Quoted && Text is "true" or "false" ? Text == "true" : null;
}

internal sealed class YMap(int line) : Y(line)
{
    public List<(string Key, Y Value, int Line)> Entries { get; } = [];

    public Y? Get(string key) { foreach (var e in Entries) if (e.Key == key) return e.Value; return null; }

    public bool Has(string key) => Entries.Any(e => e.Key == key);
}

internal sealed class YSeq(int line) : Y(line)
{
    public List<Y> Items { get; } = [];
}

/// <summary>A text this reader refuses: the fixed word of the reason and the line.</summary>
internal sealed class YamlError(string code, int line) : Exception(code + " (line " + line + ")")
{
    public string Code { get; } = code;

    public int Line { get; } = line;
}

/// <summary>
/// A reader for the subset of YAML that Compose files are written in (own code, no package; the same subset as <see cref="DockerApp.Stacks.ComposeModel"/> but a whole tree): block mappings and lists, plain and quoted scalars, flow lists and maps on one line,
/// block scalars (<c>|</c> and <c>&gt;</c>) and comments. Refused with a fixed word, never guessed: anchors, aliases, tags, merge keys, several documents, tabs in the indent, a scalar over several lines, a flow collection over several lines, a key twice.
/// </summary>
internal sealed class MiniYaml
{
    public const int MaxLines = 20_000, MaxDepth = 24;

    private sealed record Line(int No, int Indent, string Text, string Raw);

    private readonly List<Line> _lines = [];
    private int _p, _depth;

    private MiniYaml() { }

    /// <summary>Reads a text whose top level is a mapping. Throws <see cref="YamlError"/>.</summary>
    public static YMap Parse(string text)
    {
        var raw = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        if (raw.Length > MaxLines) throw new YamlError("too_long", MaxLines);
        var y = new MiniYaml();
        var started = false;
        for (var i = 0; i < raw.Length; i++)
        {
            var r = raw[i];
            var indent = 0;
            while (indent < r.Length && r[indent] == ' ') indent++;
            if (indent < r.Length && r[indent] == '\t') throw new YamlError("tab", i + 1);
            var t = StripComment(r[indent..]).TrimEnd();
            if (t.Length > 0 && indent == 0)
            {
                if (t == "---" && !started) { started = true; continue; }
                if (t is "---" or "...") throw new YamlError("several_documents", i + 1);
                if (t[0] == '%') throw new YamlError("directive", i + 1);
            }
            if (t.Length > 0) started = true;
            y._lines.Add(new Line(i + 1, indent, t, r));
        }
        var first = y.Peek();
        if (first is null) return new YMap(1);
        if (first.Indent != 0 || IsItem(first.Text)) throw new YamlError("top_level", first.No);
        var map = y.ParseMap(0);
        if (y.Peek() is { } left) throw new YamlError("indent", left.No);
        return map;
    }

    // ---- lines

    private Line? Peek()
    {
        while (_p < _lines.Count && _lines[_p].Text.Length == 0) _p++;
        return _p < _lines.Count ? _lines[_p] : null;
    }

    private static bool IsItem(string t) => t == "-" || t.StartsWith("- ", StringComparison.Ordinal);

    /// <summary>The line without its comment: a # that follows a space (or starts the line) outside a quoted scalar.</summary>
    private static string StripComment(string s)
    {
        char quote = '\0';
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (quote != '\0')
            {
                if (quote == '"' && c == '\\') { i++; continue; }
                if (c == quote) { if (quote == '\'' && i + 1 < s.Length && s[i + 1] == '\'') { i++; continue; } quote = '\0'; }
                continue;
            }
            if ((c is '"' or '\'') && (i == 0 || s[i - 1] is ' ' or '[' or '{' or ',' or ':' or '-')) { quote = c; continue; }
            if (c == '#' && (i == 0 || s[i - 1] == ' ')) return s[..i];
        }
        return s;
    }

    // ---- blocks

    private Y ParseBlock(int indent)
    {
        if (++_depth > MaxDepth) throw new YamlError("too_deep", Peek()?.No ?? 0);
        try
        {
            var l = Peek()!;
            return IsItem(l.Text) ? ParseSeq(indent) : ParseMap(indent);
        }
        finally { _depth--; }
    }

    private YMap ParseMap(int indent)
    {
        var map = new YMap(Peek()!.No);
        while (Peek() is { } l && l.Indent >= indent)
        {
            if (l.Indent > indent) throw new YamlError("indent", l.No);
            if (IsItem(l.Text)) break;
            if (!SplitKey(l.Text, l.No, out var key, out var rest)) throw new YamlError("not_a_key", l.No);
            if (key == "<<") throw new YamlError("merge_key", l.No);
            if (map.Has(key)) throw new YamlError("duplicate_key", l.No);
            _p++;
            Y value;
            if (rest.Length == 0)
            {
                var n = Peek();
                if (n is not null && n.Indent > indent) value = ParseBlock(n.Indent);
                else if (n is not null && n.Indent == indent && IsItem(n.Text)) value = ParseSeq(indent);
                else value = new YScalar(null, false, l.No);
            }
            else if (rest[0] is '|' or '>') value = BlockScalar(indent, rest, l.No);
            else
            {
                value = Inline(rest, l.No);
                if (Peek() is { } n && n.Indent > indent) throw new YamlError("multiline_scalar", n.No);
            }
            map.Entries.Add((key, value, l.No));
        }
        return map;
    }

    private YSeq ParseSeq(int indent)
    {
        var seq = new YSeq(Peek()!.No);
        while (Peek() is { } l && l.Indent == indent && IsItem(l.Text))
        {
            var rest = l.Text == "-" ? "" : l.Text[2..].TrimStart();
            var offset = l.Text.Length - rest.Length;
            if (rest.Length == 0)
            {
                _p++;
                seq.Items.Add(Peek() is { } n && n.Indent > indent ? ParseBlock(n.Indent) : new YScalar(null, false, l.No));
            }
            else if (IsItem(rest)) throw new YamlError("nested_list", l.No);
            else if (rest[0] is '|' or '>') { _p++; seq.Items.Add(BlockScalar(indent, rest, l.No)); }
            else if (SplitKey(rest, l.No, out _, out _))
            {
                // "- key: value" starts a mapping whose keys stand at the column of the first key
                _lines[_p] = new Line(l.No, indent + offset, rest, l.Raw);
                seq.Items.Add(ParseMap(indent + offset));
            }
            else { _p++; seq.Items.Add(Inline(rest, l.No)); }
        }
        return seq;
    }

    /// <summary>The key of a line "key: value" or "key:"; false for a line that is not a mapping entry.</summary>
    private static bool SplitKey(string text, int line, out string key, out string rest)
    {
        key = rest = "";
        int end;
        if (text[0] is '"' or '\'')
        {
            var (value, next) = Quoted(text, 0, line);
            var k = next; while (k < text.Length && text[k] == ' ') k++;
            if (k >= text.Length || text[k] != ':' || (k + 1 < text.Length && text[k + 1] != ' ')) return false;
            key = value; end = k;
        }
        else
        {
            if (text[0] is '[' or '{' or '&' or '*' or '!' or '|' or '>' or '%' or '@' or '`') return false;
            end = -1;
            for (var i = 0; i < text.Length; i++)
                if (text[i] == ':' && (i + 1 == text.Length || text[i + 1] == ' ')) { end = i; break; }
            if (end <= 0) return false;
            key = text[..end].TrimEnd();
        }
        rest = text[(end + 1)..].Trim();
        return key.Length > 0;
    }

    private Y BlockScalar(int parentIndent, string indicator, int line)
    {
        var fold = indicator[0] == '>';
        var chomp = indicator.Contains('-', StringComparison.Ordinal) ? '-' : indicator.Contains('+', StringComparison.Ordinal) ? '+' : 'c';
        var body = new List<string>();
        var blockIndent = -1;
        while (_p < _lines.Count)
        {
            var l = _lines[_p];
            var blank = l.Raw.Trim().Length == 0;
            var indent = 0; while (indent < l.Raw.Length && l.Raw[indent] == ' ') indent++;
            if (!blank && indent <= parentIndent) break;
            if (!blank && blockIndent < 0) blockIndent = indent;
            body.Add(blank ? "" : l.Raw[Math.Min(blockIndent, indent)..].TrimEnd('\r'));
            _p++;
        }
        while (body.Count > 0 && body[^1].Length == 0) body.RemoveAt(body.Count - 1);
        var text = new StringBuilder();
        for (var i = 0; i < body.Count; i++)
        {
            if (i > 0) text.Append(fold && body[i].Length > 0 && body[i - 1].Length > 0 && body[i][0] != ' ' ? ' ' : '\n');
            text.Append(body[i]);
        }
        if (chomp != '-' && body.Count > 0) text.Append('\n');
        return new YScalar(text.ToString(), true, line);
    }

    // ---- values on one line

    private static Y Inline(string s, int line)
    {
        var at = 0;
        var value = Flow(s, ref at, line, 0, topLevel: true);
        while (at < s.Length && s[at] == ' ') at++;
        if (at < s.Length) throw new YamlError("not_readable", line);
        return value;
    }

    private static Y Flow(string s, ref int at, int line, int depth, bool topLevel)
    {
        if (depth > MaxDepth) throw new YamlError("too_deep", line);
        while (at < s.Length && s[at] == ' ') at++;
        if (at >= s.Length) return new YScalar(null, false, line);
        var c = s[at];
        if (c == '[')
        {
            var seq = new YSeq(line);
            at++;
            while (true)
            {
                while (at < s.Length && s[at] == ' ') at++;
                if (at >= s.Length) throw new YamlError("flow_multiline", line);
                if (s[at] == ']') { at++; return seq; }
                seq.Items.Add(Flow(s, ref at, line, depth + 1, false));
                while (at < s.Length && s[at] == ' ') at++;
                if (at < s.Length && s[at] == ',') at++;
                else if (at >= s.Length || s[at] != ']') throw new YamlError(at >= s.Length ? "flow_multiline" : "not_readable", line);
            }
        }
        if (c == '{')
        {
            var map = new YMap(line);
            at++;
            while (true)
            {
                while (at < s.Length && s[at] == ' ') at++;
                if (at >= s.Length) throw new YamlError("flow_multiline", line);
                if (s[at] == '}') { at++; return map; }
                string key;
                if (s[at] is '"' or '\'') { (key, at) = Quoted(s, at, line); }
                else
                {
                    var start = at;
                    while (at < s.Length && s[at] != ':' && s[at] != ',' && s[at] != '}') at++;
                    key = s[start..at].Trim();
                }
                while (at < s.Length && s[at] == ' ') at++;
                if (key.Length == 0 || key == "<<") throw new YamlError(key == "<<" ? "merge_key" : "not_readable", line);
                if (map.Has(key)) throw new YamlError("duplicate_key", line);
                Y v = new YScalar(null, false, line);
                if (at < s.Length && s[at] == ':') { at++; v = Flow(s, ref at, line, depth + 1, false); }
                map.Entries.Add((key, v, line));
                while (at < s.Length && s[at] == ' ') at++;
                if (at < s.Length && s[at] == ',') at++;
                else if (at >= s.Length || s[at] != '}') throw new YamlError(at >= s.Length ? "flow_multiline" : "not_readable", line);
            }
        }
        if (c is '"' or '\'')
        {
            var (value, next) = Quoted(s, at, line);
            at = next;
            return new YScalar(value, true, line);
        }
        if (c is '&' or '*' or '!' or '@' or '`' or '%') throw new YamlError("anchor_or_tag", line);
        if (c is '|' or '>') throw new YamlError("not_readable", line);
        // a plain scalar: to the end of the line at the top, to a comma or a closing bracket inside a flow collection
        var from = at;
        while (at < s.Length && (topLevel || s[at] is not (',' or ']' or '}'))) at++;
        var text = s[from..at].Trim();
        if (text.Length > 0 && text[0] is '[' or '{') throw new YamlError("not_readable", line);
        return new YScalar(text is "" or "null" or "~" ? null : text, false, line);
    }

    /// <summary>A quoted scalar starting at <paramref name="at"/>: its meaning and the index after the closing quote.</summary>
    private static (string Value, int Next) Quoted(string s, int at, int line)
    {
        var quote = s[at];
        var sb = new StringBuilder();
        for (var i = at + 1; i < s.Length; i++)
        {
            var c = s[i];
            if (quote == '\'')
            {
                if (c == '\'') { if (i + 1 < s.Length && s[i + 1] == '\'') { sb.Append('\''); i++; continue; } return (sb.ToString(), i + 1); }
                sb.Append(c);
                continue;
            }
            if (c == '"') return (sb.ToString(), i + 1);
            if (c != '\\') { sb.Append(c); continue; }
            if (++i >= s.Length) break;
            switch (s[i])
            {
                case 'n': sb.Append('\n'); break;
                case 't': sb.Append('\t'); break;
                case '"': sb.Append('"'); break;
                case '\\': sb.Append('\\'); break;
                case '/': sb.Append('/'); break;
                case ' ': sb.Append(' '); break;
                case '0': sb.Append('\0'); break;
                case 'x' or 'u' or 'U':
                    {
                        var n = s[i] == 'x' ? 2 : s[i] == 'u' ? 4 : 8;
                        if (i + n >= s.Length) throw new YamlError("not_readable", line);
                        if (!int.TryParse(s.AsSpan(i + 1, n), System.Globalization.NumberStyles.HexNumber, null, out var code) || code is < 0 or > 0x10FFFF || code is >= 0xD800 and <= 0xDFFF) throw new YamlError("not_readable", line);
                        sb.Append(char.ConvertFromUtf32(code));
                        i += n;
                        break;
                    }
                default: throw new YamlError("not_readable", line);
            }
        }
        throw new YamlError("unclosed_quote", line);
    }
}
