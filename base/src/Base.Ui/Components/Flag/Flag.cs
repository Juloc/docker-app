using System.Collections.Concurrent;
using System.Globalization;

namespace Base.Ui;

/// <summary>
/// The flag of a country as a small picture (decision 858): a computer with Windows has no flag emoji, so the flags are files of the base (the 4x3 SVG set of flag-icons, MIT, <c>THIRD-PARTY.md</c>), served under the build id like the icon file.
/// <paramref name="code"/> is an ISO 3166-1 alpha-2 code in any case ("de", "DE"); the file is looked up by it. The image has <c>width</c> and <c>height</c> (no layout shift), loads lazily, and its <c>alt</c> is the name of the country in the page
/// language (<see cref="RegionInfo"/>; on a server that runs with invariant globalization there are no names, so the alt is the code, or <see cref="Label"/> when the app gives the name). An unknown or empty code is not an error:
/// the two letters stand in quiet text instead, an empty one writes nothing. No emoji is ever written.
/// </summary>
public sealed class Flag(string? code) : IComponent
{
    private static readonly Attr Loading = Attr.Of("loading"), Decoding = Attr.Of("decoding");
    private static readonly ConcurrentDictionary<(string Language, string Code), string?> Names = new();

    /// <summary>The codes that have a file: every <c>assets/flags/xx.svg</c> of the base.</summary>
    internal static readonly Lazy<HashSet<string>> Known = new(() =>
        typeof(Flag).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(Prefix, StringComparison.Ordinal) && n.EndsWith(".svg", StringComparison.Ordinal))
            .Select(n => n[Prefix.Length..^4]).ToHashSet(StringComparer.Ordinal));

    internal const string Prefix = "assets/flags/";

    /// <summary>The file of the flags as backgrounds (<c>.zf-de</c>), made from the list above at start: for a list that a script draws (the time zone picker), where an image address per row would be written hundreds of times.</summary>
    internal const string ZoneFile = "zone-flags.css";

    internal static byte[] ZoneCss() =>
        System.Text.Encoding.UTF8.GetBytes(string.Concat(Known.Value.Where(c => c.Length == 2 && c.All(char.IsAsciiLetterLower)).Order(StringComparer.Ordinal).Select(c => $".zf-{c}{{background-image:url(flags/{c}.svg)}}\n")));

    /// <summary>The width in pixels (default 24; the height is three quarters of it).</summary>
    public int Width { get; init; } = 24;

    /// <summary>The name of the country as the app has it (a ready text of the page, encoded when written); it replaces the name taken from the system.</summary>
    public string? Label { get; init; }

    public void Write(ref Html h)
    {
        var text = (code ?? "").Trim();
        if (text.Length == 0) return;
        var key = text.Length == 2 && char.IsAsciiLetter(text[0]) && char.IsAsciiLetter(text[1]) ? text.ToLowerInvariant() : null;
        if (key is null || !Known.Value.Contains(key))
        {
            h.Open(Tag.Span); h.Class("flag-code"u8); h.Text((text.Length > 16 ? text[..16] : text).ToUpperInvariant()); h.Close(Tag.Span);
            return;
        }
        var width = Width is >= 8 and <= 256 ? Width : throw new ArgumentOutOfRangeException(nameof(Width), "A flag is 8 to 256 pixels wide.");
        h.Open(Tag.Img); h.Class("flag"u8);
        h.Set(Attr.Src, h.Icons.Asset("flags/" + key + ".svg"));
        h.Set(Attr.Alt, Label ?? NameOf(h.Texts.Language, key));
        h.Set(Attr.Width, width.ToString(CultureInfo.InvariantCulture)); h.Set(Attr.Height, (width * 3 / 4).ToString(CultureInfo.InvariantCulture));
        h.Set(Loading, "lazy"); h.Set(Decoding, "async");
        h.Close(Tag.Img);
    }

    /// <summary>The name of the country in a language, or the upper-case code when the system has none (invariant globalization, or a code that is no country such as the European Union).</summary>
    internal static string NameOf(string language, string code) =>
        Names.GetOrAdd((language, code), static k => Lookup(k.Language, k.Code)) ?? code.ToUpperInvariant();

    private static string? Lookup(string language, string code)
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);     // DisplayName follows the UI culture of the thread; the writer is synchronous, so nothing runs in between
            var name = new RegionInfo(code.ToUpperInvariant()).DisplayName;
            return string.IsNullOrWhiteSpace(name) || string.Equals(name, code, StringComparison.OrdinalIgnoreCase) ? null : name;
        }
        catch (ArgumentException) { return null; }
        finally { CultureInfo.CurrentUICulture = before; }
    }
}
