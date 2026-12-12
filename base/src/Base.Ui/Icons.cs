using System.Reflection;
using System.Text.RegularExpressions;

namespace Base.Ui;

/// <summary>
/// Where the icon file lies and which pack the app uses (KIT-01). The app names its pack once, as <c>&lt;html data-icons&gt;</c> did in 0.x; every icon of every page is then drawn from
/// that pack and the two are never mixed on a page.
/// </summary>
public sealed class IconSet(string file, bool filled)
{
    /// <summary>For a part written without an app around it (a test): the plain pack, from a made-up address.</summary>
    public static readonly IconSet Default = new("/a/test/icons.svg", false);

    /// <summary>The address of the sprite under the build id.</summary>
    public string File => file;

    /// <summary>The filled pack: the areas of an icon are filled; else the lines only (the default pack).</summary>
    public bool Filled => filled;
}

/// <summary>
/// The icon file of the server pages: one sprite with a <c>symbol</c> per icon and pack (<c>name</c> and <c>name-filled</c>), made once from the 0.x icon file (<c>icons.js</c>, in the history of the repository; the sprite is the source now) and served under the build id. This class only knows which names it holds, so a name that is not there stops the start and not the page.
/// </summary>
public static partial class IconSprite
{
    public const string Resource = "assets/icons.svg";

    [GeneratedRegex("<symbol id=\"(?<id>[a-z0-9-]+)\"")]
    private static partial Regex Symbol();

    private static readonly Lazy<HashSet<string>> Ids = new(() =>
    {
        using var stream = typeof(IconSprite).Assembly.GetManifestResourceStream(Resource) ?? throw new InvalidOperationException("The icon file is not in the assembly.");
        using var reader = new StreamReader(stream);
        return Symbol().Matches(reader.ReadToEnd()).Select(m => m.Groups["id"].Value).ToHashSet(StringComparer.Ordinal);
    });

    [GeneratedRegex("<symbol id=\"(?<id>[a-z0-9-]+)\" viewBox=\"0 0 24 24\">(?<parts>.*?)</symbol>")]
    private static partial Regex Whole();

    private static readonly Lazy<Dictionary<string, string>> Parts = new(() =>
    {
        using var stream = typeof(IconSprite).Assembly.GetManifestResourceStream(Resource) ?? throw new InvalidOperationException("The icon file is not in the assembly.");
        using var reader = new StreamReader(stream);
        return Whole().Matches(reader.ReadToEnd()).ToDictionary(m => m.Groups["id"].Value, m => m.Groups["parts"].Value, StringComparer.Ordinal);
    });

    /// <summary>
    /// The parts of an icon of the plain pack as a drawing of its own needs them (the icon of an installed app is drawn from them, as SVG and as PNG): an area has no fill of the page's variable
    /// (<c>--icon-area</c>, which a sprite lets the page set) and a dot is marked <c>class="d"</c>. Null when the sprite has no such icon.
    /// </summary>
    public static string? Glyph(string name) =>
        Parts.Value.TryGetValue(name, out var parts) ? parts.Replace(" fill=\"var(--icon-area,none)\"", "").Replace(" fill=\"currentColor\" stroke=\"none\"", " class=\"d\"") : null;

    /// <summary>Whether the sprite has an icon of this name in the plain pack (every icon is also there as <c>-filled</c>).</summary>
    public static bool Has(string name) => Ids.Value.Contains(name) && Ids.Value.Contains(name + "-filled");

    public static IReadOnlyCollection<string> Names => Ids.Value;

    /// <summary>The name of an icon of the app (a place of the menu); a mistake stops the start.</summary>
    public static string Require(string name) => Has(name) ? name : throw new ArgumentException($"There is no icon '{name}' in the icon file of the base.", nameof(name));
}

/// <summary>The names of the icons the components of the base use. A test proves that every one of them is in the sprite.</summary>
public static class Ic
{
    public const string Alert = "alert", Check = "check", CheckCircle = "check-circle", Clock = "clock", Down = "down", Edit = "edit", Eye = "eye", Globe = "globe", Info = "info",
        Inbox = "inbox", Left = "left", List = "list", Lock = "lock", Logout = "logout", Monitor = "monitor", Moon = "moon", More = "more", Plus = "plus", Refresh = "refresh",
        Right = "right", Search = "search", Sliders = "sliders", Sun = "sun", Trash = "trash", User = "user", X = "x", XCircle = "x-circle", Bookmark = "bookmark", Shield = "shield", Help = "help", Phone = "phone", Laptop = "laptop", Key = "key", Copy = "copy", Bolt = "bolt", Activity = "activity",
        Bot = "bot", Coin = "coin", Calendar = "calendar", Book = "book", Cpu = "cpu", Memory = "memory", Disk = "disk", Grid = "grid", Bell = "bell", External = "external", Star = "star", Folder = "folder", Minus = "minus", EyeOff = "eye-off", Pause = "pause", Scissors = "scissors", Sort = "sort", Sidebar = "sidebar",
        Image = "image", Video = "video", Music = "music", Archive = "archive", Share = "share", Link = "link";
}

/// <summary>
/// An icon of the family, from the sprite: <c>&lt;svg class="icon"&gt;&lt;use href="/a/id/icons.svg#name"&gt;</c>, with the classes 0.x gave it (<c>icon</c>, <c>filled</c> in the filled pack, and
/// <paramref name="cls"/>: <c>l</c> larger, <c>duo</c> areas tinted in the outline pack). It is decoration: a screen reader skips it, so a button that holds only an icon carries a label.
/// </summary>
public sealed class Icon(string name, string? cls = null) : IComponent
{
    /// <summary>Draws the icon in this pack whatever the app uses (the catalogue shows both side by side); null follows the app's pack, as every icon does.</summary>
    public bool? Filled { get; init; }

    public void Write(ref Html h)
    {
        if (Filled is { } filled) Write(ref h, name, cls, filled);
        else Write(ref h, name, cls);
    }

    /// <summary>The same icon in the named pack, whatever the app's pack is. Only the catalogue needs it.</summary>
    public static void Write(ref Html h, string name, string? cls, bool filled)
    {
        h.Open(Tag.Svg); h.Class("icon"u8); if (filled) h.Class("filled"u8); if (cls is not null) h.Class(cls);
        h.Set(Attr.AriaHidden, "true"); h.Set(Attr.Focusable, "false");
        h.Open(Tag.Use); h.IconHref(new IconSet(h.Icons.File, filled), name); h.Close(Tag.Use);
        h.Close(Tag.Svg);
    }

    /// <summary>The same icon written straight into the writer, for a component that writes its own markup (no object per icon in a row of a list).</summary>
    public static void Write(ref Html h, string name, string? cls = null)
    {
        h.Open(Tag.Svg); h.Class("icon"u8); if (h.Icons.Filled) h.Class("filled"u8); if (cls is not null) h.Class(cls);
        h.Set(Attr.AriaHidden, "true"); h.Set(Attr.Focusable, "false");
        h.Open(Tag.Use); h.IconHref(h.Icons, name); h.Close(Tag.Use);
        h.Close(Tag.Svg);
    }
}
