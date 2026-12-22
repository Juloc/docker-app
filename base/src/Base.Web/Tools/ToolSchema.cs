using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Base.Service;

namespace Base.Web;

/// <summary>
/// What a tool takes, read once at start from the input record of its service (TOOL-01): the JSON schema a model is shown and what the door checks before it binds (the names that must be there). The names are those the JSON door of a service reads
/// (camel case, <c>[JsonPropertyName]</c> respected), so a call binds exactly as the same call to the JSON door would. A record's constructor parameter without a default that is not nullable is required; so is a member marked <c>required</c>; everything
/// else is optional. A service whose input is one value (<c>Guid</c>, <c>string</c>, a number, a list) takes that value as ONE named field: <c>id</c> for a <see cref="Guid"/>, <c>values</c> for a list, <c>value</c> for the rest. A service that takes
/// <see cref="None"/> takes no field. An enum is an integer unless its type or member says <see cref="JsonStringEnumConverter"/>, because that is how the JSON door reads it.
/// </summary>
internal sealed record ToolShape(JsonObject Schema, string? Single, IReadOnlyList<string> Required, IReadOnlyList<string> Fields, string? FileField = null, PropertyInfo? FileProperty = null)
{
    private const int MaxDepth = 6;

    /// <summary>The name of the one field of a service whose input is a single value.</summary>
    public static string SingleName(Type t) => t == typeof(Guid) || t == typeof(Guid?) ? "id" : IsList(t) ? "values" : "value";

    public static ToolShape Of(Type input, int maxFileBytes = ToolDoorOptions.DefaultMaxFileBytes)
    {
        if (input == typeof(ToolFile)) throw new InvalidOperationException("A ToolFile is a property of the input of a tool, not its input.");
        if (input == typeof(None)) return new(Object([], []), null, [], []);
        if (IsScalar(input) || IsList(input))
        {
            var name = SingleName(input);
            var schema = Object([(name, For(input, 1, [], null))], [name]);
            return new(schema, name, [name], [name]);
        }
        var props = Properties(input);
        var schemaProps = new List<(string, JsonNode)>();
        var required = new List<string>();
        Prop? file = null;
        foreach (var p in props)
        {
            if (Unwrap(p.Type) == typeof(ToolFile))
            {
                if (file is not null) throw new InvalidOperationException($"{input.Name} has more than one ToolFile ('{file.Name}' and '{p.Name}'): a tool takes at most one file.");
                if (p.Property?.SetMethod is null) throw new InvalidOperationException($"The ToolFile '{p.Name}' of {input.Name} must be a property that can be set (a record's parameter), so the door can put in the cleaned name.");
                file = p;
                schemaProps.Add((p.Name, FileSchema(maxFileBytes)));
            }
            else schemaProps.Add((p.Name, For(p.Type, 1, [input], p.Property)));
            if (p.Required) required.Add(p.Name);
        }
        return new(Object(schemaProps, required), null, required, [.. props.Select(p => p.Name)], file?.Name, file?.Property);
    }

    /// <summary>The schema of a <see cref="ToolFile"/>: a name and the bytes in base 64.</summary>
    private static JsonObject FileSchema(int maxFileBytes) => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["name"] = new JsonObject { ["type"] = "string" },
            ["data"] = new JsonObject { ["type"] = "string", ["contentEncoding"] = "base64", ["description"] = $"the file's bytes in base64, at most {(maxFileBytes / 1048576.0).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)} MB" },
        },
        ["required"] = new JsonArray("name", "data"),
    };

    private static JsonObject Object(IEnumerable<(string Name, JsonNode Schema)> props, IEnumerable<string> required)
    {
        var o = new JsonObject { ["type"] = "object" };
        var p = new JsonObject();
        foreach (var (name, schema) in props) p[name] = schema;
        o["properties"] = p;
        var r = new JsonArray();
        foreach (var name in required) r.Add(name);
        if (r.Count > 0) o["required"] = r;
        o["additionalProperties"] = false;
        return o;
    }

    private sealed record Prop(string Name, Type Type, bool Required, PropertyInfo? Property);

    private static Type Unwrap(Type t) => Nullable.GetUnderlyingType(t) ?? t;

    private static bool IsScalar(Type type)
    {
        var t = Unwrap(type);
        return t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(Guid) || t == typeof(decimal) || t == typeof(DateTime) || t == typeof(DateTimeOffset) || t == typeof(DateOnly) || t == typeof(TimeOnly) || t == typeof(TimeSpan);
    }

    private static bool IsDictionary(Type t) => t.GetInterfaces().Append(t).Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IDictionary<,>)) || t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>);

    private static bool IsList(Type t) => t != typeof(string) && !IsDictionary(t) && typeof(IEnumerable).IsAssignableFrom(t);

    private static Type? ElementOf(Type t)
    {
        if (t.IsArray) return t.GetElementType();
        var e = t.GetInterfaces().Append(t).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>));
        return e?.GetGenericArguments()[0];
    }

    /// <summary>The members the JSON door reads: the public readable properties that are not ignored, with their JSON name and whether a call must name them.</summary>
    private static List<Prop> Properties(Type type)
    {
        var ctx = new NullabilityInfoContext();
        var result = new List<Prop>();
        var parameters = new Dictionary<string, ParameterInfo>(StringComparer.OrdinalIgnoreCase);
        // the constructor a record is read with: with a public one that takes nothing the members are set (STJ), else the one with the most parameters
        var ctors = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
        if (ctors.Length > 0 && ctors.All(c => c.GetParameters().Length > 0))
            foreach (var prm in ctors.OrderByDescending(c => c.GetParameters().Length).First().GetParameters()) if (prm.Name is not null) parameters[prm.Name] = prm;
        foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.GetIndexParameters().Length > 0 || p.GetMethod is null || p.GetCustomAttribute<JsonIgnoreAttribute>() is { Condition: JsonIgnoreCondition.Always }) continue;
            var name = p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? JsonNamingPolicy.CamelCase.ConvertName(p.Name);
            var required = p.GetCustomAttribute<System.Runtime.CompilerServices.RequiredMemberAttribute>() is not null || p.GetCustomAttribute<JsonRequiredAttribute>() is not null;
            if (parameters.TryGetValue(p.Name, out var prm))
            {
                var nullable = Nullable.GetUnderlyingType(prm.ParameterType) is not null || (!prm.ParameterType.IsValueType && ctx.Create(prm).ReadState == NullabilityState.Nullable);
                if (!prm.HasDefaultValue && !nullable) required = true;
            }
            result.Add(new Prop(name, p.PropertyType, required, p));
        }
        return result;
    }

    private static JsonNode For(Type declared, int depth, List<Type> path, PropertyInfo? member)
    {
        var t = Unwrap(declared);
        if (t == typeof(ToolFile)) throw new InvalidOperationException("A ToolFile must be a property of the input of the tool itself (at most one), not inside a list or another record.");
        if (t == typeof(string)) return new JsonObject { ["type"] = "string" };
        if (t == typeof(bool)) return new JsonObject { ["type"] = "boolean" };
        if (t == typeof(Guid)) return new JsonObject { ["type"] = "string", ["format"] = "uuid" };
        if (t == typeof(DateTimeOffset) || t == typeof(DateTime)) return new JsonObject { ["type"] = "string", ["format"] = "date-time" };
        if (t == typeof(DateOnly)) return new JsonObject { ["type"] = "string", ["format"] = "date" };
        if (t == typeof(TimeOnly)) return new JsonObject { ["type"] = "string", ["format"] = "time" };
        if (t == typeof(TimeSpan)) return new JsonObject { ["type"] = "string" };
        if (t.IsEnum) return Enum(t, member);
        if (t == typeof(float) || t == typeof(double) || t == typeof(decimal)) return new JsonObject { ["type"] = "number" };
        if (t.IsPrimitive) return new JsonObject { ["type"] = "integer" };
        if (t == typeof(JsonElement) || t == typeof(JsonNode) || t == typeof(object) || depth > MaxDepth || path.Contains(t)) return new JsonObject();
        if (IsDictionary(t))
        {
            var value = t.GetInterfaces().Append(t).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() is var d && (d == typeof(IDictionary<,>) || d == typeof(IReadOnlyDictionary<,>)))?.GetGenericArguments()[1];
            return new JsonObject { ["type"] = "object", ["additionalProperties"] = value is null ? new JsonObject() : For(value, depth + 1, path, null) };
        }
        if (IsList(t)) return new JsonObject { ["type"] = "array", ["items"] = ElementOf(t) is { } e ? For(e, depth + 1, path, null) : new JsonObject() };
        var inner = new List<(string, JsonNode)>();
        var required = new List<string>();
        var next = new List<Type>(path) { t };
        foreach (var p in Properties(t))
        {
            inner.Add((p.Name, For(p.Type, depth + 1, next, p.Property)));
            if (p.Required) required.Add(p.Name);
        }
        return Object(inner, required);
    }

    private static JsonObject Enum(Type t, PropertyInfo? member)
    {
        var asText = t.GetCustomAttributes<JsonConverterAttribute>().Any(a => a.ConverterType == typeof(JsonStringEnumConverter) || a.ConverterType?.IsSubclassOf(typeof(JsonStringEnumConverter)) == true)
                     || member?.GetCustomAttributes<JsonConverterAttribute>().Any(a => a.ConverterType == typeof(JsonStringEnumConverter) || a.ConverterType?.IsSubclassOf(typeof(JsonStringEnumConverter)) == true) == true;
        var names = System.Enum.GetNames(t);
        var values = System.Enum.GetValues(t).Cast<object>().Select(v => Convert.ToInt64(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var list = new JsonArray();
        if (asText) { foreach (var n in names) list.Add(n); return new JsonObject { ["type"] = "string", ["enum"] = list }; }
        foreach (var v in values) list.Add(v);
        return new JsonObject { ["type"] = "integer", ["enum"] = list, ["description"] = string.Join(", ", names.Select((n, i) => $"{values[i]} = {n}")) };
    }
}
