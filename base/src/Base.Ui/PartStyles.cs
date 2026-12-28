using System.Text;
using System.Text.RegularExpressions;

namespace Base.Ui;

/// <summary>
/// Which of the parts linked on use (decision 1083, the lines <c>path on name...</c> of kit.parts) a piece of markup needs. A name is a class (<c>.data-table</c>), the start of one (<c>.fbk-*</c>), an element of a part (<c>b-chart</c>)
/// or a data attribute (<c>[data-if]</c>).
/// It reads what the server wrote, so a page or a later part that writes a class of the part by hand, without the component, gets the file too. Every rule of such a file asks for one of its names (CssPartsTests),
/// so a page without them looks the same without the file. What a script builds is not in the markup: the classes a script gives its nodes (also an app's script, and the modules it imports) are read once at start, and a page or part that
/// uses the script gets their files.
/// </summary>
internal sealed class PartStyles
{
    private readonly Dictionary<string, List<int>> _names = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<int>>.AlternateLookup<ReadOnlySpan<char>> _lookup;
    private readonly List<(string Start, int File)> _starts = [];

    private readonly Dictionary<string, List<string>> _scripts = new(StringComparer.Ordinal);

    /// <summary>The served names of the files, in the order of kit.parts: the order they are linked in.</summary>
    public string[] Files { get; }

    public PartStyles(IEnumerable<(string Path, string[] On)> entries)
    {
        var linked = entries.Where(e => e.On.Length > 0).ToList();
        Files = [.. linked.Select(e => KitCss.Served(e.Path))];
        for (var i = 0; i < linked.Count; i++)
            foreach (var name in linked[i].On)
            {
                if (name.EndsWith('*')) { _starts.Add((name[..^1], i)); continue; }
                if (!_names.TryGetValue(name, out var list)) _names[name] = list = [];
                list.Add(i);
            }
        _lookup = _names.GetAlternateLookup<ReadOnlySpan<char>>();
    }

    private static readonly Regex GivesClass = new(@"(?:\bclass(?:Name)?\s*[:=](?!=)|classList\.(?:add|toggle|replace)\(|setAttribute\(\s*['""]class['""]\s*,)(?<rest>[^\n]*)", RegexOptions.Compiled);
    private static readonly Regex Quoted = new(@"'(?<t>[^'\n]*)'|""(?<t>[^""\n]*)""|`(?<t>[^`\n]*)`", RegexOptions.Compiled);
    private static readonly Regex Imports = new(@"/a/[0-9a-f]{16}/(?<path>[A-Za-z0-9._/-]+\.js)", RegexOptions.Compiled);

    /// <summary>Reads the scripts as they are served (path and text): what classes each gives its nodes, its imports included.</summary>
    public void Read(IReadOnlyDictionary<string, string> scripts)
    {
        var own = new Dictionary<string, bool[]>(StringComparer.Ordinal);
        Span<char> word = stackalloc char[96];
        foreach (var (path, text) in scripts)
        {
            var needed = new bool[Files.Length];
            foreach (Match gives in GivesClass.Matches(text))
                foreach (Match quoted in Quoted.Matches(gives.Groups["rest"].Value))
                    foreach (var name in quoted.Groups["t"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                        Mark(needed, word, ".", Encoding.UTF8.GetBytes(name), default);
            own[path] = needed;
        }
        foreach (var path in scripts.Keys)
        {
            var all = new bool[Files.Length];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var next = new Stack<string>([path]);
            while (next.TryPop(out var at))
            {
                if (!seen.Add(at) || !own.TryGetValue(at, out var needed)) continue;
                for (var i = 0; i < Files.Length; i++) all[i] |= needed[i];
                foreach (Match import in Imports.Matches(scripts[at])) next.Push(import.Groups["path"].Value);
            }
            var files = Files.Where((_, i) => all[i]).ToList();
            if (files.Count > 0) _scripts[path] = files;
        }
    }

    /// <summary>Adds to <paramref name="uses"/> the files its scripts and the markup need.</summary>
    public void Add(ReadOnlySpan<byte> html, PageUses uses)
    {
        if (Files.Length == 0) return;
        for (var i = uses.Files.Count - 1; i >= 0; i--)
            if (_scripts.TryGetValue(uses.Files[i], out var built)) foreach (var file in built) uses.Add(file);
        Span<bool> needed = Files.Length <= 256 ? stackalloc bool[Files.Length] : new bool[Files.Length];
        Span<char> word = stackalloc char[96];
        // the writer encodes every "<" of a text and of an attribute's value, so a "<" opens a tag
        for (var at = html.IndexOf((byte)'<'); at >= 0; at = html.IndexOf((byte)'<'))
        {
            html = html[(at + 1)..];
            var end = 0;
            while (end < html.Length && html[end] is not ((byte)' ' or (byte)'>' or (byte)'/' or (byte)'\n')) end++;
            if (end > 2 && html[0] == 'b' && html[1] == '-') Mark(needed, word, default, html[..end], default);
            var i = end;
            while (i < html.Length && html[i] != '>')
            {
                if (html[i] is (byte)' ' or (byte)'/' or (byte)'\n' or (byte)'\t' or (byte)'\r') { i++; continue; }
                var from = i;
                while (i < html.Length && html[i] is not ((byte)' ' or (byte)'=' or (byte)'>' or (byte)'/' or (byte)'\n')) i++;
                if (i == from) { i++; continue; }
                var name = html[from..i];
                if (name.StartsWith("data-"u8)) Mark(needed, word, "[", name, "]");
                if (i >= html.Length || html[i] != '=') continue;
                i++;
                var quote = i < html.Length && html[i] is (byte)'"' or (byte)'\'' ? html[i++] : (byte)0;
                var start = i;
                while (i < html.Length && (quote != 0 ? html[i] != quote : html[i] is not ((byte)' ' or (byte)'>'))) i++;
                if (name.SequenceEqual("class"u8))
                {
                    var value = html[start..i];
                    foreach (var range in value.SplitAny(" \n\t"u8))
                        if (value[range].Length > 0) Mark(needed, word, ".", value[range], default);
                }
                if (quote != 0 && i < html.Length) i++;
            }
            html = html[Math.Min(i, html.Length)..];
        }
        for (var i = 0; i < Files.Length; i++) if (needed[i]) uses.Add(Files[i]);
    }

    private void Mark(Span<bool> needed, Span<char> word, ReadOnlySpan<char> before, ReadOnlySpan<byte> name, ReadOnlySpan<char> after)
    {
        if (before.Length + name.Length + after.Length > word.Length) return;
        before.CopyTo(word);
        var n = before.Length + Encoding.UTF8.GetChars(name, word[before.Length..]);
        after.CopyTo(word[n..]);
        ReadOnlySpan<char> said = word[..(n + after.Length)];
        if (_lookup.TryGetValue(said, out var files)) foreach (var f in files) needed[f] = true;
        foreach (var (start, f) in _starts) if (!needed[f] && said.StartsWith(start, StringComparison.Ordinal)) needed[f] = true;
    }
}
