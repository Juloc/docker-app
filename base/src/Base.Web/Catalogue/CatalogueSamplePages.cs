using System.Globalization;
using System.Text;

namespace Base.Web.Catalogue;

/// <summary>
/// Made-up page pictures for the catalogue's document examples (<c>DocView</c>): two pages of a long narrow receipt and three pages of a letter-like document, drawn as small SVG pictures served from this server's own origin
/// (<c>/base/catalog/sample/&lt;name&gt;.svg</c>). Nothing in them is real: the shop, the lines and the amounts are invented. Not part of an app; an app serves the pages of its own documents.
/// </summary>
internal static class CatalogueSamplePages
{
    public const string Prefix = "/base/catalog/sample/";

    /// <summary>The names served and their pixel sizes.</summary>
    public static readonly (string Name, int Width, int Height)[] All = [("receipt-1", 360, 900), ("receipt-2", 360, 700), ("doc-1", 600, 849), ("doc-2", 600, 849), ("doc-3", 600, 849), ("screen-1", 320, 200), ("screen-2", 320, 200), ("screen-3", 320, 200), .. CatalogueSampleArt.All];

    public static string Path(string name) => Prefix + name + ".svg";

    public static byte[]? Read(string name)
    {
        var size = Array.Find(All, a => a.Name == name);
        if (size.Name is null) return null;
        if (name.StartsWith("poster-", StringComparison.Ordinal) || name.StartsWith("wide-", StringComparison.Ordinal)) return CatalogueSampleArt.Draw(name, size.Width, size.Height);
        if (name.StartsWith("screen", StringComparison.Ordinal)) return Encoding.UTF8.GetBytes(Screen(name[^1] - '1'));
        var svg = new StringBuilder();
        svg.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {size.Width} {size.Height}\" width=\"{size.Width}\" height=\"{size.Height}\"><rect width=\"100%\" height=\"100%\" fill=\"#fffdf7\"/>");
        var lines = Lines(name);
        var y = name.StartsWith("receipt", StringComparison.Ordinal) ? 48 : 70;
        foreach (var (text, bold) in lines)
        {
            var step = name.StartsWith("receipt", StringComparison.Ordinal) ? 26 : 30;
            svg.Append(CultureInfo.InvariantCulture, $"<text x=\"{(name.StartsWith("receipt", StringComparison.Ordinal) ? 28 : 56)}\" y=\"{y}\" font-family=\"monospace\" font-size=\"{(bold ? 20 : 15)}\" font-weight=\"{(bold ? 700 : 400)}\" fill=\"#2a2a2a\">{text}</text>");
            y += bold ? step + 8 : step;
        }
        svg.Append("</svg>");
        return Encoding.UTF8.GetBytes(svg.ToString());
    }

    // a made-up screen of an app: a list, settings, a profile
    private static string Screen(int kind)
    {
        var svg = new StringBuilder("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 160 100\" width=\"320\" height=\"200\"><rect width=\"160\" height=\"100\" fill=\"#f4f3fb\"/><rect width=\"34\" height=\"100\" fill=\"#e8e6f6\"/>");
        void Bar(int x, int y, int w, string fill, int h = 5) => svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"{x}\" y=\"{y}\" width=\"{w}\" height=\"{h}\" rx=\"{h / 2}\" fill=\"{fill}\"/>");
        void Sheet(int x, int y, int w, int h) => svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"{x}\" y=\"{y}\" width=\"{w}\" height=\"{h}\" rx=\"6\" fill=\"#ffffff\"/>");
        const string accent = "#6b4ef5", strong = "#4b4860", soft = "#c9c6da";
        Bar(6, 7, 10, accent, 10);
        for (var i = 0; i < 4; i++) Bar(6, 26 + i * 11, 22, i == kind ? accent : soft);
        Bar(42, 8, 48, strong, 8);
        if (kind == 0) for (var i = 0; i < 3; i++) { Sheet(42, 24 + i * 24, 110, 19); Bar(49, 28 + i * 24, 52, strong); Bar(49, 36 + i * 24, 34, soft); Bar(128, 31 + i * 24, 17, accent); }
        else if (kind == 1) { Sheet(42, 24, 52, 30); Sheet(100, 24, 52, 30); Sheet(42, 60, 110, 34); Bar(49, 31, 22, soft); Bar(107, 31, 22, soft); Bar(49, 41, 34, strong, 8); Bar(107, 41, 28, accent, 8); for (var i = 0; i < 7; i++) { var h = new[] { 12, 20, 9, 24, 16, 21, 14 }[i]; Bar(50 + i * 14, 90 - h, 8, accent, h); } }
        else { Sheet(42, 24, 110, 70); Bar(50, 32, 18, accent, 18); Bar(76, 35, 44, strong); Bar(76, 43, 30, soft); for (var i = 0; i < 3; i++) { Bar(50, 62 + i * 11, 56, soft); Bar(128, 62 + i * 11, 15, i == 1 ? soft : accent, 7); } }
        return svg.Append("</svg>").ToString();
    }

    private static (string Text, bool Bold)[] Lines(string name) => name switch
    {
        "receipt-1" =>
        [
            ("MARKT SONNENHOF", true), ("Beispielstrasse 1, 00000 Musterstadt", false), ("", false),
            ("Brot                 2,49", false), ("Milch 1 l             1,19", false), ("Aepfel 1,2 kg         3,58", false), ("Kaese                 4,20", false),
            ("Tomaten              2,79", false), ("Nudeln               1,39", false), ("Reis                  2,29", false), ("Joghurt              0,89", false),
            ("Butter               2,19", false), ("Eier 10 Stk           2,99", false), ("Kaffee                6,49", false), ("Tee                   2,59", false),
            ("Zucker               1,09", false), ("Mehl                 0,99", false), ("Oel                   3,49", false), ("Salz                  0,69", false),
            ("Zwischensumme       43,34", false), ("", false), ("SUMME EUR           43,34", true),
        ],
        "receipt-2" =>
        [
            ("Karte               43,34", false), ("", false), ("MwSt 7%   2,85  netto 40,49", false), ("", false),
            ("Vielen Dank fuer Ihren Einkauf!", false), ("Dies ist ein erfundener Beleg.", false), ("", false), ("Bon 0001 / Kasse 2", false), ("01.01.2026  10:15", false),
        ],
        "doc-1" =>
        [
            ("Rechnung Nr. 0001", true), ("Moebelhaus Eiche (erfunden)", false), ("", false), ("Pos  Artikel               Betrag", false), ("1    Regal Eiche           120,00", false),
            ("2    Tisch rund            240,00", false), ("3    Lieferung              25,00", false), ("", false), ("Summe                      385,00", true), ("Zahlbar innerhalb von 14 Tagen.", false),
        ],
        "doc-2" => [("Lieferschein", true), ("Beispielkunde, Musterweg 2", false), ("", false), ("1 Regal Eiche", false), ("1 Tisch rund", false), ("", false), ("Ware erhalten:  ______________", false)],
        _ => [("Allgemeine Bedingungen", true), ("1. Dies ist ein erfundener Text.", false), ("2. Er steht nur im Katalog.", false), ("3. Nichts darin ist echt.", false)],
    };
}
