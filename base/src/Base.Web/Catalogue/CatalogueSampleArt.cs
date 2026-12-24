using System.Globalization;
using System.Text;

namespace Base.Web.Catalogue;

/// <summary>
/// Made-up covers and banners for the catalogue's media examples: a sky, a sun and hills in the colours of a small palette, drawn as SVG and served from this server's own origin with the other samples
/// (<see cref="CatalogueSamplePages"/>). Nothing in them is real. <see cref="Small"/> are the smaller files of a cover (250 and 500 px wide), as an app offers them (<c>MediaCard.Sources</c>).
/// </summary>
internal static class CatalogueSampleArt
{
    // sky above, sky below, sun, far hills, near hills
    private static readonly string[][] Palettes =
    [
        ["#1b2a6b", "#e8638c", "#ffd9a0", "#5b3b8c", "#1d1440"], ["#0f4c5c", "#5fc3b8", "#fff3c4", "#1f7a6d", "#0b2f33"],
        ["#f7a440", "#f2545b", "#fff0d0", "#a4243b", "#42122b"], ["#26408b", "#8fb8ff", "#ffffff", "#3d5fb3", "#141f4a"],
        ["#2d6a4f", "#b7e4a0", "#fff7c2", "#40916c", "#12372a"], ["#5a189a", "#f28fd0", "#ffe5f1", "#7b2cbf", "#240046"],
        ["#8a5a2b", "#ffd166", "#fffbe6", "#b5651d", "#3b1f0c"], ["#111827", "#4b6cb7", "#dbe7ff", "#1f3a6e", "#070b14"],
    ];

    public const int Count = 8;

    public static readonly (string Name, int Width, int Height)[] All = [.. Enumerable.Range(1, Count).Select(i => ("poster-" + i, 1000, 1500)), .. Enumerable.Range(1, Count).Select(i => ("poster-" + i + "-250", 250, 375)), .. Enumerable.Range(1, Count).Select(i => ("poster-" + i + "-500", 500, 750)), .. Enumerable.Range(1, Count).Select(i => ("wide-" + i, 1600, 700))];

    public static string Poster(int i) => CatalogueSamplePages.Path("poster-" + (i % Count + 1));
    public static string Wide(int i) => CatalogueSamplePages.Path("wide-" + (i % Count + 1));
    public static Base.Ui.MediaSource[] Small(int i) => [new(250, CatalogueSamplePages.Path($"poster-{i % Count + 1}-250")), new(500, CatalogueSamplePages.Path($"poster-{i % Count + 1}-500"))];

    public static byte[] Draw(string name, int w, int h)
    {
        var i = int.Parse(name.Split('-')[1], CultureInfo.InvariantCulture) - 1;
        var c = Palettes[i];
        var svg = new StringBuilder();
        svg.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {w} {h}\" width=\"{w}\" height=\"{h}\"><defs><linearGradient id=\"s\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"{c[0]}\"/><stop offset=\"0.75\" stop-color=\"{c[1]}\"/></linearGradient></defs>");
        svg.Append(CultureInfo.InvariantCulture, $"<rect width=\"{w}\" height=\"{h}\" fill=\"url(#s)\"/><circle cx=\"{w * (45 + i * 11 % 40) / 100}\" cy=\"{h * (34 + i * 7 % 18) / 100}\" r=\"{h * (9 + i % 4 * 2) / 100}\" fill=\"{c[2]}\"/>");
        Hills(svg, w, h, h * 62 / 100, h * 9 / 100, i, c[3]);
        Hills(svg, w, h, h * 78 / 100, h * 7 / 100, i + 3, c[4]);
        return Encoding.UTF8.GetBytes(svg.Append("</svg>").ToString());
    }

    private static void Hills(StringBuilder svg, int w, int h, int y, int rise, int turn, string colour)
    {
        svg.Append(CultureInfo.InvariantCulture, $"<path d=\"M0 {h}V{y}");
        const int waves = 6;
        for (var k = 0; k < waves; k++)
            svg.Append(CultureInfo.InvariantCulture, $"Q{w * (2 * k + 1) / (2 * waves)} {y + (((k + turn) % 3) - 1) * 2 * rise} {w * (k + 1) / waves} {y + ((k * 2 + turn) % 3 - 1) * rise / 2}");
        svg.Append(CultureInfo.InvariantCulture, $"V{h}Z\" fill=\"{colour}\"/>");
    }
}
