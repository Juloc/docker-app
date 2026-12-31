using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Base.Web;

/// <summary>What was made of the answer of a tool: the text, how many values were removed, and whether the text was cut.</summary>
internal readonly record struct ToolText(string Text, int Removed, bool Cut);

/// <summary>
/// The last step before the answer of a tool leaves the app (TOOL-05, the limits of the tool door): anything shaped like a key, a token or a password is taken out, and the text is cut to a size. A model must never be handed a secret a service happened to
/// carry, and an answer is never unbounded. This is a net, not the way a service keeps its secrets: a service that shows one is marked <c>Secret</c> and is never a tool (TOOL-04).
/// <list type="bullet">
/// <item>By NAME: a member called <c>password</c>, <c>passwd</c>, <c>secret</c>, <c>credential</c> or <c>authorization</c> (anywhere in the name), or ending in <c>token</c>, <c>key</c> or <c>cookie</c> (one or many; case and the signs between words do not matter: <c>api_key</c>, <c>apiKey</c>, <c>sessionTokens</c>). Its value, whatever it is, becomes <c>"[removed]"</c>. This takes more than it must (<c>monkey</c>): too much is the safe side.</item>
/// <item>By WORD (decision 352): a member with one of the words <c>pwd</c>, <c>pass</c>, <c>pin</c>, <c>otp</c>, <c>totp</c>, <c>seed</c>, <c>mnemonic</c>, <c>private</c> or <c>signature</c> in its name (split at signs and at the change from small to capital letters: <c>pinCode</c>, <c>otp_secret</c>, <c>isPrivate</c>, but not <c>passenger</c> or <c>spinner</c>), whatever the length of the value (a PIN is four digits). A true or false under such a name is left, because a flag is no secret.</item>
/// <item>By PAIR in a text (decision 352): inside a text value, <c>name: value</c> or <c>name=value</c> where the name is one of a secret by the rules above (<c>password: hunter2</c>, <c>Server=x;Password=abc;</c> of a connection string, <c>?token=abc</c> of an address): the whole text becomes <c>"[removed]"</c>. So does a text with the credentials of an address (<c>scheme://user:password@host</c>).</item>
/// <item>MARKED (decision 1168): a member its output record declares <see cref="Base.Service.NotSecretAttribute"/> (a digest the next call needs) keeps a text that is hex or base 64 of at most 128 characters, without the question of its entropy; any other text there is removed. Names, tokens of this family, JWTs and pairs are asked as everywhere, and only the declared place is let through (<see cref="AnswerMarks"/>).</item>
/// <item>By SHAPE: a text value that is a token of this family (<c>bat_</c>), a JWT, a PEM block, a <c>Bearer</c> header, or a long run of letters, digits and <c>+/=_-</c> with no space and the high entropy of random bytes (32 characters or more, at least 3.5 bits a character, and not a Guid). A Guid, a date and a title with spaces stay, and so does the cursor of a list under the name <c>next</c>, <c>nextCursor</c>, <c>cursor</c> or <c>after</c> (<see cref="Base.Core.Page{T}.Next"/> is 43 characters of base 64 and has the entropy of one, and a model that cannot read it back cannot turn the page): there only the entropy is not asked about, and only for a text that is base 64 (no space, at most 1000 characters); a token of this family, a JWT, a PEM block, a header or a pair in a text under such a name is still taken out.</item>
/// </list>
/// </summary>
internal static class ToolAnswer
{
    public const string Removed = "[removed]";
    private const int MaxDepth = 32;
    private const int LongestRun = 200_000;

    private static readonly string[] Anywhere = ["password", "passwd", "passphrase", "secret", "credential", "authorization"];
    private static readonly string[] Endings = ["token", "tokens", "key", "keys", "cookie", "cookies", "apikey", "apikeys"];

    private static readonly HashSet<string> SecretWords = new(["pwd", "pass", "pin", "otp", "totp", "seed", "mnemonic", "private", "signature"], StringComparer.Ordinal);

    /// <summary>Whether a name has one of the words of a secret in it (<see cref="SecretWords"/>), the words being what is between signs and where a small letter meets a capital: <c>pinCode</c>, <c>otp_secret</c>, <c>X-Pwd</c>.</summary>
    internal static bool SecretWord(string name)
    {
        var start = 0;
        for (var i = 0; i <= name.Length; i++)
        {
            var end = i == name.Length || !char.IsAsciiLetterOrDigit(name[i]) || (i > start && char.IsAsciiLetterUpper(name[i]) && char.IsAsciiLetterLower(name[i - 1]));
            if (!end) continue;
            if (i > start && SecretWords.Contains(name[start..i].ToLowerInvariant())) return true;
            start = i < name.Length && char.IsAsciiLetterOrDigit(name[i]) ? i : i + 1;
        }
        return false;
    }

    /// <summary>Whether a member name is one of a secret (see the class).</summary>
    public static bool SecretName(string name) => SecretNameOld(name) || SecretWord(name);

    private static bool SecretNameOld(string name)
    {
        Span<char> flat = name.Length <= 128 ? stackalloc char[128] : new char[name.Length];
        var n = 0;
        foreach (var c in name) if (char.IsAsciiLetterOrDigit(c)) flat[n++] = char.ToLowerInvariant(c);
        var s = flat[..n];
        foreach (var a in Anywhere) if (s.Contains(a, StringComparison.Ordinal)) return true;
        foreach (var e in Endings) if (s.EndsWith(e, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>The names under which a text is a cursor of a list (see the class): its shape is not asked about, its name still is.</summary>
    private static bool CursorName(string name) => name.Equals("next", StringComparison.OrdinalIgnoreCase) || name.Equals("nextCursor", StringComparison.OrdinalIgnoreCase)
        || name.Equals("cursor", StringComparison.OrdinalIgnoreCase) || name.Equals("after", StringComparison.OrdinalIgnoreCase);

    /// <summary>A name, a colon or an equals sign (with white space around), and the start of a value: <c>password: x</c>, <c>token=abc</c>, <c>Server=x;Password=abc</c>, <c>"key": "k"</c>. The name is a run of letters, digits and <c>_.-</c> that does not continue from before.</summary>
    private static readonly Regex Pair = new("""(?<![A-Za-z0-9_.\-])([A-Za-z0-9_.\-]{1,64})["']?[ \t]*[:=][ \t]*(?=[^\s;,&])""", RegexOptions.Compiled | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));

    /// <summary>The credentials of an address: <c>scheme://user:password@host</c>.</summary>
    private static readonly Regex UrlCredentials = new("""[A-Za-z][A-Za-z0-9+.\-]*://[^\s/?#@:]*:[^\s/?#@]+@""", RegexOptions.Compiled | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));

    /// <summary>Whether a text holds a secret in the words of a person: a pair with a secret name, or an address with credentials (see the class). A text that takes too long to look at is taken out too.</summary>
    public static bool SecretText(string v)
    {
        if (v.Length < 6 || v.Length > LongestRun || v.AsSpan().IndexOfAny(':', '=') < 0) return false;
        try
        {
            if (v.Contains("://", StringComparison.Ordinal) && UrlCredentials.IsMatch(v)) return true;
            for (var m = Pair.Match(v); m.Success; m = m.NextMatch())
                if (SecretName(m.Groups[1].Value)) return true;
            return false;
        }
        catch (RegexMatchTimeoutException) { return true; }
    }

    /// <summary>Whether a text value is shaped like a secret (see the class). <paramref name="cursor"/>: it is the value of a member that holds the cursor of a list, so the entropy of random bytes is not asked about.</summary>
    public static bool SecretShape(string v, bool cursor = false)
    {
        if (v.Length < 20) return false;
        if (v.StartsWith("bat_", StringComparison.Ordinal) || v.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) || v.Contains("-----BEGIN ", StringComparison.Ordinal)) return true;
        if (v.StartsWith("eyJ", StringComparison.Ordinal) && v.Count(c => c == '.') == 2 && v.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')) return true;
        if (cursor || v.Length < 32 || v.Length > LongestRun) return false;
        foreach (var c in v) if (!(char.IsAsciiLetterOrDigit(c) || c is '+' or '/' or '=' or '_' or '-')) return false;
        if (Guid.TryParse(v, out _)) return false;
        return Entropy(v) >= 3.5;
    }

    /// <summary>The Shannon entropy of a text, in bits a character.</summary>
    internal static double Entropy(string v)
    {
        var counts = new Dictionary<char, int>();
        foreach (var c in v) counts[c] = counts.GetValueOrDefault(c) + 1;
        var h = 0d;
        foreach (var n in counts.Values) { var p = (double)n / v.Length; h -= p * Math.Log2(p); }
        return h;
    }

    /// <summary>The value cleaned of what looks like a secret, and how many values were taken out (the value itself is changed in place and returned).</summary>
    public static JsonNode? Filter(JsonNode? node, out int removed, AnswerMarks? marks = null)
    {
        removed = 0;
        return Walk(node, marks, 0, ref removed);
    }

    private static JsonNode? Walk(JsonNode? node, AnswerMarks? marks, int depth, ref int removed)
    {
        switch (node)
        {
            case null: return null;
            case JsonObject o:
                if (depth >= MaxDepth) { removed++; return JsonValue.Create(Removed); }
                foreach (var name in o.Select(p => p.Key).ToArray())
                {
                    var child = o[name];
                    if (child is null) continue;
                    // a true or false under a name that is a secret only by one of its words (isPrivate) is no secret; every other value of such a name is
                    if (SecretName(name) && !(!SecretNameOld(name) && child is JsonValue { } flag && flag.TryGetValue<bool>(out _))) { o[name] = JsonValue.Create(Removed); removed++; continue; }
                    // a cursor of a list keeps its place under its name, if it is base 64 and short; whatever else is under such a name is looked at like any text
                    if (CursorName(name) && child is JsonValue { } cursor && cursor.TryGetValue<string>(out var text) && text.Length <= 1000 && text.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '=' or '+' or '/') && !SecretShape(text, cursor: true)) continue;
                    var clean = Walk(child, marks?.Member(name), depth + 1, ref removed);
                    if (!ReferenceEquals(clean, child)) o[name] = clean;          // a node that is already in the tree cannot be put in again
                }
                return o;
            case JsonArray a:
                if (depth >= MaxDepth) { removed++; return JsonValue.Create(Removed); }
                for (var i = 0; i < a.Count; i++)
                {
                    var child = a[i];
                    var clean = Walk(child, marks?.Item, depth + 1, ref removed);
                    if (!ReferenceEquals(clean, child)) a[i] = clean;
                }
                return a;
            case JsonValue v when v.TryGetValue<string>(out var s):
                var marked = marks?.NotSecret == true;
                if (marked && s.Length > 0 && !AnswerMarks.IsDigest(s) || SecretShape(s, cursor: marked) || SecretText(s)) { removed++; return JsonValue.Create(Removed); }
                return v;
            default: return node;
        }
    }

    /// <summary>The text of an answer: filtered, then cut to <paramref name="maxChars"/> (never in the middle of a character).</summary>
    public static ToolText Text(JsonNode? value, int maxChars, AnswerMarks? marks = null)
    {
        var clean = Filter(value, out var removed, marks);
        var text = clean is null ? "null" : clean.ToJsonString(Plain);
        if (text.Length <= maxChars) return new ToolText(text, removed, false);
        var end = maxChars;
        if (char.IsHighSurrogate(text[end - 1])) end--;
        return new ToolText(text[..end], removed, true);
    }

    private static readonly JsonSerializerOptions Plain = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
}
