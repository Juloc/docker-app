using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using Base.Service;

namespace Base.Web;

/// <summary>
/// Where the answer of a tool holds a member marked <see cref="NotSecretAttribute"/>, built at start from the output record the way it is serialized, so the filter (<see cref="ToolAnswer"/>) knows the place without asking the text. One node per type:
/// its members by their name in the JSON, and what the items of a list or the values of a dictionary hold.
/// </summary>
internal sealed class AnswerMarks
{
    private readonly Dictionary<string, AnswerMarks> _members = new(StringComparer.Ordinal);
    private AnswerMarks? _each;

    /// <summary>The member holds a digest (<see cref="IsDigest"/>): the filter does not ask about its entropy.</summary>
    public bool NotSecret { get; private init; }

    public AnswerMarks? Member(string name) => _members.GetValueOrDefault(name) ?? (_dictionary ? _each : null);

    /// <summary>What an item of a list holds.</summary>
    public AnswerMarks? Item => _dictionary ? null : _each;

    private bool _dictionary;

    /// <summary>A node with one member, for the part of a refusal that carries the answer of another tool (the preview).</summary>
    public static AnswerMarks Under(string name, AnswerMarks of)
    {
        var node = new AnswerMarks();
        node._members[name] = of;
        return node;
    }

    private static readonly Regex Digest = new(@"^(?:[0-9a-fA-F]+|[A-Za-z0-9+/]+={0,2}|[A-Za-z0-9_\-]+={0,2})\z", RegexOptions.Compiled | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));

    /// <summary>The longest text a marked member may hold.</summary>
    public const int Longest = 128;

    /// <summary>Hex or base 64 (either alphabet, not both), at most <see cref="Longest"/> characters.</summary>
    public static bool IsDigest(string value) => value.Length <= Longest && Digest.IsMatch(value);

    /// <summary>The marks below <paramref name="type"/>, null when there is none. A mark on anything but a text, or on a member whose name the filter takes for a secret, stops the start.</summary>
    public static AnswerMarks? Of(Type type, JsonSerializerOptions json)
    {
        if (!HasMark(type, json, [])) return null;
        return Build(type, json, []);
    }

    private static bool HasMark(Type type, JsonSerializerOptions json, HashSet<Type> seen)
    {
        if (!seen.Add(type)) return false;
        var info = json.GetTypeInfo(type);
        if (info.Kind is JsonTypeInfoKind.Enumerable or JsonTypeInfoKind.Dictionary) return HasMark(info.ElementType!, json, seen);
        var found = false;
        foreach (var p in info.Properties)          // every one is looked at, so a wrong mark stops the start wherever it is
        {
            if (Marked(p))
            {
                if (p.PropertyType != typeof(string)) throw new InvalidOperationException($"{type.Name}.{p.Name} is marked [NotSecret] but is no text: only a digest (hex or base 64, at most {Longest} characters) can be marked.");
                if (ToolAnswer.SecretName(p.Name)) throw new InvalidOperationException($"{type.Name}.{p.Name} is marked [NotSecret] but its name is one of a secret, which the filter takes out whatever it holds: call it something else.");
                found = true;
            }
            else found |= HasMark(p.PropertyType, json, seen);
        }
        return found;
    }

    private static AnswerMarks Build(Type type, JsonSerializerOptions json, Dictionary<Type, AnswerMarks> built)
    {
        if (built.TryGetValue(type, out var known)) return known;          // a type that holds itself
        var node = built[type] = new AnswerMarks();
        var info = json.GetTypeInfo(type);
        if (info.Kind is JsonTypeInfoKind.Enumerable or JsonTypeInfoKind.Dictionary)
        {
            node._dictionary = info.Kind is JsonTypeInfoKind.Dictionary;
            node._each = Build(info.ElementType!, json, built);
        }
        else
            foreach (var p in info.Properties)
                node._members[p.Name] = Marked(p) ? new AnswerMarks { NotSecret = true } : Build(p.PropertyType, json, built);
        return node;
    }

    private static bool Marked(JsonPropertyInfo p) => p.AttributeProvider is MemberInfo member && member.IsDefined(typeof(NotSecretAttribute), inherit: true);
}
