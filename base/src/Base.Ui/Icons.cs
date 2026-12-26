using System.Globalization;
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

    /// <summary>The address of the sprite of the small drawing (<c>icons-16.svg</c>, for an icon of 18 px or less, decision 925).</summary>
    public string Small { get; } = address?.Invoke("icons-16.svg") ?? file[..(file.LastIndexOf('/') + 1)] + "icons-16.svg";

    /// <summary>The address of another file of the base (<c>flags/de.svg</c>). Every file is served under the hash of its own bytes, so the app's <see cref="Assets.Url"/> gives it; without one (a test) it is the icon file's folder.</summary>
    internal string Asset(string path) => address?.Invoke(path) ?? file[..(file.LastIndexOf('/') + 1)] + path;

    /// <summary>The filled pack of 0.x. The set "Relief" has one motif per name (decision 925), so it changes the class <c>filled</c> only, and the <c>-filled</c> symbol of an app's own icon.</summary>
    public bool Filled => filled;

    /// <summary>The same addresses in the named pack.</summary>
    internal IconSet As(bool pack) => new(file, pack, address);
}

/// <summary>
/// The icon files of the server pages: the sprite <c>icons.svg</c> and its drawing for 18 px and less, <c>icons-16.svg</c> (the set "Relief", decision 925), one <c>symbol</c> per name, served under the build id; <c>name-filled</c> means the same motif. This class only knows which names it holds, so a name that is not there stops the start and not the page. The app's symbols are registered per process (one app per process; tests use unique names).
/// </summary>
public static partial class IconSprite
{
    public const string Resource = "assets/icons.svg", SmallResource = "assets/icons-16.svg";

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
    private static Dictionary<string, string> _appFilled = new(StringComparer.Ordinal);      // plain name -> the app's own "name-filled"
    private static HashSet<string>? _all;

    // The names the base got with "Relief" (decision 925). An app that had its own symbol of such a name keeps it: it takes the place of the base's in both files. Every other base name is refused.
    private static readonly HashSet<string> Yielding = new(StringComparer.Ordinal)
    {
        Ic.ArrowLeft, Ic.ArrowRight, Ic.Ban, Ic.Barcode, Ic.Bed, Ic.Branch, Ic.Bulb, Ic.Calculator, Ic.Camera, Ic.Cards, Ic.Cast, Ic.Chat, Ic.ChefHat, Ic.Code, Ic.Container, Ic.Contrast, Ic.Crop, Ic.Cursor, Ic.Eraser,
        Ic.FastForward, Ic.FilePlus, Ic.Film, Ic.Flag, Ic.FolderOpen, Ic.FolderPlus, Ic.Fullscreen, Ic.FullscreenExit, Ic.Gauge, Ic.Grip, Ic.HeartLine, Ic.History, Ic.Layers, Ic.Library, Ic.MailOpen, Ic.MapPin, Ic.Metronome, Ic.Mic, Ic.MicOff,
        Ic.MoreVertical, Ic.Network, Ic.Package, Ic.Palette, Ic.PaneRight, Ic.PaneBelow, Ic.PaneOff, Ic.Percent, Ic.Pin, Ic.Print, Ic.Qr, Ic.Redo, Ic.Repeat, Ic.Restart, Ic.Rewind, Ic.Rotate, Ic.Save, Ic.Scale, Ic.Scan, Ic.Server, Ic.Settings, Ic.Shuffle, Ic.SkipBack, Ic.SkipNext,
        Ic.Snowflake, Ic.Steps, Ic.Stop, Ic.Table, Ic.Target, Ic.Thermometer, Ic.Timer, Ic.TrendDown, Ic.TrendUp, Ic.Trophy, Ic.Tv, Ic.Undo, Ic.Update, Ic.UserPlus, Ic.Users, Ic.VolumeOff, Ic.WifiOff, Ic.Window,
    };

    private const string FilledSuffix = "-filled";

    /// <summary>
    /// The id of the symbol that draws this name (decision 925): <c>x-filled</c> is the motif <c>x</c> (the base has one drawing per name), except where an app has a symbol of its own of that name; in the filled pack the app's
    /// own <c>x-filled</c> is used for <c>x</c>. Allocates nothing for a plain name.
    /// </summary>
    internal static string IdOf(string name, bool filled)
    {
        var app = _app;
        if (name.EndsWith(FilledSuffix, StringComparison.Ordinal))
        {
            if (app.ContainsKey(name)) return name;
            var plain = name[..^FilledSuffix.Length];
            return Ids.Value.Contains(plain) ? plain : name;
        }
        return filled && _appFilled.TryGetValue(name, out var own) ? own : name;
    }

    private static string? PartsOf(string id) => _app.TryGetValue(id, out var p) || Parts.Value.TryGetValue(id, out p) ? p : null;

    /// <summary>
    /// The parts of an icon as a drawing of its own needs them (the icon of an installed app is drawn from them, as SVG and as PNG, and the mark of the door): flat <c>path</c>, <c>circle</c>, <c>ellipse</c> and <c>rect</c> elements.
    /// A filled area is marked <c>class="d"</c>, a line of the base has its <c>stroke-width</c>, a second tone its <c>opacity</c>; the lower edge of the set is left out. Null when there is no such icon.
    /// </summary>
    public static string? Glyph(string name)
    {
        var id = IdOf(name, false);
        if (PartsOf(id) is not { } parts) return null;
        if (_app.ContainsKey(id)) return Tag().Replace(parts.Replace(" fill=\"var(--icon-area,none)\"", ""), MarkDot);
        var doc = new XmlDocument { XmlResolver = null };
        doc.LoadXml("<g>" + parts + "</g>");
        var sb = new StringBuilder();
        Flat(doc.DocumentElement!, 1, sb);
        return sb.ToString();
    }

    private static void Flat(XmlElement e, double opacity, StringBuilder sb)
    {
        if (e.GetAttribute("fill").StartsWith(Edge, StringComparison.Ordinal) || e.GetAttribute("stroke").StartsWith(Edge, StringComparison.Ordinal)) return;
        if (e.GetAttribute("opacity") is { Length: > 0 } o) opacity *= double.Parse(o, CultureInfo.InvariantCulture);
        if (e.LocalName == "path")
        {
            sb.Append("<path d=\"").Append(e.GetAttribute("d")).Append('"');
            if (e.GetAttribute("fill") == "currentColor") sb.Append(" class=\"d\"");
            else if (e.GetAttribute("stroke-width") is { Length: > 0 } w) sb.Append(" stroke-width=\"").Append(w).Append('"');
            if (opacity < 1) sb.Append(" opacity=\"").Append(opacity.ToString("0.##", CultureInfo.InvariantCulture)).Append('"');
            sb.Append("/>");
        }
        foreach (XmlNode c in e.ChildNodes) if (c is XmlElement child) Flat(child, opacity, sb);
    }

    private const string Edge = "var(--icon-edge";

    // A dot is a tag with fill="currentColor" and stroke="none" in any order: both go, one class="d" takes the place of the first.
    private static string MarkDot(Match tag)
    {
        var text = tag.Value;
        if (!text.Contains(" fill=\"currentColor\"", StringComparison.Ordinal) || !text.Contains(" stroke=\"none\"", StringComparison.Ordinal)) return text;
        var first = true;
        return DotAttr().Replace(text, _ => first && !(first = false) ? " class=\"d\"" : "");
    }

    /// <summary>Whether there is an icon of this name (also written <c>name-filled</c>), the base's or one the app added.</summary>
    public static bool Has(string name) => Names.Contains(IdOf(name, false));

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
    /// The sprite of the base (either of the two files) with the symbols of an app added (<c>icons.app.svg</c>, KIT-01: one icon file). An app's symbol of a name the base got with "Relief" takes the place of the base's (decision 925). Refuses (InvalidOperationException naming the symbol): any other name of the base's sprite;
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
        kitIds.ExceptWith(Yielding);
        var taken = AnyId().Matches(kitText).Select(m => m.Groups["id"].Value).ToHashSet(StringComparer.Ordinal);
        taken.ExceptWith(Yielding);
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
            _appFilled = next.Keys.Where(k => k.EndsWith(FilledSuffix, StringComparison.Ordinal)).ToDictionary(k => k[..^FilledSuffix.Length], StringComparer.Ordinal);
            _all = null;
        }

        foreach (var id in made.Keys)
            if (Yielding.Contains(id)) kitText = Regex.Replace(kitText, $"<symbol id=\"{id}\" [^\n]*\n", "");
        closing = kitText.LastIndexOf("</svg>", StringComparison.Ordinal);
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
        Bot = "bot", Coin = "coin", Calendar = "calendar", Book = "book", Cpu = "cpu", Memory = "memory", Plug = "plug", Disk = "disk", Grid = "grid", Bell = "bell", External = "external", Star = "star", Folder = "folder", Minus = "minus", EyeOff = "eye-off", Pause = "pause", Scissors = "scissors", Sort = "sort", Sidebar = "sidebar",
        Image = "image", Video = "video", Music = "music", Archive = "archive", Share = "share", Spark = "spark", Link = "link", Reply = "reply", ReplyAll = "reply-all", Forward = "forward", Send = "send", Paperclip = "paperclip", Draft = "draft",
        Bang = "bang", CheckAll = "check-all", Keyboard = "keyboard", Terminal = "terminal", Volume = "volume", Clipboard = "clipboard", ZoomIn = "zoom-in", ZoomOut = "zoom-out", Gamepad = "gamepad", Headphones = "headphones", Manga = "manga", Novel = "novel", ArrowUp = "arrow-up", ArrowDown = "arrow-down", Filter = "filter", Menu = "menu", Subtitles = "subtitles", Up = "up", Download = "download";

    // the motifs that came with the set "Relief" (decision 925)
    public const string ArrowLeft = "arrow-left", ArrowRight = "arrow-right", Ban = "ban", Barcode = "barcode", Bed = "bed", Branch = "branch", Bulb = "bulb", Calculator = "calculator", Camera = "camera", Cards =
        "cards", Cast = "cast", Chat = "chat", ChefHat = "chef-hat", Code = "code", Container = "container", Contrast = "contrast", Crop = "crop", Cursor = "cursor", Eraser = "eraser", FastForward =
        "fast-forward", FilePlus = "file-plus", Film = "film", Flag = "flag", FolderOpen = "folder-open", FolderPlus = "folder-plus", Fullscreen = "fullscreen", FullscreenExit = "fullscreen-exit",
        Gauge = "gauge", Grip = "grip", History = "history", Layers = "layers", Library = "library", MailOpen = "mail-open", MapPin = "map-pin", Metronome = "metronome", Mic = "mic", MicOff =
        "mic-off", MoreVertical = "more-vertical", Network = "network", Package = "package", Palette = "palette", Percent = "percent", Pin = "pin", Print = "print", Qr = "qr", Redo = "redo", Repeat
        = "repeat", Rewind = "rewind", Rotate = "rotate", Save = "save", Scale = "scale", Scan = "scan", Server = "server", Settings = "settings", Shuffle = "shuffle", SkipBack = "skip-back",
        SkipNext = "skip-next", Snowflake = "snowflake", Steps = "steps", Stop = "stop", Table = "table", Target = "target", Thermometer = "thermometer", Timer = "timer", TrendDown = "trend-down",
        TrendUp = "trend-up", Trophy = "trophy", Tv = "tv", Undo = "undo", Update = "update", UserPlus = "user-plus", Users = "users", VolumeOff = "volume-off", WifiOff = "wifi-off", Window =
        "window", Expand = "expand", Collapse = "collapse", Bug = "bug", Heart = "heart", HeartLine = "heart-line", StarLine = "star-line", BookmarkLine = "bookmark-line",
        Wifi = "wifi", PinOff = "pin-off", Restore = "restore", Square = "square", Restart = "restart", PaneRight = "pane-right", PaneBelow = "pane-below", PaneOff = "pane-off";

    // two arrows against each other: change the width of a card (decision 1064)
    public const string Arrows = "arrows";
}

/// <summary>
/// An icon of the family, from the sprite: <c>&lt;svg class="icon"&gt;&lt;use href="/a/id/icons.svg#name"&gt;</c>, with the classes 0.x gave it (<c>icon</c>, <c>filled</c> in the filled pack, and
/// <paramref name="cls"/>: <c>l</c> larger, <c>duo</c> areas tinted in the outline pack). It is decoration: a screen reader skips it, so a button that holds only an icon carries a label.
/// </summary>
public sealed class Icon(string name, string? cls = null) : IComponent
{
    /// <summary>Draws the icon in this pack whatever the app uses (the catalogue shows both side by side); null follows the app's pack, as every icon does.</summary>
    public bool? Filled { get; init; }

    /// <summary>The icon is drawn at 18 px or less: take the small drawing (<c>icons-16.svg</c>, decision 925).</summary>
    public bool Small { get; init; }

    public void Write(ref Html h)
    {
        if (Filled is { } filled) Write(ref h, name, cls, filled);
        else if (Small) WriteSmall(ref h, name, cls);
        else Write(ref h, name, cls);
    }

    /// <summary>The same icon in the named pack, whatever the app's pack is. Only the catalogue needs it.</summary>
    public static void Write(ref Html h, string name, string? cls, bool filled)
    {
        h.Open(Tag.Svg); h.Class("icon"u8); if (filled) h.Class("filled"u8); if (cls is not null) h.Class(cls);
        h.Set(Attr.AriaHidden, "true");
        h.Open(Tag.Use); h.IconHref(h.Icons.As(filled), name); h.Close(Tag.Use);
        h.Close(Tag.Svg);
    }

    /// <summary>The same icon written straight into the writer, for a component that writes its own markup (no object per icon in a row of a list).</summary>
    public static void Write(ref Html h, string name, string? cls = null)
    {
        h.Open(Tag.Svg); h.Class("icon"u8); if (h.Icons.Filled) h.Class("filled"u8); if (cls is not null) h.Class(cls);
        h.Set(Attr.AriaHidden, "true");
        h.Open(Tag.Use); h.IconHref(h.Icons, name); h.Close(Tag.Use);
        h.Close(Tag.Svg);
    }

    /// <summary>An icon that is drawn at 18 px or less, from the small drawing of the set (decision 925).</summary>
    public static void WriteSmall(ref Html h, string name, string? cls = null)
    {
        h.Open(Tag.Svg); h.Class("icon"u8); if (h.Icons.Filled) h.Class("filled"u8); if (cls is not null) h.Class(cls);
        h.Set(Attr.AriaHidden, "true");
        h.Open(Tag.Use); h.IconHref(h.Icons, name, small: true); h.Close(Tag.Use);
        h.Close(Tag.Svg);
    }
}
