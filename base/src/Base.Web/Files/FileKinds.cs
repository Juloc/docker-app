using System.Globalization;
using System.Text;

namespace Base.Web.Files;

/// <summary>
/// What the first bytes of a file say it is, and the one list of what a response may be served as (FILE-02). The browser's own claim (<c>Content-Type</c> of the upload part) is kept apart as the declared type and is NEVER served: a download is answered with
/// the sniffed type, and what the list does not know is <c>application/octet-stream</c>. The list is small on purpose; a type is added with a test, not by a setting.
/// </summary>
public static class FileKinds
{
    public const string Binary = "application/octet-stream", Text = "text/plain";

    /// <summary>How many bytes the upload reads before it decides (a signature is in the first twelve; text is judged on this much).</summary>
    public const int HeadBytes = 512;

    /// <summary>The types a response may carry INLINE (FILE-03): pictures a browser draws without running anything, and PDF (drawn by the browser's own viewer, answered with <c>nosniff</c>). Everything else, whatever its type, is an attachment.</summary>
    public static readonly IReadOnlySet<string> Inline = new HashSet<string> { "image/png", "image/jpeg", "image/gif", "image/webp", "application/pdf" };

    /// <summary>Pictures (a thumbnail is made of these later, F3).</summary>
    public static bool IsImage(string type) => type is "image/png" or "image/jpeg" or "image/gif" or "image/webp";

    // the first byte is 0x89: a text literal would encode it as two bytes (U+0089 in UTF-8), so the signature is bytes
    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>The type the first bytes say, from the allow-list: a picture (png, jpeg, gif, webp), a pdf, a zip, plain text (valid UTF-8 without control characters but tab, line breaks and form feed), else <see cref="Binary"/>. Never SVG or HTML: they have no signature here, and a text file that holds them is text/plain, served as an attachment.</summary>
    public static string Sniff(ReadOnlySpan<byte> head)
    {
        if (head.StartsWith(PngSignature)) return "image/png";
        if (head.Length >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF) return "image/jpeg";
        if (head.StartsWith("GIF87a"u8) || head.StartsWith("GIF89a"u8)) return "image/gif";
        if (head.Length >= 12 && head[..4].SequenceEqual("RIFF"u8) && head.Slice(8, 4).SequenceEqual("WEBP"u8)) return "image/webp";
        if (head.StartsWith("%PDF-"u8)) return "application/pdf";
        if (head.StartsWith("PK\x03\x04"u8) || head.StartsWith("PK\x05\x06"u8)) return "application/zip";
        return IsText(head) ? Text : Binary;
    }

    private static bool IsText(ReadOnlySpan<byte> head)
    {
        if (head.Length == 0) return false;
        foreach (var b in head)
            if ((b < 0x20 && b is not (0x09 or 0x0A or 0x0C or 0x0D)) || b == 0x7F) return false;
        if (System.Text.Unicode.Utf8.IsValid(head)) return true;
        // a character cut off by the end of the sample is no fault
        for (var cut = 1; cut <= 3 && cut < head.Length; cut++)
            if (System.Text.Unicode.Utf8.IsValid(head[..^cut])) return true;
        return false;
    }

    /// <summary>The declared type as it is kept: <c>type/subtype</c> of letters, digits and <c>.+-</c> in at most 100 characters, parameters cut off, lower case; else empty. Kept for comparison, never served.</summary>
    public static string CleanDeclared(string? declared)
    {
        if (string.IsNullOrWhiteSpace(declared)) return "";
        var main = declared.Split(';')[0].Trim().ToLowerInvariant();
        if (main.Length is < 3 or > 100) return "";
        var slash = main.IndexOf('/');
        if (slash < 1 || slash == main.Length - 1 || main.IndexOf('/', slash + 1) >= 0) return "";
        return main.All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '.' or '+' or '-') ? main : "";
    }

    /// <summary>The type a response is served as: the sniffed one, which is on the list by construction (a value that is not, as an old row might be, is the binary type).</summary>
    public static string Served(string sniffed) => sniffed is Text or "application/zip" || Inline.Contains(sniffed) ? sniffed : Binary;
}

/// <summary>The name of a file as it is kept and shown (FILE-01): never a path and never the base of one, free of control and direction characters, at most 150 characters (the ending stays).</summary>
public static class FileNames
{
    public const int Max = 150;

    public const string Fallback = "file";

    /// <summary>Cleans the name the browser sent: the part after the last <c>/</c> or <c>\</c>, no control, format or direction characters, the characters Windows forbids replaced by <c>_</c>, folded blanks, no leading dot, cut to <see cref="Max"/> with its ending kept.</summary>
    public static string Clean(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Fallback;
        var name = raw[(Math.Max(raw.LastIndexOf('/'), raw.LastIndexOf('\\')) + 1)..];
        try { name = name.Normalize(NormalizationForm.FormC); }
        catch (ArgumentException) { return Fallback; }
        var sb = new StringBuilder(name.Length);
        foreach (var rune in name.EnumerateRunes())
        {
            var cat = Rune.GetUnicodeCategory(rune);
            if (Rune.IsControl(rune) || cat is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned) continue;
            if (rune.Value == 0xFFFD) continue;
            if (Rune.IsWhiteSpace(rune)) sb.Append(' ');
            else if (rune.Value is '<' or '>' or ':' or '"' or '|' or '?' or '*') sb.Append('_');
            else sb.Append(rune.ToString());
        }
        var clean = string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).TrimStart('.').TrimEnd('.', ' ');
        if (clean.Length == 0) return Fallback;
        if (clean.Length <= Max) return clean;
        var dot = clean.LastIndexOf('.');
        var ending = dot > 0 && clean.Length - dot <= 16 ? clean[dot..] : "";
        var keep = Max - ending.Length;
        if (char.IsHighSurrogate(clean[keep - 1])) keep--;
        return clean[..keep].TrimEnd(' ', '.') + ending;
    }
}
