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

    /// <summary>The languages the app offers, de and en first (decision 561); the same list on every set of the app.</summary>
    public IReadOnlyList<string> Offered { get; init; } = Texts.Languages;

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
    /// <summary>The languages of an app that lists no more: German and English (decision 561: <c>BaseAppOptions.Languages</c> adds more).</summary>
    public static readonly string[] Languages = ["de", "en"];

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]*$")]
    private static partial Regex Key();

    /// <summary>
    /// Reads the files of every assembly, the base's first and the app's last. The same key in two modules is a mistake and stops the start (the error names the key and
    /// both files), unless the later module says it on purpose: a line <c>#! override</c> right above the key, in both languages (0.x let an app replace single texts
    /// of the base; here it must be written down, so a key taken by chance is never silently replaced). A key of one module that is marked but replaces nothing also stops the start.
    /// </summary>
    public static IReadOnlyDictionary<string, TextSet> Load(params Assembly[] assemblies) => Load(Languages, assemblies);

    /// <summary>
    /// The same for the languages of an app (decision 561): <c>de</c> and <c>en</c> first and complete, then any further language (<c>id</c>), whose files may miss keys: a missing key reads as the English text. A further language
    /// that the last assembly (the app) lists but has no <c>texts/&lt;language&gt;.txt</c> for stops the start; the base's own assemblies may have no file for it.
    /// </summary>
    public static IReadOnlyDictionary<string, TextSet> Load(IReadOnlyList<string> languages, params Assembly[] assemblies) =>
        LoadModules(languages, assemblies.Select(a => (a.GetName().Name!, (Func<string, TextReader?>)(l => OpenResource(a, l)))));

    /// <summary>The same from readers (the tests give text without an assembly). A module is its name and a function that opens its file of a language, or gives null when it has none.</summary>
    internal static IReadOnlyDictionary<string, TextSet> LoadModules(IEnumerable<(string Name, Func<string, TextReader?> Open)> modules) => LoadModules(Languages, modules);

    /// <summary>Whether a language code is one the app may list: two or three lower-case letters.</summary>
    public static bool IsLanguageCode(string? code) => code is { Length: 2 or 3 } && code.All(char.IsAsciiLetterLower);

    internal static IReadOnlyDictionary<string, TextSet> LoadModules(IReadOnlyList<string> languages, IEnumerable<(string Name, Func<string, TextReader?> Open)> modules)
    {
        if (languages.Count < 2 || languages[0] != "de" || languages[1] != "en") throw new InvalidOperationException("The languages of an app start with de and en.");
        foreach (var l in languages) if (!IsLanguageCode(l) || languages.Count(x => x == l) > 1) throw new InvalidOperationException($"The language '{l}' is no language code (two or three lower-case letters) or is listed twice.");
        var result = new Dictionary<string, TextSet>();
        var list = modules.ToList();
        var perModule = new List<(string Name, Dictionary<string, string>?[] Files, HashSet<string>[] Overrides)>();
        for (var m = 0; m < list.Count; m++)
        {
            var (name, open) = list[m];
            var read = new (Dictionary<string, string> Values, HashSet<string> Overrides)?[languages.Count];
            for (var i = 0; i < languages.Count; i++)
            {
                var reader = open(languages[i]);
                if (reader is null)
                {
                    if (i < 2 || m == list.Count - 1) throw new InvalidOperationException($"{name} has no texts/{languages[i]}.txt" + (i < 2 ? "." : $", but the app lists the language '{languages[i]}': add the file (it may hold only the app's own texts that have a translation; the rest reads as English) or take the language out of BaseAppOptions.Languages."));
                    continue;
                }
                read[i] = Read(name, reader, languages[i]);
            }
            var files = read.Select(r => r?.Values).ToArray();
            var missing = files[0]!.Keys.Except(files[1]!.Keys).Select(k => $"'{k}' only in de").Concat(files[1]!.Keys.Except(files[0]!.Keys).Select(k => $"'{k}' only in en")).ToArray();
            if (missing.Length > 0) throw new InvalidOperationException($"The texts of {name} differ between languages: {string.Join(", ", missing)}.");
            for (var i = 2; i < languages.Count; i++)
                if (files[i] is { } extra && extra.Keys.FirstOrDefault(k => !files[1]!.ContainsKey(k)) is { } stray)
                    throw new InvalidOperationException($"The text '{stray}' is in {name} texts/{languages[i]}.txt but not in texts/en.txt: every text needs its English line, the other languages fall back to it.");
            // the mark '#! override' is the same in every pair of languages that both have the key
            for (var i = 0; i < languages.Count; i++)
                for (var j = 0; j < languages.Count; j++)
                {
                    if (i == j || read[i] is not { } a || files[j] is not { } other) continue;
                    var odd = a.Overrides.FirstOrDefault(k => other.ContainsKey(k) && !read[j]!.Value.Overrides.Contains(k));
                    if (odd is not null) throw new InvalidOperationException($"The text '{odd}' is marked '#! override' in {name} texts/{languages[i]}.txt but not in texts/{languages[j]}.txt.");
                }
            perModule.Add((name, files, read.Select(r => r?.Overrides ?? []).ToArray()));
        }
        // de and en: complete, collisions and marks checked; a further language lays its lines over the English set (a missing key reads as English)
        for (var i = 0; i < languages.Count; i++)
        {
            var all = new Dictionary<string, byte[]>();
            var owner = new Dictionary<string, string>();
            foreach (var (module, files, overrides) in perModule)
            {
                if (i >= 2)
                {
                    // every English line of the module stands, the module's own line of this language replaces it; so a later module that replaces a key in English also drops an earlier module's line of this language
                    foreach (var (key, english) in files[1]!) all[key] = Html.EncodeToBytes(files[i] is { } own && own.TryGetValue(key, out var mine) ? mine : english);
                    continue;
                }
                var file = files[i]!;
                foreach (var (key, value) in file)
                {
                    var marked = overrides[i].Contains(key);
                    if (all.ContainsKey(key))
                    {
                        if (!marked) throw new InvalidOperationException($"The text '{key}' exists twice: in {owner[key]} (texts/{languages[i]}.txt) and in {module} (texts/{languages[i]}.txt). Give the one of {module} a new name, or write '#! override' on the line above it to replace the text of {owner[key]} on purpose.");
                    }
                    else if (marked) throw new InvalidOperationException($"The text '{key}' in {module} (texts/{languages[i]}.txt) is marked '#! override' but no earlier module has that key.");
                    all[key] = Html.EncodeToBytes(value);
                    owner[key] = module;
                }
            }
            result[languages[i]] = new TextSet(languages[i], all.ToFrozenDictionary()) { Offered = languages };
        }
        return result;
    }

    private static TextReader? OpenResource(Assembly assembly, string language) =>
        assembly.GetManifestResourceStream($"texts/{language}.txt") is { } stream ? new StreamReader(stream) : null;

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
