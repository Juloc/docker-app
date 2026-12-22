using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Base.Web;

/// <summary>
/// The fingerprint of the arguments of a tool call (TOOL-03): <c>base64url(SHA-256(JCS(arguments)))</c>, where JCS is the canonical JSON of RFC 8785. The hub's statement names the fingerprint of the values the person approved; the door computes the same
/// of the arguments it was really given, and a write runs only when they are equal, so a model cannot change a value after the person saw it. Pure: no clock, no database. This is serialisation, not cryptography; the hash is the one of .NET.
/// <para>
/// RFC 8785 in short: no white space; an object's members sorted by their names as UTF-16 code units (<see cref="string.CompareOrdinal(string, string)"/>); a number as the ECMAScript <c>Number::toString</c> of its double value (the shortest form that reads back
/// the same, <c>1e+30</c>, <c>0.002</c>, <c>-0</c> as <c>0</c>); a string with the shortest escapes (only <c>"</c>, <c>\</c> and the controls below U+0020: <c>\b \t \n \f \r</c> or <c>\u00xx</c> in lower case; everything else as it is). Input the RFC forbids is refused with a
/// <see cref="FormatException"/>: a name used twice in one object, a string with a lone surrogate, a number that is not a finite double.
/// </para>
/// </summary>
public static class ToolArgs
{
    /// <summary>The arguments of a call that has none (or only <c>null</c>): an empty object, so "no arguments" and <c>{}</c> are one thing.</summary>
    private static readonly JsonElement Empty = JsonDocument.Parse("{}").RootElement;

    /// <summary>
    /// The fingerprint of the arguments as the door was given them; public so that a hub (JulOS) computes the arguments of a statement with the very same code (decision 578). Input the RFC forbids (a name twice in one object, a lone surrogate, a number that is
    /// not a finite double) throws a <see cref="FormatException"/> that says why.
    /// </summary>
    public static string Fingerprint(JsonElement arguments) => Hash(Canonical(arguments));

    /// <summary>
    /// The fingerprint of the arguments of a tool that takes a file (decision 881): the one of <see cref="WithShortFile"/>. The door and the AI app call this with the field the tool list names (<c>_meta.file</c>); a hub that was handed the short arguments
    /// computes the very same with <see cref="Fingerprint(JsonElement)"/> and never needs the bytes.
    /// </summary>
    /// <param name="fileField">The argument that is the tool's file, or null for a tool that takes none (then nothing is shortened).</param>
    public static string Fingerprint(JsonElement arguments, string? fileField) => Fingerprint(WithShortFile(arguments, fileField));

    /// <summary>
    /// The arguments with <c>{"name","size","sha256"}</c> in the place of the declared file: the name as it was sent (before the door cleans it), the number of bytes and the <c>base64url</c> of the SHA-256 of the DECODED bytes, computed here from the bytes themselves.
    /// It is what an approval shows and signs. Only the declared field is shortened (its name is compared without case, as the binder does); a file under any other name stays as it is. The file must be exactly <c>{"name": text, "data": base 64}</c>, else a
    /// <see cref="FormatException"/>: the short form sent in the place of a file can never pass for one, and a member beside the two would be hidden from the approval. A missing or null file has nothing to shorten.
    /// </summary>
    public static JsonElement WithShortFile(JsonElement arguments, string? fileField)
    {
        if (fileField is null || arguments.ValueKind != JsonValueKind.Object) return arguments;
        try
        {
            if (!arguments.EnumerateObject().Any(p => IsFile(p, fileField))) return arguments;
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms))
            {
                w.WriteStartObject();
                foreach (var p in arguments.EnumerateObject())
                {
                    w.WritePropertyName(p.Name);
                    if (IsFile(p, fileField)) WriteShort(w, p.Value); else p.Value.WriteTo(w);
                }
                w.WriteEndObject();
            }
            using var doc = JsonDocument.Parse(ms.ToArray());
            return doc.RootElement.Clone();
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException) { throw new FormatException("A string is not valid Unicode."); }          // the reader and the writer refuse a lone surrogate
    }

    private static bool IsFile(JsonProperty p, string fileField) => p.Value.ValueKind != JsonValueKind.Null && string.Equals(p.Name, fileField, StringComparison.OrdinalIgnoreCase);

    private static void WriteShort(Utf8JsonWriter w, JsonElement file)
    {
        string? name = null;
        byte[]? data = null;
        var members = 0;
        if (file.ValueKind == JsonValueKind.Object)
            foreach (var m in file.EnumerateObject())
            {
                members++;
                if (m.Value.ValueKind != JsonValueKind.String) continue;
                if (m.NameEquals("name")) name = m.Value.GetString();
                else if (m.NameEquals("data")) m.Value.TryGetBytesFromBase64(out data);
            }
        if (members != 2 || name is null || data is null) throw new FormatException("The file is not a name and its bytes in base 64, and nothing else.");
        w.WriteStartObject();
        w.WriteString("name", name);
        w.WriteNumber("size", data.Length);
        w.WriteString("sha256", Base64Url(SHA256.HashData(data)));
        w.WriteEndObject();
    }

    /// <summary>The fingerprint of arguments written as JSON text (internal: the tests; a hub has the public overload of the parsed arguments).</summary>
    internal static string Fingerprint(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return Fingerprint(doc.RootElement);
    }

    /// <summary>
    /// What the door checks of the arguments of EVERY call before it fingerprints or binds them, in every mode (TOOL-03, decision 352): the arguments the model sent must be one thing, read the same by the fingerprint, by the binder and by whoever shows them to a person.
    /// Refused (the text of the refusal, never a value): a name used twice in one object, at any depth, also when two names differ only in case (the fingerprint keeps them as two members and the binder reads one of them), and a name at the top that is no argument of
    /// the tool (compared without case, as the binder matches), and a number the fingerprint cannot tell from another (<see cref="NumberFits"/>). Null when the arguments are fine.
    /// </summary>
    internal static string? Refusal(JsonElement arguments, IReadOnlyList<string> fields)
    {
        if (arguments.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) return null;
        if (HasTwin(arguments)) return "A name is used twice in one object (names that differ only in case count as the same name). Nothing was done.";
        if (arguments.ValueKind == JsonValueKind.Object)
            foreach (var p in arguments.EnumerateObject())
                if (!fields.Contains(p.Name, StringComparer.OrdinalIgnoreCase))
                    return $"The arguments have a name this tool does not take (it takes: {(fields.Count == 0 ? "no arguments" : string.Join(", ", fields))}). Nothing was done.";
        if (HasBadNumber(arguments)) return "A number in the arguments is one the approval cannot tell from another: an integer above 9007199254740992, or a decimal with more than 15 significant digits. Send it as a text if it must be exact. Nothing was done.";
        return null;
    }

    /// <summary>
    /// Whether a number survives the round trip through a double, which is what the fingerprint (JCS) sees of it and what the binder does not: an integer is exact up to 2^53 (9007199254740992; above it two numbers have one fingerprint), a decimal must read as
    /// the same <see cref="decimal"/> from its own text as from the double of it (15 significant digits). A number the binder would read differently from what was approved is refused (decision 352).
    /// </summary>
    internal static bool NumberFits(JsonElement number)
    {
        var text = number.GetRawText();
        if (!number.TryGetDouble(out var d) || double.IsNaN(d) || double.IsInfinity(d)) return false;
        if (text.AsSpan().IndexOfAny('.', 'e', 'E') < 0)
            return decimal.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole) && Math.Abs(whole) <= 9007199254740992m;
        if (!decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var exact)) return true;          // beyond what a decimal holds: it can only be bound as a double, which is what was fingerprinted
        try { return exact == (decimal)double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture); }
        catch (OverflowException) { return false; }
    }

    private static bool HasBadNumber(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Number: return !NumberFits(e);
            case JsonValueKind.Object:
                foreach (var p in e.EnumerateObject()) if (HasBadNumber(p.Value)) return true;
                return false;
            case JsonValueKind.Array:
                foreach (var item in e.EnumerateArray()) if (HasBadNumber(item)) return true;
                return false;
            default: return false;
        }
    }

    private static bool HasTwin(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in e.EnumerateObject())
                    if (!names.Add(p.Name) || HasTwin(p.Value)) return true;
                return false;
            case JsonValueKind.Array:
                foreach (var item in e.EnumerateArray()) if (HasTwin(item)) return true;
                return false;
            default: return false;
        }
    }

    /// <summary><c>base64url</c> without padding of the SHA-256 of the UTF-8 bytes of a text.</summary>
    internal static string Hash(string canonical) => Base64Url(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>The canonical JSON text (RFC 8785) of a value; nothing or <c>null</c> as the arguments of a call is <c>{}</c>.</summary>
    internal static string Canonical(JsonElement value)
    {
        var sb = new StringBuilder();
        try { Write(sb, value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? Empty : value); }
        catch (InvalidOperationException) { throw new FormatException("A string is not valid Unicode."); }          // the reader refuses a lone surrogate in a text or a name
        return sb.ToString();
    }

    private static void Write(StringBuilder sb, JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                var members = new List<(string Name, JsonElement Value)>();
                foreach (var p in e.EnumerateObject()) members.Add((p.Name, p.Value));
                members.Sort(static (a, b) => string.CompareOrdinal(a.Name, b.Name));
                for (var i = 1; i < members.Count; i++)
                    if (members[i].Name == members[i - 1].Name) throw new FormatException("A name is used twice in one object.");
                sb.Append('{');
                for (var i = 0; i < members.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    String(sb, members[i].Name);
                    sb.Append(':');
                    Write(sb, members[i].Value);
                }
                sb.Append('}');
                break;
            case JsonValueKind.Array:
                sb.Append('[');
                var first = true;
                foreach (var item in e.EnumerateArray())
                {
                    if (!first) sb.Append(',');
                    first = false;
                    Write(sb, item);
                }
                sb.Append(']');
                break;
            case JsonValueKind.String: String(sb, e.GetString()!); break;
            case JsonValueKind.Number: sb.Append(Number(e.GetDouble())); break;
            case JsonValueKind.True: sb.Append("true"); break;
            case JsonValueKind.False: sb.Append("false"); break;
            case JsonValueKind.Null: sb.Append("null"); break;
            default: throw new FormatException("Not a JSON value.");
        }
    }

    private static void String(StringBuilder sb, string s)
    {
        sb.Append('"');
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { sb.Append(c).Append(s[++i]); continue; }
            if (char.IsSurrogate(c)) throw new FormatException("A string holds a lone surrogate.");
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\b': sb.Append("\\b"); break;
                case '\t': sb.Append("\\t"); break;
                case '\n': sb.Append("\\n"); break;
                case '\f': sb.Append("\\f"); break;
                case '\r': sb.Append("\\r"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }

    /// <summary>
    /// A double as ECMAScript's <c>Number::toString</c> writes it (RFC 8785, the section on number serialisation): the shortest digits that read back as the same double (.NET's <c>"R"</c>), laid out by the rules of ECMA-262: plain digits up to 21 places, a decimal
    /// point down to 6 zeros after it, else an exponent with its sign (<c>1e+21</c>, <c>5e-324</c>). Zero, whatever its sign, is <c>0</c>. NaN and the infinities cannot be JSON and are refused.
    /// </summary>
    internal static string Number(double d)
    {
        if (double.IsNaN(d) || double.IsInfinity(d)) throw new FormatException("A number is not a finite double.");
        if (d == 0) return "0";
        var r = d.ToString("R", CultureInfo.InvariantCulture);
        var negative = r[0] == '-';
        if (negative) r = r[1..];
        var e = r.IndexOfAny(['E', 'e']);
        var exponent = e < 0 ? 0 : int.Parse(r[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        var mantissa = e < 0 ? r : r[..e];
        var dot = mantissa.IndexOf('.');
        var point = dot < 0 ? mantissa.Length : dot;                       // the digits before the point
        var digits = mantissa.Replace(".", "");
        var lead = digits.Length - digits.TrimStart('0').Length;           // leading zeros move the point
        digits = digits.TrimStart('0').TrimEnd('0');
        var n = point - lead + exponent;                                   // the value is 0.<digits> times 10^n
        var k = digits.Length;
        string text;
        if (k <= n && n <= 21) text = digits + new string('0', n - k);
        else if (0 < n && n <= 21) text = digits[..n] + "." + digits[n..];
        else if (-6 < n && n <= 0) text = "0." + new string('0', -n) + digits;
        else
        {
            var x = n - 1;
            var sign = x < 0 ? "-" : "+";
            text = (k == 1 ? digits : digits[0] + "." + digits[1..]) + "e" + sign + Math.Abs(x).ToString(CultureInfo.InvariantCulture);
        }
        return negative ? "-" + text : text;
    }
}

/// <summary>
/// The id of what a write through the tool door made or changed (TOOL-03, TOOL-05), for the history line: only a <see cref="Guid"/>, written in one form, never text. First the id the answer names (the answer is a Guid, or an object with an <c>id</c> the app made), else
/// the id of the INPUT the service was really run with (<see cref="ToolBinder.BoundId"/>: the input is a Guid, or a record with a Guid <c>Id</c>), never a first match in the raw JSON, which a call with a name twice could make say another thing than the one that was bound
/// (decision 352). Null when the call names none.
/// </summary>
internal static class ToolIds
{
    public static Guid? Of(System.Text.Json.Nodes.JsonNode? answer, Guid? bound)
    {
        if (answer is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var s) && Guid.TryParse(s, out var g)) return g;
        if (answer is System.Text.Json.Nodes.JsonObject o)
            foreach (var (name, value) in o)
                if (name.Equals("id", StringComparison.OrdinalIgnoreCase) && value is System.Text.Json.Nodes.JsonValue jv && jv.TryGetValue<string>(out var t) && Guid.TryParse(t, out g)) return g;
        return bound;
    }
}
