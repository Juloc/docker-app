using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace Base.Web;

/// <summary>
/// Route values of a <c>[ServiceEndpoint]</c> path (<c>/api/routes/{id}</c>): each <c>{name}</c> binds to the property of the same name (any case) of the service's input record, typed by that property.
/// The plan is made once at start and a wrong one stops the start: a value with no such property, a type that cannot be read from text, a name twice. At a request a value that does not parse is "no such address" (404, as with a route
/// constraint, but the list of declared addresses keeps the plain pattern); when the body (or, for a GET, the query) also names the property, the route wins and a different value is refused (400), so a caller cannot send one id in the address
/// and another in the body to slip past a check on the address.
/// </summary>
internal sealed class RouteBinding
{
    internal sealed record Slot(string RouteName, string JsonName, Type Type);

    public static readonly RouteBinding None = new([]);

    private RouteBinding(Slot[] slots) => Slots = slots;

    public Slot[] Slots { get; }
    public bool Any => Slots.Length > 0;

    /// <summary>The names of the route values of a path in order; null when a segment is a brace that is not a whole <c>{name}</c> segment.</summary>
    public static string[]? Names(string path)
    {
        var names = new List<string>();
        foreach (var segment in path.Split('/'))
        {
            if (!segment.Contains('{') && !segment.Contains('}')) continue;
            if (segment.Length < 3 || segment[0] != '{' || segment[^1] != '}') return null;
            var name = segment[1..^1];
            if (!char.IsAsciiLetter(name[0]) || !name.All(char.IsAsciiLetterOrDigit)) return null;
            names.Add(name);
        }
        return [.. names];
    }

    /// <summary>The path with every route value written as <c>{}</c>: two paths with the same shape are the same address.</summary>
    public static string Shape(string path) => string.Join('/', path.Split('/').Select(s => s.StartsWith('{') ? "{}" : s.ToLowerInvariant()));

    public static RouteBinding Plan(Type input, string path, string serviceName, JsonSerializerOptions json)
    {
        var names = Names(path) ?? throw new InvalidOperationException($"{serviceName}: the path '{path}' has a brace that is not a whole segment {{name}}.");
        if (names.Length == 0) return None;
        if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length) throw new InvalidOperationException($"{serviceName}: the path '{path}' names a route value twice.");
        var info = json.GetTypeInfo(input);
        if (info.Kind != JsonTypeInfoKind.Object) throw new InvalidOperationException($"{serviceName}: the path '{path}' has a route value but the input {input.Name} is not a record of properties.");
        var slots = new List<Slot>();
        foreach (var name in names)
        {
            var property = info.Properties.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                ?? info.Properties.FirstOrDefault(p => string.Equals((p.AttributeProvider as MemberInfo)?.Name, name, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"{serviceName}: the route value {{{name}}} of '{path}' has no property of that name in {input.Name}.");
            if (!TryParse(property.PropertyType, "", probe: true, out _)) throw new InvalidOperationException($"{serviceName}: the route value {{{name}}} binds to {input.Name}.{(property.AttributeProvider as MemberInfo)?.Name} of type {property.PropertyType.Name}, which cannot be read from text (string, Guid, whole numbers, decimal, bool, DateOnly or an enum).");
            slots.Add(new Slot(name, property.Name, property.PropertyType));
        }
        return new RouteBinding([.. slots]);
    }

    /// <summary>
    /// Reads a text as the type. <paramref name="probe"/> only asks whether the type is one that can be read (the text is not looked at). A string is any non-empty text; a number the invariant form; an enum by its name (never a number: that would
    /// name a value the enum does not have).
    /// </summary>
    internal static bool TryParse(Type type, string text, bool probe, out object? value)
    {
        value = null;
        var t = Nullable.GetUnderlyingType(type) ?? type;
        if (t == typeof(string)) { value = text; return probe || text.Length > 0; }
        if (t == typeof(Guid)) { var ok = Guid.TryParse(text, out var g); value = g; return probe || ok; }
        if (t == typeof(int)) { var ok = int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n); value = n; return probe || ok; }
        if (t == typeof(long)) { var ok = long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n); value = n; return probe || ok; }
        if (t == typeof(short)) { var ok = short.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n); value = n; return probe || ok; }
        if (t == typeof(decimal)) { var ok = decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n); value = n; return probe || ok; }
        if (t == typeof(bool)) { var ok = bool.TryParse(text, out var b); value = b; return probe || ok; }
        if (t == typeof(DateOnly)) { var ok = DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d); value = d; return probe || ok; }
        if (t.IsEnum)
        {
            if (probe) return true;
            var ok = text.Length > 0 && !char.IsDigit(text[0]) && text[0] != '-' && Enum.TryParse(t, text, ignoreCase: true, out var e) && Enum.IsDefined(t, e!);
            value = ok ? Enum.Parse(t, text, ignoreCase: true) : null;
            return ok;
        }
        return false;
    }

    /// <summary>The route values of the request as typed values; false when one is missing or does not parse (the address does not exist).</summary>
    public bool TryRead(IEnumerable<KeyValuePair<string, object?>> routeValues, out (Slot Slot, string Text, object Value)[] read)
    {
        var all = routeValues.ToDictionary(k => k.Key, k => k.Value, StringComparer.OrdinalIgnoreCase);
        read = new (Slot, string, object)[Slots.Length];
        for (var i = 0; i < Slots.Length; i++)
        {
            if (!all.TryGetValue(Slots[i].RouteName, out var raw) || Convert.ToString(raw, CultureInfo.InvariantCulture) is not { Length: > 0 } text) return false;
            if (!TryParse(Slots[i].Type, text, probe: false, out var value) || value is null) return false;
            read[i] = (Slots[i], text, value);
        }
        return true;
    }

    /// <summary>
    /// Puts the route values into a JSON object (the body, or the query of a GET as an object of texts) and returns an error text when the body names one of them with another value. The route's value is written under the property's own JSON name and every other spelling of it
    /// is removed, so exactly one value reaches the reader.
    /// </summary>
    public static string? Merge(JsonObject body, (Slot Slot, string Text, object Value)[] read, JsonSerializerOptions json)
    {
        foreach (var (slot, _, value) in read)
        {
            foreach (var key in body.Select(p => p.Key).Where(k => string.Equals(k, slot.JsonName, StringComparison.OrdinalIgnoreCase) || string.Equals(k, slot.RouteName, StringComparison.OrdinalIgnoreCase)).ToArray())
            {
                object? given;
                try { given = JsonSerializer.Deserialize(body[key], slot.Type, json); }
                catch (Exception e) when (e is JsonException or InvalidOperationException or NotSupportedException) { given = null; }
                if (given is null || !given.Equals(value)) return $"The address and the input name different values for '{slot.RouteName}'.";
                body.Remove(key);
            }
            body[slot.JsonName] = JsonSerializer.SerializeToNode(value, slot.Type, json);
        }
        return null;
    }
}
