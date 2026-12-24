using System.Reflection;
using System.Text;

namespace Base.Ui;

/// <summary>
/// <c>kit.css</c> is not a file of the repository (decision 862): it is put together at the start of the server from the files listed in <c>Styles/kit.parts</c> (paths relative to src/Base.Ui, in order,
/// <c>#</c> comments allowed), each after one comment line naming it, and the whole of it is the layer <c>legacy</c> (what is not yet a part with a file of its own). The tests read the same text through <see cref="Build"/>.
/// A CSS file of a component that kit.parts does not list is a part of its own: it is served as <c>c/&lt;name&gt;.css</c> and a page links it only when a component asks for it with <c>Use</c>.
/// </summary>
public static class KitCss
{
    public const string Header = "/* Put together at the start from Styles/kit.parts: edit the parts, never this text. */\n";

    public static List<string> ReadParts(string text) =>
        text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();

    /// <summary>The text of kit.css: every part in order, inside <c>@layer legacy { ... }</c>.</summary>
    public static string Build(List<string> parts, Func<string, string> read)
    {
        var sb = new StringBuilder(Header).Append("@layer legacy {\n");
        foreach (var part in parts)
        {
            sb.Append("/* ---- part: ").Append(part).Append(" ---- */\n");
            var text = read(part);
            sb.Append(text);
            if (!text.EndsWith('\n')) sb.Append('\n');
        }
        return sb.Append("}\n").ToString();
    }

    /// <summary>
    /// The shared parts that have their one definition in a file of their own, with the sublayer of <c>parts</c> each is served in. Every page links them (in this order, so the order of the sublayers is this one: the button is the base of the others),
    /// so a part written in markup without a component has its look too. A rule outside the part's folder may only place it (OnePartOneLookTests).
    /// </summary>
    public static readonly (string File, string Layer)[] CoreParts =
    [
        ("c/Button.css", "parts.button"),
        ("c/Switch.css", "parts.switch"),
        ("c/Badge.css", "parts.badge"),
        ("c/Field.css", "parts.field"),
        ("c/Tabs.css", "parts.segmented"),
        ("c/ActionPill.css", "parts.pill"),
        ("c/Chips.css", "parts.chip"),
    ];

    /// <summary>
    /// The part files that are the look of a whole view whose rules override the app's frame around them (decision 972): served in no layer and linked after the app's own stylesheet, where those rules stood before they were parts.
    /// Keep it short: a part that does not have to beat the app's own rules belongs in the layer parts.
    /// </summary>
    public static readonly string[] AfterApp = ["c/SessionBar.css", "c/SessionPhone.css", "c/SessionFiles.css", "c/SessionClipboard.css", "c/StartTiles.css"];

    /// <summary>A part file that is served as it is, in no layer of <c>parts</c>: it names its layers itself (<c>AppTouch.css</c>, decision 996).</summary>
    private static readonly string[] AsIs = ["c/AppTouch.css"];

    private const string Prefix = "kitsrc/";

    /// <summary>The embedded sources of the assemblies, by path relative to src/Base.Ui; empty when no assembly holds kit.parts.</summary>
    internal static Dictionary<string, byte[]> Sources(IEnumerable<Assembly> assemblies)
    {
        var found = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var assembly in assemblies)
            foreach (var resource in assembly.GetManifestResourceNames())
            {
                if (!resource.StartsWith(Prefix, StringComparison.Ordinal)) continue;
                using var stream = assembly.GetManifestResourceStream(resource)!;
                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                found[resource[Prefix.Length..].Replace('\\', '/')] = ms.ToArray();
            }
        return found;
    }

    /// <summary>The files this adds to the assets: <c>kit.css</c> made from the parts, and each unlisted component CSS file as <c>c/&lt;name&gt;.css</c>.</summary>
    internal static Dictionary<string, byte[]> Files(Dictionary<string, byte[]> sources)
    {
        var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (!sources.TryGetValue("Styles/kit.parts", out var list)) return result;
        var parts = ReadParts(Encoding.UTF8.GetString(list));
        result["kit.css"] = Encoding.UTF8.GetBytes(Build(parts, p => Encoding.UTF8.GetString(sources.TryGetValue(p, out var b) ? b : throw new InvalidOperationException($"kit.parts lists '{p}', which is not in the build."))));
        foreach (var (path, bytes) in sources)
            if (path.StartsWith("Components/", StringComparison.Ordinal) && path.EndsWith(".css", StringComparison.Ordinal) && !parts.Contains(path))
            {
                var name = "c/" + path[(path.LastIndexOf('/') + 1)..];
                // a part with a file of its own is the layer "parts": it wins over the legacy rules without a fight of specificity or order
                // the button is the base of the others: its own sublayer, the lowest of the layer parts, so a part that sizes or places a key of its own (the person's link in the head, the top bar's search) wins over it as it won over the legacy text
                var layer = CoreParts.FirstOrDefault(c => c.File == name).Layer ?? "parts";
                var wrapped = Encoding.UTF8.GetBytes("@layer " + layer + " {\n" + Encoding.UTF8.GetString(bytes) + (bytes.Length > 0 && bytes[^1] == (byte)'\n' ? "" : "\n") + "}\n");
                if (AfterApp.Contains(name) || AsIs.Contains(name)) wrapped = bytes;
                if (!result.TryAdd(name, wrapped)) throw new InvalidOperationException($"Two part files are named '{name}'; rename one.");
            }
        return result;
    }
}
