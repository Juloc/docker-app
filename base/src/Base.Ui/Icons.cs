using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace Base.Ui;

/// <summary>
/// Where the icon file lies and which pack the app uses (KIT-01). The app names its pack once, as <c>&lt;html data-icons&gt;</c> did in 0.x; every icon of every page is then drawn from
/// that pack and the two are never mixed on a page.
/// </summary>
public sealed class IconSet(string file, bool filled, Func<string, string>? address = null)
{
    /// <summary>For a part written without an app around it (a test): the plain pack, from a made-up address.</summary>
    public static readonly IconSet Default = new("/a/test/icons.svg", false);

    /// <summary>The address of the sprite under the build id.</summary>
    public string File => file;

    /// <summary>The address of another file of the base (<c>flags/de.svg</c>). Every file is served under the hash of its own bytes, so the app's <see cref="Assets.Url"/> gives it; without one (a test) it is the icon file's folder.</summary>
    internal string Asset(string path) => address?.Invoke(path) ?? file[..(file.LastIndexOf('/') + 1)] + path;

    /// <summary>The filled pack: the areas of an icon are filled; else the lines only (the default pack).</summary>
    public bool Filled => filled;
}

/// <summary>
/// The icon file of the server pages: one sprite with a <c>symbol</c> per icon and pack (<c>name</c> and <c>name-filled</c>), made once from the 0.x icon file (<c>icons.js</c>, in the history of the repository; the sprite is the source now) and served under the build id. This class only knows which names it holds, so a name that is not there stops the start and not the page. The app's symbols are registered per process (one app per process; tests use unique names).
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

    // The symbols the apps added (Merge), by id; guarded by AppLock and replaced as a whole, so a reader never sees a half-done change.
    private static readonly object AppLock = new();
    private static Dictionary<string, string> _app = new(StringComparer.Ordinal);
    private static HashSet<string>? _all;

    private static string? PartsOf(string id) => Parts.Value.TryGetValue(id, out var p) ? p : _app.TryGetValue(id, out p) ? p : null;

    /// <summary>
    /// The parts of an icon of the plain pack as a drawing of its own needs them (the icon of an installed app is drawn from them, as SVG and as PNG): an area has no fill of the page's variable
    /// (<c>--icon-area</c>, which a sprite lets the page set) and a dot is marked <c>class="d"</c>. Null when the sprite has no such icon.
    /// </summary>
    public static string? Glyph(string name) =>
        PartsOf(name) is { } parts ? Tag().Replace(parts.Replace(" fill=\"var(--icon-area,none)\"", ""), MarkDot) : null;

    // A dot is a tag with fill="currentColor" and stroke="none" in any order: both go, one class="d" takes the place of the first.
    private static string MarkDot(Match tag)
    {
        var text = tag.Value;
        if (!text.Contains(" fill=\"currentColor\"", StringComparison.Ordinal) || !text.Contains(" stroke=\"none\"", StringComparison.Ordinal)) return text;
        var first = true;
        return DotAttr().Replace(text, _ => first && !(first = false) ? " class=\"d\"" : "");
    }

    /// <summary>Whether the sprite has an icon of this name in the plain pack (every icon is also there as <c>-filled</c>), the base's or one the app added.</summary>
    public static bool Has(string name) => Names.Contains(name) && Names.Contains(name + "-filled");

    /// <summary>Every id of the sprite, the app's symbols included.</summary>
    public static IReadOnlyCollection<string> Names
    {
        get
        {
            if (_all is { } all) return all;
            lock (AppLock) return _all ??= Ids.Value.Concat(_app.Keys).ToHashSet(StringComparer.Ordinal);
        }
    }

    /// <summary>The name of an icon of the app (a place of the menu); a mistake stops the start.</summary>
    public static string Require(string name) => Has(name) ? name : throw new ArgumentException($"There is no icon '{name}' in the icon file of the base or of the app.", nameof(name));

    // ---- the app's own symbols (decision 677) ----------------------------------------------------------------------------------------------------
    // The sprite is served as same-origin SVG, so what an app adds is checked strictly (SEC-02): the app's text is parsed (no DTD, so no entity), and the merged
    // symbols are written again from the parsed tree, element by element, so nothing that was not checked can pass. Any mistake is an InvalidOperationException
    // that names the symbol, and the start stops.

    private static readonly HashSet<string> Elements = new(StringComparer.Ordinal) { "path", "circle", "ellipse", "rect", "line", "polyline", "polygon", "g", "defs", "clipPath", "mask" };
    private static readonly HashSet<string> Geometry = new(StringComparer.Ordinal) { "d", "cx", "cy", "r", "rx", "ry", "x", "y", "x1", "y1", "x2", "y2", "width", "height", "points" };
    private static readonly HashSet<string> Paints = new(StringComparer.Ordinal) { "none", "currentColor", "white", "black", "var(--icon-area,none)" };

    [GeneratedRegex(@"^[a-z0-9-]{1,40}$")] private static partial Regex GoodName();
    [GeneratedRegex(@"^[a-z][a-z0-9-]{0,40}$")] private static partial Regex GoodId();
    [GeneratedRegex(@"^[0-9A-Za-z .,+\-]{0,4000}$")] private static partial Regex GoodGeometry();
    [GeneratedRegex(@"^[a-z0-9 -]{0,40}$")] private static partial Regex GoodClass();
    [GeneratedRegex(@"^url\(#(?<id>[a-z][a-z0-9-]{0,40})\)$")] private static partial Regex UrlOfId();
    [GeneratedRegex(@"\bid=""(?<id>[^""]+)""")] private static partial Regex AnyId();
    [GeneratedRegex(@"<[A-Za-z][^<>]*>")] private static partial Regex Tag();
    [GeneratedRegex(@" (?:fill=""currentColor""|stroke=""none"")")] private static partial Regex DotAttr();

    /// <summary>
    /// The sprite of the base with the symbols of an app added (<c>icons.app.svg</c>, KIT-01: one icon file). Refuses (InvalidOperationException naming the symbol): a name of the base's sprite;
    /// a name that is not <c>[a-z0-9-]{1,40}</c>; a symbol without its <c>-filled</c> twin; another viewBox than <c>0 0 24 24</c>; an element or attribute that is not on the short list; a
    /// paint, <c>mask</c> or <c>clip-path</c> value that is not on it; an <c>id</c> outside <c>defs</c> or one that is not unique in the merged file; <c>script</c>, <c>style</c>, <c>href</c>,
    /// an entity, a CDATA section or another <c>url(</c>. A name registered before with the same drawing is fine; another drawing for a known name is refused.
    /// </summary>
    public static byte[] Merge(byte[] kit, byte[] app)
    {
        var kitText = Encoding.UTF8.GetString(kit).TrimStart('\uFEFF');
        var appText = Encoding.UTF8.GetString(app).TrimStart('\uFEFF');   // a byte order mark is not content
        var closing = kitText.LastIndexOf("</svg>", StringComparison.Ordinal);
        if (closing < 0) throw new InvalidOperationException("The icon file of the base has no closing svg.");

        var kitIds = Symbol().Matches(kitText).Select(m => m.Groups["id"].Value).ToHashSet(StringComparer.Ordinal);
        var taken = AnyId().Matches(kitText).Select(m => m.Groups["id"].Value).ToHashSet(StringComparer.Ordinal);
        var made = new Dictionary<string, string>(StringComparer.Ordinal);

        XmlDocument doc = new() { XmlResolver = null };
        try
        {
            using var reader = XmlReader.Create(new StringReader(appText), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreComments = true, XmlResolver = null });
            doc.Load(reader);
        }
        catch (XmlException e) { throw new InvalidOperationException($"The app's icon file is not well formed: {e.Message}"); }

        const string Ns = "http://www.w3.org/2000/svg";
        var root = doc.DocumentElement!;
        if (root.LocalName != "svg" || root.NamespaceURI != Ns || root.Attributes.Cast<XmlAttribute>().Any(a => a.Name != "xmlns"))
            throw new InvalidOperationException("The app's icon file must be <svg xmlns=\"http://www.w3.org/2000/svg\"> and nothing else on the root.");
        foreach (XmlNode n in root.ChildNodes)   // a defs id may never equal a symbol's id either (duplicate ids blank an icon)
            if (n is XmlElement { LocalName: "symbol" } sy) taken.Add(sy.GetAttribute("id"));
        foreach (XmlNode node in root.ChildNodes)
        {
            if (node is XmlWhitespace or XmlSignificantWhitespace) continue;
            if (node is not XmlElement { LocalName: "symbol" } symbol || symbol.NamespaceURI != Ns) throw new InvalidOperationException("The app's icon file may hold symbol elements only.");
            var id = symbol.GetAttribute("id");
            if (made.ContainsKey(id)) throw new InvalidOperationException($"The symbol '{id}' is there twice.");
            made[id] = Check(symbol, id, kitIds, taken);
        }

        // every name has its twin, and a name of the base is never taken
        foreach (var id in made.Keys)
        {
            var plain = id.EndsWith("-filled", StringComparison.Ordinal) ? id[..^"-filled".Length] : id;
            if (!made.ContainsKey(plain) || !made.ContainsKey(plain + "-filled")) throw new InvalidOperationException($"The symbol '{id}' needs both packs: '{plain}' and '{plain}-filled'.");
        }

        lock (AppLock)
        {
            foreach (var (id, parts) in made)
                if (_app.TryGetValue(id, out var known) && known != parts) throw new InvalidOperationException($"The symbol '{id}' is already registered with another drawing.");
            var next = new Dictionary<string, string>(_app, StringComparer.Ordinal);
            foreach (var (id, parts) in made) next[id] = parts;
            _app = next;
            _all = null;
        }

        var sb = new StringBuilder(kitText[..closing]);
        if (sb.Length > 0 && sb[^1] != '\n') sb.Append('\n');
        foreach (var (id, parts) in made) sb.Append("<symbol id=\"").Append(id).Append("\" viewBox=\"0 0 24 24\">").Append(parts).Append("</symbol>\n");
        sb.Append(kitText.AsSpan(closing));
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    private static string Check(XmlElement symbol, string id, HashSet<string> kitIds, HashSet<string> taken)
    {
        var plain = id.EndsWith("-filled", StringComparison.Ordinal) ? id[..^"-filled".Length] : id;
        if (!GoodName().IsMatch(plain)) throw new InvalidOperationException($"The symbol '{id}' has a name that is not [a-z0-9-]{{1,40}}.");
        if (kitIds.Contains(id)) throw new InvalidOperationException($"The symbol '{id}' is a name of the base's icon file.");
        foreach (XmlAttribute a in symbol.Attributes)
            if (a.Name is not ("id" or "viewBox")) throw new InvalidOperationException($"The symbol '{id}' has the attribute '{a.Name}'.");
        if (symbol.GetAttribute("viewBox") != "0 0 24 24") throw new InvalidOperationException($"The symbol '{id}' has another viewBox than 0 0 24 24.");

        // the ids of its own defs, so a mask or clip-path may name them
        var own = new HashSet<string>(StringComparer.Ordinal);
        var sb = new StringBuilder();
        foreach (XmlNode child in symbol.ChildNodes) Write(child, id, inDefs: false, own, taken, sb, collect: true);
        sb.Clear();
        foreach (XmlNode child in symbol.ChildNodes) Write(child, id, inDefs: false, own, taken, sb, collect: false);
        return sb.ToString();
    }

    // Walks the tree twice: first to learn the ids of the defs, then to check and write every element.
    private static void Write(XmlNode node, string sym, bool inDefs, HashSet<string> own, HashSet<string> taken, StringBuilder sb, bool collect)
    {
        if (node is XmlWhitespace or XmlSignificantWhitespace) return;
        if (node is not XmlElement e) throw new InvalidOperationException($"The symbol '{sym}' holds something that is not an element (text, CDATA or a comment).");
        if (e.NamespaceURI != "http://www.w3.org/2000/svg" || !Elements.Contains(e.LocalName)) throw new InvalidOperationException($"The symbol '{sym}' has the element '{e.Name}', which is not allowed.");
        var here = inDefs || e.LocalName == "defs";
        if (!collect) sb.Append('<').Append(e.LocalName);
        foreach (XmlAttribute a in e.Attributes)
        {
            var (n, v) = (a.Name, a.Value);
            var ok = n switch
            {
                "id" => here && GoodId().IsMatch(v),
                "class" => GoodClass().IsMatch(v),
                "maskUnits" => e.LocalName == "mask" && v is "userSpaceOnUse" or "objectBoundingBox",
                "fill" or "stroke" => Paints.Contains(v),
                "mask" or "clip-path" => UrlOfId().Match(v) is { Success: true } m && own.Contains(m.Groups["id"].Value) || collect && UrlOfId().IsMatch(v),
                _ => Geometry.Contains(n) && GoodGeometry().IsMatch(v),
            };
            if (!ok) throw new InvalidOperationException($"The symbol '{sym}' has the attribute {n}=\"{v}\" on '{e.Name}', which is not allowed.");
            if (n == "id" && collect && (!own.Add(v) || !taken.Add(v))) throw new InvalidOperationException($"The symbol '{sym}' has the id '{v}', which is not unique in the icon file.");
            if (!collect) sb.Append(' ').Append(n).Append("=\"").Append(v).Append('"');
        }
        if (!collect) sb.Append(e.HasChildNodes ? ">" : "/>");
        foreach (XmlNode c in e.ChildNodes) Write(c, sym, here, own, taken, sb, collect);
        if (!collect && e.HasChildNodes) sb.Append("</").Append(e.LocalName).Append('>');
    }
}

/// <summary>The names of the icons the components of the base use. A test proves that every one of them is in the sprite.</summary>
public static class Ic
{
    public const string Alert = "alert", Check = "check", CheckCircle = "check-circle", Clock = "clock", Down = "down", Edit = "edit", Eye = "eye", Globe = "globe", Info = "info",
        Inbox = "inbox", Left = "left", List = "list", Lock = "lock", Logout = "logout", Monitor = "monitor", Moon = "moon", More = "more", Plus = "plus", Refresh = "refresh",
        Right = "right", Search = "search", Sliders = "sliders", Sun = "sun", Trash = "trash", User = "user", X = "x", XCircle = "x-circle", Bookmark = "bookmark", Shield = "shield", ShieldUser = "shield-user", Help = "help", Phone = "phone", Laptop = "laptop", Key = "key", Copy = "copy", Bolt = "bolt", Activity = "activity",
        Bot = "bot", Coin = "coin", Calendar = "calendar", Book = "book", Cpu = "cpu", Memory = "memory", Disk = "disk", Grid = "grid", Bell = "bell", External = "external", Star = "star", Folder = "folder", Minus = "minus", EyeOff = "eye-off", Pause = "pause", Scissors = "scissors", Sort = "sort", Sidebar = "sidebar",
        Image = "image", Video = "video", Music = "music", Archive = "archive", Share = "share", Spark = "spark", Link = "link", Reply = "reply", ReplyAll = "reply-all", Forward = "forward", Send = "send", Paperclip = "paperclip", Draft = "draft",
        Bang = "bang", CheckAll = "check-all", Keyboard = "keyboard", Terminal = "terminal", Volume = "volume", Clipboard = "clipboard", ZoomIn = "zoom-in", ZoomOut = "zoom-out", Wifi = "wifi", Subtitles = "subtitles", Pin = "pin", PinOff = "pin-off", Restore = "restore", Square = "square", Gamepad = "gamepad", Headphones = "headphones", Manga = "manga", Novel = "novel", ArrowUp = "arrow-up", ArrowDown = "arrow-down", Filter = "filter", Menu = "menu", Up = "up", Download = "download", Bug = "bug", TrendUp = "trend-up", SkipNext = "skip-next";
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
