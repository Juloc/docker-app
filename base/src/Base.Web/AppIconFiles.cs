using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.FileProviders;

namespace Base.Web;

/// <summary>
/// Every icon file of the app, made once: the family's picture of the app when its build carries one (<see cref="AppIcons"/>), else drawn from its symbol and colour in the same look (<see cref="Pwa.Svg"/>). An app says nothing
/// for it (decision 1173). The manifest and the head of every page name the files with the mark of their own bytes, so a browser that keeps an icon by its address sees a new one (decision 1092).
/// </summary>
internal sealed class AppIconFiles
{
    private readonly IFileProvider _own;
    private readonly string _light, _dark;
    private readonly ConcurrentDictionary<string, string> _stamped = new(StringComparer.Ordinal);

    public AppIconFiles(BaseAppOptions options, IFileProvider own)
    {
        _own = own;
        (_light, _dark) = (Pwa.Hex(Pwa.PageColour(options, dark: false)), Pwa.Hex(Pwa.PageColour(options, dark: true)));
        var glyph = Pwa.Glyph(options.Icon);
        var ink = Pwa.InkOf(Pwa.Accent(options));
        Set = AppIcons.SetOf(options);
        (string, Lazy<byte[]>) Png(int size, Raster.Kind kind, string? other = null) => ("image/png", new(() => Raster.Png(size, other ?? glyph, ink, kind)));
        (string, Lazy<byte[]>) Svg(Raster.Kind kind) => ("image/svg+xml", new(() => Encoding.UTF8.GetBytes(Pwa.Svg(glyph, ink, kind))));
        var files = new Dictionary<string, (string Type, Lazy<byte[]> Bytes)>(StringComparer.Ordinal)
        {
            ["/icon.svg"] = Svg(Raster.Kind.Any), ["/icon-maskable.svg"] = Svg(Raster.Kind.Maskable), ["/favicon.svg"] = Svg(Raster.Kind.Mark),
            ["/icon-192.png"] = Png(192, Raster.Kind.Any), ["/icon-512.png"] = Png(512, Raster.Kind.Any), ["/icon-maskable-512.png"] = Png(512, Raster.Kind.Maskable), ["/apple-touch-icon.png"] = Png(180, Raster.Kind.Apple),
            // the small sign of a phone notification (the status bar): Android takes only its alpha, so white on nothing (decision 1089). A designed set whose drawing is not the app's glyph brings its own (badge.svg)
            ["/icon-badge-96.png"] = Png(96, Raster.Kind.Badge, Set is { } id ? AppIcons.Badge(id) : null),
            // a browser asks for the .ico by itself; it takes a PNG under that name, so there is no .ico writer
            ["/favicon-32.png"] = Png(32, Raster.Kind.Mark), ["/favicon.ico"] = Png(48, Raster.Kind.Mark),
        };
        if (Set is { } set) foreach (var (path, type) in AppIcons.Served) files[path] = (type, new(() => AppIcons.Read(set, path)));
        // an app that brings its own picture and no small one: the tab shows that picture, not a drawn one
        else if (own.GetFileInfo("/icon.svg").Exists) files["/favicon.svg"] = ("image/svg+xml", new(() => Own("/icon.svg")!));
        Files = files;
    }

    /// <summary>The family's picture of this app, or null: drawn.</summary>
    public string? Set { get; }

    public IReadOnlyDictionary<string, (string Type, Lazy<byte[]> Bytes)> Files { get; }

    /// <summary>The address with the mark of the picture a browser gets there: the app's own file of that name wins, as it does when it is asked for.</summary>
    public string Stamped(string path) => _stamped.GetOrAdd(path, p => p + "?v=" + Convert.ToHexStringLower(SHA256.HashData(Own(p) ?? Files[p].Bytes.Value))[..10]);

    /// <summary>The app's picture for its own pages (the head of the side menu, the sign-in): null for an app that has only a symbol.</summary>
    public string? Picture => Set is not null || _own.GetFileInfo("/icon.svg").Exists ? Stamped("/icon.svg") : null;

    /// <summary>What the head of every page says of the icons and of the bar over an installed app's window.</summary>
    public Base.Ui.HeadIcons Head() => new(Stamped("/favicon.svg"), Stamped("/favicon-32.png"), Stamped("/favicon.ico"), Stamped("/apple-touch-icon.png"), _light, _dark);

    private byte[]? Own(string path)
    {
        var file = _own.GetFileInfo(path);
        if (!file.Exists) return null;
        using var from = file.CreateReadStream();
        using var to = new MemoryStream();
        from.CopyTo(to);
        return to.ToArray();
    }
}
