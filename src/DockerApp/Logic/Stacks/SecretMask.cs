using System.Text.RegularExpressions;

namespace DockerApp.Stacks;

/// <summary>What <see cref="SecretMask.Apply"/> made of a text: the text with <c>***</c> where a secret stood, and how many values were masked (never which).</summary>
public sealed record Masked(string Text, int Count);

/// <summary>
/// Hides secrets in a text that a tool hands to an AI (decision 179). Pure. Two ways, both at once: the values the app knows for a stack (every value of its settings file, and the values of its Compose <c>environment</c> entries whose name looks secret) are
/// replaced wherever they appear, longest first; and some shapes are replaced whatever the value is (<c>KEY=value</c>, <c>KEY: value</c>, <c>"KEY": "value"</c> with a secret-looking name, <c>Password=...;</c> and <c>Pwd=</c> in a connection string, the user info of
/// <c>scheme://user:pass@host</c>, an <c>Authorization</c> header, a PEM private key). A value is hidden as <c>***</c>. The person's own pages do not use this; they show what is there.
/// </summary>
public sealed partial class SecretMask
{
    public const string Stars = "***";
    public const int MinKnown = 6, MaxKnown = 300;

    private const string Words = "PASSWORD|PASSWD|PWD|SECRET|TOKEN|KEY|PRIVATE|CREDENTIAL|AUTH|SALT|DSN|CONNECTION|COOKIE|SESSION|API";
    private const string Name = @"[A-Za-z0-9_.\-]*(?:" + Words + @")[A-Za-z0-9_.\-]*";

    [GeneratedRegex("(?:" + Words + ")", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex Word();
    [GeneratedRegex(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----.*?(?:-----END [A-Z0-9 ]*PRIVATE KEY-----|\z)", RegexOptions.Singleline | RegexOptions.CultureInvariant)] private static partial Regex Pem();
    [GeneratedRegex(@"(?<pre>\bAuthorization[""']?)[ \t]*[:=][ \t]*[""']?(?<scheme>Bearer|Basic)[ \t]+(?<v>[^\s""',;]+)[""']?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex AuthHeader();
    [GeneratedRegex(@"(?<pre>\b(?:Password|Pwd))[ \t]*=[ \t]*(?<v>[^;\r\n""']+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex Connection();
    [GeneratedRegex(@"(?<pre>\b[A-Za-z][A-Za-z0-9+.\-]*://)(?<v>[^\s:/@""'<>]+:[^\s@/""'<>]+)(?=@)", RegexOptions.CultureInvariant)] private static partial Regex UserInfo();
    [GeneratedRegex(@"(?<pre>(?<![A-Za-z0-9_.\-])" + Name + @"[""']?)(?:[ \t]*=[ \t]*|[ \t]*:(?:[ \t]+|(?=[""'])))(?:(?<q>[""'])(?<v>[^""'\r\n]*)\k<q>|(?<v>[^\s""',;&]+))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex KeyValue();

    private readonly Regex? _known;

    /// <summary>Nothing known: only the shapes are hidden.</summary>
    public static SecretMask Shapes { get; } = new([]);

    /// <summary>A mask for the values of one stack (values under <see cref="MinKnown"/> characters are left out: they would hide ordinary words).</summary>
    public SecretMask(IEnumerable<string> known)
    {
        var values = known.Where(v => v.Length >= MinKnown).Distinct(StringComparer.Ordinal).OrderByDescending(v => v.Length).Take(MaxKnown).Select(Regex.Escape).ToList();
        if (values.Count > 0) _known = new Regex(string.Join('|', values), RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromSeconds(2));
    }

    /// <summary>Whether a name (a setting, an environment entry, a key in a text) looks like one that holds a secret.</summary>
    public static bool IsSecretName(string name) => Word().IsMatch(name);

    /// <summary>The values of a settings file (<c>.env</c>): all of them; the file is the stack's own and holds what the containers get.</summary>
    public static IEnumerable<string> EnvValues(string? envText) => string.IsNullOrWhiteSpace(envText) ? [] : EnvFile.Parse(envText).Vars.Select(v => v.Value);

    /// <summary>The values of the <c>environment</c> entries of a Compose text whose name looks secret (<c>NAME=value</c> and <c>NAME: value</c>; a reference like <c>${NAME}</c> is no value).</summary>
    public static IEnumerable<string> ComposeSecretValues(string? compose) =>
        string.IsNullOrEmpty(compose) ? [] : NamedValues(compose).Concat(ComposeModel.SecretValues(compose)).Distinct(StringComparer.Ordinal);      // also a password whose name does not say so (decision 259)

    private static IEnumerable<string> NamedValues(string compose)
    {
        foreach (Match m in KeyValue().Matches(compose))
        {
            var v = m.Groups["v"].Value;
            if (v.Length > 0 && !v.StartsWith("${", StringComparison.Ordinal) && v != Stars) yield return v;
        }
    }

    /// <summary>The text with the secrets hidden, and how many values were hidden.</summary>
    public Masked Apply(string? text)
    {
        if (string.IsNullOrEmpty(text)) return new(text ?? "", 0);
        var n = 0;
        var s = text;
        if (_known is not null) s = _known.Replace(s, _ => { n++; return Stars; });
        s = Pem().Replace(s, _ => { n++; return Stars; });
        s = Replace(AuthHeader(), s, ref n, m => m.Groups["pre"].Value + " " + m.Groups["scheme"].Value + " " + Stars);
        s = Replace(Connection(), s, ref n, m => m.Groups["pre"].Value + " " + Stars);
        s = Replace(UserInfo(), s, ref n, m => m.Groups["pre"].Value + Stars);
        s = Replace(KeyValue(), s, ref n, m => m.Groups["pre"].Value + " " + Stars);
        return new(s, n);
    }

    /// <summary>The lines of a list, each hidden on its own (a line of a log or of a diff); the count is the sum.</summary>
    public (List<string> Lines, int Count) ApplyAll(IEnumerable<string> lines)
    {
        var count = 0;
        var result = new List<string>();
        foreach (var l in lines) { var m = Apply(l); count += m.Count; result.Add(m.Text); }
        return (result, count);
    }

    /// <summary>The word of an Authorization header (its secret is the part after it, hidden by its own shape).</summary>
    private static bool IsScheme(string v) => v.Equals("Bearer", StringComparison.OrdinalIgnoreCase) || v.Equals("Basic", StringComparison.OrdinalIgnoreCase)
        || v.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) || v.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase);

    // The tool door's own net blanks a whole text that holds NAME=value or NAME: value with a secret-looking name, whatever the value is. So a hidden value is written without the sign (NAME ***) and the rest of the text reaches the AI.
    private static string Replace(Regex re, string s, ref int n, Func<Match, string> shown)
    {
        var count = 0;
        var result = re.Replace(s, m =>
        {
            var v = m.Groups["v"].Value;
            if (v.Length == 0 || v.StartsWith("${", StringComparison.Ordinal) || IsScheme(v)) return m.Value;
            if (v != Stars) count++;                                  // a value that a known value already hid is counted there; only its sign goes
            return shown(m);
        });
        n += count;
        return result;
    }
}
