using System.Globalization;
using System.Text;

namespace Base.Core.Ics;

/// <summary>The texts of a calendar file: the escapes of RFC 5545 and the cleaning of text that comes from outside.</summary>
public static class IcsText
{
    /// <summary>
    /// Text from outside made safe to show: control characters, the characters that turn text around and private-use characters are removed, and it is cut at <paramref name="max"/> UTF-16 units without splitting a character (a letter keeps its
    /// accent, an emoji stays whole). Line breaks and tabs become a space, or stay line breaks and tabs with <paramref name="keepLines"/>.
    /// </summary>
    public static string Clean(string? text, int max, bool keepLines = false)
    {
        if (string.IsNullOrEmpty(text) || max <= 0) return "";
        var sb = new StringBuilder(Math.Min(text.Length, 256));
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n') continue;
                c = '\n';
            }
            if (c is '\u2028' or '\u2029' or '\u0085') c = '\n';
            if (c is '\n' or '\t') sb.Append(keepLines ? c : ' ');
            else if (char.IsHighSurrogate(c))
            {
                if (i + 1 >= text.Length || !char.IsLowSurrogate(text[i + 1])) continue;
                var low = text[++i];
                if (Rune.GetUnicodeCategory(new Rune(c, low)) != UnicodeCategory.PrivateUse) sb.Append(c).Append(low);
            }
            else if (!Bad(c)) sb.Append(c);
            if (sb.Length - 64 > max) break;                  // enough to cut from (written so that int.MaxValue does not overflow)
        }
        var clean = sb.ToString();
        if (clean.Length > max)
        {
            var end = 0;
            var elements = StringInfo.GetTextElementEnumerator(clean);
            while (elements.MoveNext())
            {
                var next = elements.ElementIndex + ((string)elements.Current).Length;
                if (next > max) break;
                end = next;
            }
            clean = clean[..end];
        }
        return clean.Trim();
    }

    // the joiners (U+200C, U+200D) and other format characters stay: emoji and several scripts need them
    private static bool Bad(char c) =>
        c is '\u061C' or '\u200B' or '\u200E' or '\u200F' or '\uFEFF' or (>= '\u202A' and <= '\u202E') or (>= '\u2060' and <= '\u2069')
        || char.IsControl(c) || char.IsLowSurrogate(c) || char.GetUnicodeCategory(c) == UnicodeCategory.PrivateUse;

    /// <summary>The escapes of a TEXT value, in one pass: <c>\n</c> a line break, <c>\,</c> <c>\;</c> <c>\\</c> the character.</summary>
    internal static string Unescape(string value)
    {
        if (value.IndexOf('\\') < 0) return value;
        var sb = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '\\' && i + 1 < value.Length)
            {
                i++;
                sb.Append(value[i] is 'n' or 'N' ? '\n' : value[i]);
            }
            else sb.Append(value[i]);
        }
        return sb.ToString();
    }

    internal static string Escape(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            switch (c)
            {
                case '\n': sb.Append("\\n"); break;
                case '\r': break;
                case '\\' or ';' or ',': sb.Append('\\').Append(c); break;
                default: sb.Append(c); break;
            }
        }
        return sb.ToString();
    }
}
