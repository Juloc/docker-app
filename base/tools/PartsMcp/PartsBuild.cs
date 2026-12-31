using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Web.Catalogue;

namespace PartsMcp;

/// <summary>
/// The parts of the base as data: the same parts as <c>PARTS-INDEX.md</c>, made from the catalogue and the types when the tool is asked, so no file of them is kept in the repository. One entry per public type the catalogue covers: its folder,
/// the purpose (the first sentence of its first catalogue note), the catalogue ids, the enums it takes (variants), the names of its factories, the states it knows and its public properties and constructors.
/// </summary>
internal static partial class PartsBuild
{
    private const BindingFlags Public = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
    private const int NoteMax = 160;

    public static string Name(Type t) => t.IsGenericTypeDefinition ? t.Name[..t.Name.IndexOf('`')] + "<>" : t.Name;

    /// <summary>The first sentence of a note (up to the first full stop followed by a space or the end), spaces collapsed, cut with … when it is longer than <paramref name="max"/>.</summary>
    public static string FirstSentence(string note, int max = NoteMax)
    {
        var text = Spaces().Replace(note, " ").Trim();
        var end = FullStop().Match(text);
        if (end.Success) text = text[..(end.Index + 1)];
        return text.Length <= max ? text : text[..(max - 1)].TrimEnd() + "…";
    }

    public static string Json(string baseDir, IEnumerable<Catalogue.Entry> entries)
    {
        var list = entries.ToList();
        var enums = typeof(Base.Ui.IComponent).Assembly.GetExportedTypes().Where(t => t.IsEnum).ToList();
        var sources = Directory.EnumerateFiles(Path.Combine(baseDir, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains("/obj/") && !f.Contains("\\obj\\")).Order(StringComparer.Ordinal).ToList();
        var texts = sources.Select(File.ReadAllText).ToList();

        string Folder(string name)
        {
            var re = new Regex(@"\b(class|record|struct|interface|enum)\s+" + Regex.Escape(name) + @"\b");
            for (var i = 0; i < sources.Count; i++)
                if (re.IsMatch(texts[i])) return Path.GetRelativePath(baseDir, Path.GetDirectoryName(sources[i])!).Replace('\\', '/');
            return "";
        }

        var covered = list.SelectMany(e => e.Covers.Select(Catalogue.Open).Distinct().Select(t => (Type: t, Entry: e)))
            .GroupBy(x => x.Type).OrderBy(g => Name(g.Key), StringComparer.Ordinal).ToList();

        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteStartArray("parts");
            foreach (var g in covered)
            {
                var type = g.Key;
                var name = Name(type);
                var first = g.First().Entry;
                w.WriteStartObject();
                w.WriteString("name", name);
                w.WriteString("folder", Folder(type.IsGenericType ? type.Name[..type.Name.IndexOf('`')] : type.Name));
                w.WriteString("purpose", FirstSentence(first.Note));
                w.WriteStartArray("ids"); foreach (var e in g.Select(x => x.Entry)) w.WriteStringValue(e.Id); w.WriteEndArray();
                w.WriteStartArray("entries");
                foreach (var e in g.Select(x => x.Entry))
                {
                    w.WriteStartObject(); w.WriteString("id", e.Id); w.WriteString("title", e.Title); w.WriteString("group", e.Group); w.WriteString("purpose", FirstSentence(e.Note)); w.WriteEndObject();
                }
                w.WriteEndArray();

                // the enums the type takes (in a constructor, a factory or a property) or that carry its name
                var used = new List<Type>();
                foreach (var p in type.GetProperties(Public)) Add(used, p.PropertyType);
                foreach (var c in type.GetConstructors(Public)) foreach (var p in c.GetParameters()) Add(used, p.ParameterType);
                foreach (var m in type.GetMethods(Public).Where(m => m.IsStatic && !m.IsSpecialName)) foreach (var p in m.GetParameters()) Add(used, p.ParameterType);
                used.AddRange(enums.Where(e => name.Length >= 3 && e.Name.StartsWith(name.TrimEnd('<', '>'), StringComparison.Ordinal) && !used.Contains(e)));
                var variants = used.Distinct().OrderBy(e => e.Name, StringComparer.Ordinal).ToList();
                w.WriteStartArray("variants");
                foreach (var e in variants.Where(e => !e.Name.EndsWith("State", StringComparison.Ordinal)))
                {
                    w.WriteStartObject(); w.WriteString("enum", e.Name);
                    w.WriteStartArray("values"); foreach (var n in Enum.GetNames(e)) w.WriteStringValue(n); w.WriteEndArray();
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteStartArray("factories");
                foreach (var m in type.GetMethods(Public).Where(m => m.IsStatic && !m.IsSpecialName && Catalogue.Open(m.ReturnType) == type).Select(m => m.Name).Distinct().Order(StringComparer.Ordinal)) w.WriteStringValue(m);
                w.WriteEndArray();
                w.WriteStartArray("states");
                foreach (var e in variants.Where(e => e.Name.EndsWith("State", StringComparison.Ordinal)).SelectMany(Enum.GetNames)) w.WriteStringValue(e);
                w.WriteEndArray();
                w.WriteStartArray("members");
                foreach (var p in type.GetProperties(Public).Where(p => !(p.GetMethod ?? p.SetMethod!).IsStatic).OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    var set = p.SetMethod is { IsPublic: true } s ? (s.ReturnParameter.GetRequiredCustomModifiers().Any(x => x.Name == "IsExternalInit") ? "init" : "set") : "get";
                    w.WriteStartObject(); w.WriteString("name", p.Name); w.WriteString("type", Display(p.PropertyType)); w.WriteString("access", set); w.WriteEndObject();
                }
                foreach (var f in type.GetFields(Public).Where(f => !f.IsStatic && !f.IsSpecialName).OrderBy(f => f.Name, StringComparer.Ordinal))
                {
                    w.WriteStartObject(); w.WriteString("name", f.Name); w.WriteString("type", Display(f.FieldType)); w.WriteString("access", "field"); w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteStartArray("constructors");
                foreach (var c in type.GetConstructors(Public).Select(c => $"({string.Join(", ", c.GetParameters().Select(p => Display(p.ParameterType) + " " + p.Name))})").Distinct().Order(StringComparer.Ordinal)) w.WriteStringValue(c);
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n") + "\n";
    }

    private static void Add(List<Type> used, Type t)
    {
        t = Nullable.GetUnderlyingType(t) ?? t;
        if (t.IsGenericType) foreach (var a in t.GetGenericArguments()) Add(used, a);
        if (t.IsEnum && t.Assembly == typeof(Base.Ui.IComponent).Assembly) used.Add(t);
    }

    private static string Display(Type t)
    {
        if (Nullable.GetUnderlyingType(t) is { } n) return Display(n) + "?";
        if (t.IsArray) return Display(t.GetElementType()!) + "[]";
        if (t.IsGenericType) return t.Name[..t.Name.IndexOf('`')] + "<" + string.Join(", ", t.GetGenericArguments().Select(Display)) + ">";
        return t == typeof(string) ? "string" : t == typeof(int) ? "int" : t == typeof(bool) ? "bool" : t == typeof(long) ? "long" : t == typeof(double) ? "double" : t == typeof(decimal) ? "decimal" : t.Name;
    }

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"\.(?=\s|$)")] private static partial Regex FullStop();
}
