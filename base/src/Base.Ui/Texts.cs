using System.Collections.Frozen;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Base.Ui;

/// <summary>The texts of one language. The values are already HTML-encoded UTF-8, so writing one costs a lookup and a copy.</summary>
public sealed class TextSet
{
    public static readonly TextSet Empty = new("de", FrozenDictionary<string, byte[]>.Empty);

    private readonly FrozenDictionary<string, byte[]> _values;
    private readonly FrozenDictionary<string, byte[]>.AlternateLookup<ReadOnlySpan<char>> _lookup;
    private FormatSpec? _format;
    public string Language { get; }

    internal TextSet(string language, FrozenDictionary<string, byte[]> values)
    {
        Language = language;
        _values = values;
        _lookup = values.GetAlternateLookup<ReadOnlySpan<char>>();
    }

    /// <summary>The text of a key. A missing key throws: it is a mistake in the code, never an empty string on a page.</summary>
    public byte[] Get(string key) => _values.TryGetValue(key, out var v) ? v : throw new KeyNotFoundException($"No text '{key}' in language '{Language}'.");

    /// <summary>The text of a key when there is one: for a key that a server code chooses (<c>err.</c> + the code), where a code the texts do not know falls back to a text of its own.</summary>
    public bool TryGet(string key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out byte[]? value) => _values.TryGetValue(key, out value);

    /// <summary>
    /// The text for a count (the 0.x <c>tp()</c>): <c>key.one</c> for exactly 1, else <c>key.other</c>. The key is joined in a stack buffer and looked up by span, so a count in every row of a list allocates nothing.
    /// A missing text throws like <see cref="Get"/>.
    /// </summary>
    public byte[] GetPlural(string key, int n)
    {
        var suffix = n == 1 ? ".one" : ".other";
        Span<char> joined = key.Length + 6 <= 128 ? stackalloc char[128] : new char[key.Length + 6];
        key.CopyTo(joined);
        suffix.CopyTo(joined[key.Length..]);
        var name = joined[..(key.Length + suffix.Length)];
        return _lookup.TryGetValue(name, out var v) ? v : throw new KeyNotFoundException($"No text '{name}' in language '{Language}'.");
    }

    /// <summary>The words and patterns of numbers, sizes, dates and relative times of this language, read once from the <c>fmt.*</c> texts (a text set without them reads as English).</summary>
    public FormatSpec Format => _format ??= FormatSpec.From(this);

    public bool Has(string key) => _values.ContainsKey(key);
    public IEnumerable<string> Keys => _values.Keys;
}

/// <summary>
/// The texts of the base and of the app: two plain files per module, <c>Texts/de.txt</c> and <c>Texts/en.txt</c>, lines <c>key = value</c>, embedded
/// in the assembly and read once at start. Both languages must hold the same keys, in every module; otherwise the start fails (and so does the test),
/// so no page shows a missing text. German is the default language.
/// </summary>
public static partial class Texts
{
    public const string Default = "de";
    public static readonly string[] Languages = ["de", "en"];

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]*$")]
    private static partial Regex Key();

    /// <summary>
    /// Reads the files of every assembly, the base's first and the app's last. The same key in two modules is a mistake and stops the start (the error names the key and
    /// both files), unless the later module says it on purpose: a line <c>#! override</c> right above the key, in both languages (0.x let an app replace single texts
    /// of the base; here it must be written down, so a key taken by chance is never silently replaced). A key of one module that is marked but replaces nothing also stops the start.
    /// </summary>
    public static IReadOnlyDictionary<string, TextSet> Load(params Assembly[] assemblies) =>
        LoadModules(assemblies.Select(a => (a.GetName().Name!, (Func<string, TextReader>)(l => OpenResource(a, l)))));

    /// <summary>The same from readers (the tests give text without an assembly). A module is its name and a function that opens its file of a language.</summary>
    internal static IReadOnlyDictionary<string, TextSet> LoadModules(IEnumerable<(string Name, Func<string, TextReader> Open)> modules)
    {
        var result = new Dictionary<string, TextSet>();
        var perModule = new List<(string Name, Dictionary<string, string>[] Files, HashSet<string>[] Overrides)>();
        foreach (var (name, open) in modules)
        {
            var read = Languages.Select(l => Read(name, open(l), l)).ToArray();
            var files = read.Select(r => r.Values).ToArray();
            var missing = files[0].Keys.Except(files[1].Keys).Select(k => $"'{k}' only in de").Concat(files[1].Keys.Except(files[0].Keys).Select(k => $"'{k}' only in en")).ToArray();
            if (missing.Length > 0) throw new InvalidOperationException($"The texts of {name} differ between languages: {string.Join(", ", missing)}.");
            for (var i = 0; i < Languages.Length; i++)
            {
                var other = read[1 - i].Overrides;
                var odd = read[i].Overrides.Except(other).FirstOrDefault();
                if (odd is not null) throw new InvalidOperationException($"The text '{odd}' is marked '#! override' in {name} texts/{Languages[i]}.txt but not in texts/{Languages[1 - i]}.txt.");
            }
            perModule.Add((name, files, read.Select(r => r.Overrides).ToArray()));
        }
        for (var i = 0; i < Languages.Length; i++)
        {
            var all = new Dictionary<string, byte[]>();
            var owner = new Dictionary<string, string>();
            foreach (var (module, files, overrides) in perModule)
            {
                foreach (var (key, value) in files[i])
                {
                    var marked = overrides[i].Contains(key);
                    if (all.ContainsKey(key))
                    {
                        if (!marked) throw new InvalidOperationException($"The text '{key}' exists twice: in {owner[key]} (texts/{Languages[i]}.txt) and in {module} (texts/{Languages[i]}.txt). Give the one of {module} a new name, or write '#! override' on the line above it to replace the text of {owner[key]} on purpose.");
                    }
                    else if (marked) throw new InvalidOperationException($"The text '{key}' in {module} (texts/{Languages[i]}.txt) is marked '#! override' but no earlier module has that key.");
                    all[key] = Html.EncodeToBytes(value);
                    owner[key] = module;
                }
            }
            result[Languages[i]] = new TextSet(Languages[i], all.ToFrozenDictionary());
        }
        return result;
    }

    private static TextReader OpenResource(Assembly assembly, string language)
    {
        var resource = $"texts/{language}.txt";
        return new StreamReader(assembly.GetManifestResourceStream(resource) ?? throw new InvalidOperationException($"{assembly.GetName().Name} has no {resource}."));
    }

    private static (Dictionary<string, string> Values, HashSet<string> Overrides) Read(string module, TextReader reader, string language)
    {
        using var _ = reader;
        var resource = $"{module} texts/{language}.txt";
        var values = new Dictionary<string, string>();
        var overrides = new HashSet<string>();
        var n = 0;
        var markNext = false;
        while (reader.ReadLine() is { } line)
        {
            n++;
            var trimmed = line.AsSpan().TrimStart();
            if (trimmed.IsEmpty) { markNext = false; continue; }
            if (trimmed[0] == '#') { if (trimmed.StartsWith("#! override")) markNext = true; continue; }
            var eq = line.IndexOf('=');
            var key = eq > 0 ? line[..eq].Trim() : "";
            if (!Key().IsMatch(key)) throw new InvalidOperationException($"{resource}:{n}: a line is 'key = value' with a key of lower-case letters, digits, dots and dashes.");
            if (!values.TryAdd(key, line[(eq + 1)..].Trim())) throw new InvalidOperationException($"{resource}:{n}: the key '{key}' exists twice.");
            if (markNext) overrides.Add(key);
            markNext = false;
        }
        return (values, overrides);
    }
}
