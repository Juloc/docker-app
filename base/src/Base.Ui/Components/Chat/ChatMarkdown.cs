using System.Buffers;
using System.Text;

namespace Base.Ui;

/// <summary>
/// The words of an answer: a small Markdown written through the base's HTML writer, so nothing a server or a model says is ever markup (SEC-02, SEC-05). Understood: paragraphs (a line break stays one), headings (all small),
/// **bold**, *italic*, `code`, fenced code (with a copy key), bullet and numbered lists with their levels, block quotes, tables (scroll sideways in themselves, words stay whole), links with an <c>https</c> address and bare
/// https addresses (both open apart, without this window). Everything else is text. The work is linear: a closing mark is looked for within a short distance only.
/// The same renderer writes a stored answer, the page without script and every step of a streaming answer (<see cref="ChatRun"/>), so nothing jumps when the answer ends.
/// </summary>
public sealed class ChatText(string markdown) : IComponent
{
    /// <summary>The Markdown as it was given (what the copy key of an answer copies).</summary>
    public string Source => markdown;

    public void Write(ref Html h)
    {
        var lines = ChatMarkdown.Lines(markdown);
        for (var i = 0; i < lines.Length;)
        {
            if (lines[i].AsSpan().Trim().Length == 0) { i++; continue; }
            i = ChatMarkdown.Block(ref h, lines, i, 0);
        }
    }
}

/// <summary>The reader of the small Markdown: one block at a time, so <see cref="ChatRun"/> can write the blocks one by one.</summary>
internal static class ChatMarkdown
{
    private const int Reach = 1000, MaxDepth = 4, MaxUrl = 2000, MaxQuoteDepth = 3, MaxListDepth = 4, MaxColumns = 12, MaxRows = 200;

    public static string[] Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    /// <summary>Writes the block that starts at the line <paramref name="i"/> (which is not blank) as exactly one element and answers the next line.</summary>
    public static int Block(ref Html h, string[] lines, int i, int quoteDepth)
    {
        var line = lines[i];
        var trimmed = line.AsSpan().TrimStart();
        if (trimmed.StartsWith("```")) return Fence(ref h, lines, i);
        if (trimmed.StartsWith(">") && quoteDepth < MaxQuoteDepth)
        {
            var inner = new List<string>();
            for (; i < lines.Length && lines[i].AsSpan().TrimStart().StartsWith(">"); i++)
            {
                var t = lines[i].AsSpan().TrimStart()[1..];
                inner.Add(t.StartsWith(" ") ? t[1..].ToString() : t.ToString());
            }
            h.Open(Tag.Div); h.Class("md-quote"u8);
            var sub = inner.ToArray();
            for (var k = 0; k < sub.Length;)
            {
                if (sub[k].AsSpan().Trim().Length == 0) { k++; continue; }
                k = Block(ref h, sub, k, quoteDepth + 1);
            }
            h.Close(Tag.Div);
            return i;
        }
        if (TableAt(lines, i)) return Table(ref h, lines, i);
        if (Heading(trimmed) is { } level)
        {
            h.Open(Tag.H3); h.Class("md-h"u8); if (level > 2) h.Class("md-h-small"u8);
            Inline(ref h, trimmed[(level + 1)..].Trim(), 0);
            h.Close(Tag.H3);
            return i + 1;
        }
        if (ListItem(line) is not null) return List(ref h, lines, i, 0);
        // a paragraph: lines until a blank line or the start of another block
        h.Open(Tag.P);
        var first = true;
        while (i < lines.Length && lines[i].AsSpan().Trim().Length > 0 && (first || !StartsBlock(lines, i)))
        {
            if (!first) h.Open(Tag.Br);
            Inline(ref h, lines[i].AsSpan().Trim(), 0);
            first = false; i++;
        }
        h.Close(Tag.P);
        return i;
    }

    private static int Fence(ref Html h, string[] lines, int i)
    {
        var indent = lines[i].Length - lines[i].AsSpan().TrimStart().Length;
        var code = new StringBuilder();
        var any = false;
        for (i++; i < lines.Length && !lines[i].AsSpan().TrimStart().StartsWith("```"); i++)
        {
            var at = 0;
            while (at < indent && at < lines[i].Length && lines[i][at] == ' ') at++;
            if (any) code.Append('\n');
            code.Append(lines[i].AsSpan(at)); any = true;
        }
        h.Open(Tag.Div); h.Class("md-code"u8);
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("sm"u8); h.Class("quiet"u8); h.Class("icon-only"u8); h.Class("md-copy"u8); h.Set(Attr.Type, "button"); h.AttrT(Attr.AriaLabel, "chatpart.copy_code"); h.AttrT(Attr.Title, "chatpart.copy_code");
        Icon.WriteSmall(ref h, Ic.Copy); h.Close(Tag.Button);
        h.Open(Tag.Pre); h.Set(Attr.Tabindex, "0"); h.Open(Tag.Code); h.Text(code.ToString()); h.Close(Tag.Code); h.Close(Tag.Pre);
        h.Close(Tag.Div);
        return i + 1;          // the closing fence (a missing one ends at the end of the text)
    }

    private static int Table(ref Html h, string[] lines, int i)
    {
        var head = Cells(lines[i]);
        h.Open(Tag.Div); h.Class("md-table"u8); h.Set(Attr.Tabindex, "0"); h.Open(Tag.Table); h.Open(Tag.Thead); h.Open(Tag.Tr);
        foreach (var cell in head) { h.Open(Tag.Th); Inline(ref h, cell, 0); h.Close(Tag.Th); }
        h.Close(Tag.Tr); h.Close(Tag.Thead); h.Open(Tag.Tbody);
        var rows = 0;
        for (i += 2; i < lines.Length && lines[i].Contains('|') && lines[i].AsSpan().Trim().Length > 0 && rows < MaxRows; i++, rows++)
        {
            var cells = Cells(lines[i]);
            h.Open(Tag.Tr);
            for (var c = 0; c < head.Count; c++) { h.Open(Tag.Td); if (c < cells.Count) Inline(ref h, cells[c], 0); h.Close(Tag.Td); }
            h.Close(Tag.Tr);
        }
        h.Close(Tag.Tbody); h.Close(Tag.Table); h.Close(Tag.Div);
        return i;
    }

    /// <summary>A list from line <paramref name="i"/> with its levels: an item indented more than the one before opens a list inside it; blank lines between two items of the same kind do not end it.</summary>
    private static int List(ref Html h, string[] lines, int i, int depth)
    {
        var head = ListItem(lines[i])!.Value;
        var tag = head.Ordered ? Tag.Ol : Tag.Ul;
        h.Open(tag);
        if (head.Ordered && head.Number > 1) h.Set(Attr.Start, head.Number.ToString(System.Globalization.CultureInfo.InvariantCulture));
        while (i < lines.Length && ListItem(lines[i]) is { } item && item.Ordered == head.Ordered && item.Indent < head.Indent + 2)
        {
            h.Open(Tag.Li);
            Inline(ref h, lines[i].AsSpan(item.TextAt).Trim(), 0);
            i++;
            while (i < lines.Length)
            {
                var next = NextText(lines, i);
                if (next >= lines.Length) break;
                if (ListItem(lines[next]) is { } deeper)
                {
                    if (deeper.Indent < head.Indent + 2 || depth + 1 >= MaxListDepth) break;
                    i = List(ref h, lines, next, depth + 1);
                    continue;
                }
                // a line that goes on the item's words, directly under it and indented
                if (next != i || lines[i].Length - lines[i].AsSpan().TrimStart().Length <= head.Indent || StartsBlock(lines, i)) break;
                h.Open(Tag.Br); Inline(ref h, lines[i].AsSpan().Trim(), 0); i++;
            }
            h.Close(Tag.Li);
            var after = NextText(lines, i);
            if (after < lines.Length && ListItem(lines[after]) is { } sibling && sibling.Ordered == head.Ordered && sibling.Indent < head.Indent + 2 && sibling.Indent >= head.Indent - 1) i = after;
        }
        h.Close(tag);
        return i;
    }

    private static int NextText(string[] lines, int i)
    {
        while (i < lines.Length && lines[i].AsSpan().Trim().Length == 0) i++;
        return i;
    }

    public static List<string> Cells(string line)
    {
        var t = line.Trim();
        if (t.StartsWith('|')) t = t[1..];
        if (t.EndsWith('|') && !t.EndsWith("\\|", StringComparison.Ordinal)) t = t[..^1];
        return [.. t.Replace("\\|", "\u0001").Split('|').Select(c => c.Replace('\u0001', '|').Trim())];
    }

    private static bool IsDelimiterRow(string line)
    {
        if (!line.Contains('-')) return false;
        var cells = Cells(line);
        return cells.Count > 0 && cells.All(c => c.Length >= 1 && c.Trim(':').Length > 0 && c.Trim(':').All(ch => ch == '-'));
    }

    public static bool TableAt(string[] lines, int i)
        => i + 1 < lines.Length && lines[i].Contains('|') && IsDelimiterRow(lines[i + 1]) && Cells(lines[i]).Count is > 0 and <= MaxColumns && Cells(lines[i]).Count == Cells(lines[i + 1]).Count;

    public static bool StartsBlock(string[] lines, int i)
    {
        var line = lines[i];
        var t = line.AsSpan().TrimStart();
        return t.StartsWith("```") || t.StartsWith(">") || Heading(t) is not null || ListItem(line) is not null || TableAt(lines, i);
    }

    private static int? Heading(ReadOnlySpan<char> t)
    {
        var n = 0;
        while (n < t.Length && t[n] == '#') n++;
        return n is >= 1 and <= 6 && n < t.Length && t[n] == ' ' ? n : null;
    }

    private readonly record struct Item(bool Ordered, int Indent, int TextAt, int Number);

    private static Item? ListItem(string line)
    {
        var i = 0;
        while (i < line.Length && line[i] == ' ') i++;
        if (i + 1 < line.Length && line[i] is '-' or '*' or '+' && line[i + 1] == ' ') return new Item(false, i, i + 2, 0);
        var d = i;
        while (d < line.Length && d - i < 9 && char.IsAsciiDigit(line[d])) d++;
        return d > i && d + 1 < line.Length && line[d] is '.' or ')' && line[d + 1] == ' ' ? new Item(true, i, d + 2, int.Parse(line.AsSpan(i, d - i), System.Globalization.CultureInfo.InvariantCulture)) : null;
    }

    private static void Inline(ref Html h, ReadOnlySpan<char> s, int depth, bool inLink = false)
    {
        var run = 0;
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (c == 'h' && !inLink && (i == 0 || !char.IsLetterOrDigit(s[i - 1])) && BareUrlAt(s, i) is var length and > 0)
            {
                Flush(ref h, s, run, i);
                var url = s.Slice(i, length);
                h.Open(Tag.A); h.Set(Attr.Href, url.ToString()); h.NewTab(); h.Text(url); h.Close(Tag.A);
                i += length; run = i; continue;
            }
            if (c is not ('`' or '*' or '_' or '[' or '\\')) { i++; continue; }
            if (c == '\\' && i + 1 < s.Length && !char.IsAsciiLetterOrDigit(s[i + 1]) && !char.IsWhiteSpace(s[i + 1]))
            {
                Flush(ref h, s, run, i); h.Text(s.Slice(i + 1, 1)); i += 2; run = i; continue;
            }
            if (c == '`')
            {
                var end = IndexOf(s, '`', i + 1);
                if (end > i + 1) { Flush(ref h, s, run, i); h.Open(Tag.Code); h.Text(s[(i + 1)..end]); h.Close(Tag.Code); i = end + 1; run = i; continue; }
            }
            else if (c is '*' or '_' && depth < MaxDepth)
            {
                var two = i + 1 < s.Length && s[i + 1] == c;
                var mark = two ? 2 : 1;
                var boundary = c == '*' || i == 0 || !char.IsLetterOrDigit(s[i - 1]);
                if (boundary && i + mark < s.Length && !char.IsWhiteSpace(s[i + mark]))
                {
                    var end = Closing(s, i + mark, c, mark);
                    if (end > 0)
                    {
                        Flush(ref h, s, run, i);
                        h.Open(two ? Tag.Strong : Tag.Em); Inline(ref h, s[(i + mark)..end], depth + 1, inLink); h.Close(two ? Tag.Strong : Tag.Em);
                        i = end + mark; run = i; continue;
                    }
                }
                if (two) { i += 2; continue; }
            }
            else if (c == '[' && depth < MaxDepth && !inLink)
            {
                var close = IndexOf(s, ']', i + 1);
                if (close > 0 && close + 1 < s.Length && s[close + 1] == '(')
                {
                    var end = IndexOf(s, ')', close + 2);
                    if (end > 0)
                    {
                        var label = s[(i + 1)..close]; var url = s[(close + 2)..end].Trim();
                        Flush(ref h, s, run, i);
                        if (SafeUrl(url))
                        {
                            h.Open(Tag.A); h.Set(Attr.Href, url.ToString()); h.NewTab(); Inline(ref h, label, depth + 1, inLink: true); h.Close(Tag.A);
                        }
                        else Inline(ref h, label, depth + 1);          // any other address is not a link: only its words are shown
                        i = end + 1; run = i; continue;
                    }
                }
            }
            i++;
        }
        Flush(ref h, s, run, s.Length);
    }

    private static int BareUrlAt(ReadOnlySpan<char> s, int at)
    {
        var rest = s[at..];
        if (!rest.StartsWith("https://", StringComparison.Ordinal)) return 0;
        var end = 0;
        while (end < rest.Length && !char.IsWhiteSpace(rest[end]) && rest[end] is not ('<' or '>' or '"' or '\\' or '`') && end < MaxUrl) end++;
        while (end > 0 && rest[end - 1] is '.' or ',' or ';' or ':' or '!' or '?' or ')' or ']' or '\'' or '*') end--;
        return SafeUrl(rest[..end]) ? end : 0;
    }

    /// <summary>An address a link of an answer may have: <c>https</c>, absolute, a host, no user part, no blank or control character.</summary>
    internal static bool SafeUrl(ReadOnlySpan<char> url)
    {
        if (url.Length < 9 || url.Length > MaxUrl || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return false;
        foreach (var ch in url) if (char.IsControl(ch) || char.IsWhiteSpace(ch) || ch == '\\') return false;
        return Uri.TryCreate(url.ToString(), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host.Length > 0 && u.UserInfo.Length == 0;
    }

    private static void Flush(ref Html h, ReadOnlySpan<char> s, int from, int to)
    {
        if (to > from) h.Text(s[from..to]);
    }

    private static int IndexOf(ReadOnlySpan<char> s, char c, int from)
    {
        var limit = Math.Min(s.Length, from + Reach);
        for (var i = from; i < limit; i++) if (s[i] == c) return i;
        return -1;
    }

    private static int Closing(ReadOnlySpan<char> s, int from, char c, int mark)
    {
        var limit = Math.Min(s.Length, from + Reach);
        for (var i = from + 1; i + mark <= limit; i++)
        {
            if (s[i] != c || char.IsWhiteSpace(s[i - 1]) || (mark == 2 && s[i + 1] != c)) continue;
            if (mark == 1 && i + 1 < s.Length && s[i + 1] == c) { i++; continue; }
            if (c == '_' && i + mark < s.Length && char.IsLetterOrDigit(s[i + mark])) continue;
            return i;
        }
        return -1;
    }

    // ---- while an answer is still being written ----

    /// <summary>
    /// The text of a running answer as it is shown: what would look like raw marks until the next words come is held back or closed (a lone "-", a table whose line of dashes is not there yet, an open ** or `, a link whose
    /// address is half typed). The stored answer is the whole text; this only tidies the picture.
    /// </summary>
    public static string Tidy(string text)
    {
        var lines = Lines(text).ToList();
        var fences = 0;
        foreach (var l in lines) if (l.AsSpan().TrimStart().StartsWith("```")) fences++;
        if (fences % 2 == 1)
        {
            // a last line that is only the start of the closing fence is not shown as code
            if (lines[^1].AsSpan().Trim() is var end && end.Length is > 0 and < 3 && end.IndexOfAnyExcept('`') < 0) lines.RemoveAt(lines.Count - 1);
            return string.Join('\n', lines);
        }
        var last = lines[^1];
        var t = last.AsSpan().Trim();
        if (t.Length > 0 && (t.IndexOfAnyExcept("#-*+`>|_ ") < 0 || IsNumberOnly(t))) { lines.RemoveAt(lines.Count - 1); return string.Join('\n', lines); }
        // a table that is not one yet: the trailing lines that begin with a bar, while no line of dashes completes them
        var from = lines.Count;
        while (from > 0 && lines[from - 1].AsSpan().TrimStart().StartsWith("|")) from--;
        if (from < lines.Count && !Enumerable.Range(from, lines.Count - from).Any(k => TableAt([.. lines], k))) { lines.RemoveRange(from, lines.Count - from); return string.Join('\n', lines); }
        if (t.Length == 0 || t.StartsWith("|")) return string.Join('\n', lines);
        lines[^1] = CloseInline(last);
        return string.Join('\n', lines);
    }

    private static bool IsNumberOnly(ReadOnlySpan<char> t)
    {
        var d = 0;
        while (d < t.Length && char.IsAsciiDigit(t[d])) d++;
        return d > 0 && (d == t.Length || (d == t.Length - 1 && t[d] is '.' or ')'));
    }

    private static string CloseInline(string line)
    {
        var open = line.LastIndexOf('[');
        if (open >= 0)
        {
            var close = line.IndexOf("](", open, StringComparison.Ordinal);
            if (close > 0 && line.IndexOf(')', close + 2) < 0) line = line[..open] + line[(open + 1)..close];
            else if (close < 0 && line.IndexOf(']', open) < 0) line = line[..open] + line[(open + 1)..];
        }
        var ticks = line.Count(c => c == '`');
        if (ticks % 2 == 1) line = line.EndsWith('`') ? line[..^1] : line + "`";
        var bold = 0;
        for (var i = line.IndexOf("**", StringComparison.Ordinal); i >= 0; i = line.IndexOf("**", i + 2, StringComparison.Ordinal)) bold++;
        if (bold % 2 == 1) line = line.EndsWith("**", StringComparison.Ordinal) ? line[..^2] : line.TrimEnd('*', ' ') + "**";
        return line;
    }
}
