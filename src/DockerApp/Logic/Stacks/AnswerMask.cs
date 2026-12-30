using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Base.Core;

namespace DockerApp.Stacks;

/// <summary>
/// Hides the values of a stack's settings in a WHOLE answer to a tool: every text of it, whatever field it stands in, and the words of an error. Pure. A value of three characters and more is <c>***</c> wherever it stands, also the way Compose writes
/// it (<c>$$</c>) and with the characters a shortened image reference drops; of a setting whose name looks secret the parts between <c>:</c>, <c>/</c> and <c>@</c> too. The stack's own name is left: the caller said it. Nobody's field is picked by
/// hand, so a new field of an answer is covered as it is.
/// </summary>
public sealed partial class AnswerMask
{
    private const int MinValue = 3, MinPart = 4, MinInId = 16;

    [GeneratedRegex(@"[^A-Za-z0-9._:/@+-]")] private static partial Regex Dropped();

    private readonly string[] _values;

    public AnswerMask(IEnumerable<EnvVar> settings, string stack)
    {
        var values = new HashSet<string>(StringComparer.Ordinal);
        void Add(string value, int min) { if (value.Length >= min && value != stack) values.Add(value); }
        foreach (var setting in settings)
        {
            Add(setting.Value, MinValue);
            Add(setting.Value.Replace("$", "$$", StringComparison.Ordinal), MinValue);
            Add(Dropped().Replace(setting.Value, ""), MinValue);
            if (SecretMask.IsSecretName(setting.Name))
                foreach (var part in setting.Value.Split(':', '/', '@')) Add(part, MinPart);
        }
        _values = [.. values.OrderByDescending(v => v.Length)];
    }

    /// <summary>The text with every value hidden. A text that is an id of the app (a job, a change) loses only a long value: a short one stands in it by chance.</summary>
    public string Text(string text)
    {
        var min = Guid.TryParse(text, out _) ? MinInId : MinValue;
        foreach (var value in _values)
            if (value.Length >= min) text = text.Replace(value, SecretMask.Stars, StringComparison.Ordinal);
        return text;
    }

    /// <summary>The answer with every value hidden, in the value or in the error.</summary>
    public Result<T> Hide<T>(Result<T> answer)
    {
        if (_values.Length == 0) return answer;
        if (!answer.Ok)
        {
            var error = answer.Error!;
            return error with { Message = Text(error.Message), Fields = error.Fields?.ToDictionary(f => f.Key, f => Text(f.Value)) };
        }
        var changed = false;
        var node = Walk(JsonSerializer.SerializeToNode(answer.Value), ref changed);
        return changed ? node.Deserialize<T>()! : answer;
    }

    private JsonNode? Walk(JsonNode? node, ref bool changed)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var name in o.Select(p => p.Key).ToArray())
                {
                    var was = o[name];
                    var now = Walk(was, ref changed);
                    if (!ReferenceEquals(was, now)) o[name] = now;
                }
                return o;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++)
                {
                    var was = a[i];
                    var now = Walk(was, ref changed);
                    if (!ReferenceEquals(was, now)) a[i] = now;
                }
                return a;
            case JsonValue v when v.GetValueKind() == JsonValueKind.String:
                var text = v.GetValue<JsonElement>().GetString()!;
                var hidden = Text(text);
                if (hidden == text) return v;
                changed = true;
                return JsonValue.Create(hidden);
            default:
                return node;
        }
    }
}
