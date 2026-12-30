using System.Text;
using System.Text.RegularExpressions;

namespace DockerApp.Stacks;

/// <summary>One variable of a settings file (<c>.env</c>): its name, the value as Compose reads it (quotes and a trailing comment taken away) and the line it stands on.</summary>
public sealed record EnvVar(string Name, string Value, int Line);

/// <summary>What <see cref="EnvFile.Parse"/> found: the variables in the order of the file, and <see cref="Why"/> when the file is not one the page may rewrite (<c>multiline</c>: a quote that is not closed on its line).</summary>
public sealed record EnvParsed(IReadOnlyList<EnvVar> Vars, string? Why);

/// <summary>
/// The settings file of a stack as a list of variables, and the edits of it (decision 89), all pure. Only the line of the variable that is changed, added or removed is touched: comments, empty lines, the order and every other line stay as they are,
/// byte for byte. A value is written plain when it is made of safe characters, else in single quotes (Compose reads those as they stand); one that holds a single quote is written in double quotes with <c>\</c>, <c>"</c> and <c>$</c> escaped. A value with
/// a line break cannot be written (a file with a quote that runs over lines is read-only here: <c>multiline</c>).
/// </summary>
public static partial class EnvFile
{
    [GeneratedRegex(@"^\s*(?:export\s+)?([A-Za-z_][A-Za-z0-9_.-]{0,127})\s*=(.*)$")] private static partial Regex Assignment();
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]{0,127}\z")] private static partial Regex NewName();
    [GeneratedRegex(@"^[A-Za-z0-9_./:@+=,-]*\z")] private static partial Regex PlainValue();

    public const int MaxValue = 4000;

    /// <summary>The first line a stack's settings file gets when a person asks for one.</summary>
    public static string Header => "# Settings of this stack, one NAME=value per line. Compose gives them to the containers.\n";

    /// <summary>A name a person may give a NEW variable (letters, digits and underscore, not starting with a digit).</summary>
    public static bool ValidName(string? name) => name is not null && NewName().IsMatch(name);

    /// <summary>Whether a value can be written (no line break, no NUL, not too long).</summary>
    public static bool ValidValue(string? value) => value is not null && value.Length <= MaxValue && value.IndexOfAny(['\n', '\r', '\0']) < 0;

    /// <summary>Whether the file has no variable and no text at all (the stack has no settings file yet).</summary>
    public static bool IsBlank(string text) => string.IsNullOrWhiteSpace(text);

    private static string[] LinesOf(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

    /// <summary>The value after the equals sign as Compose reads it; null when it opens a quote that does not close on the line.</summary>
    internal static string? Decode(string raw)
    {
        var s = raw.TrimStart();
        if (s.Length == 0) return "";
        if (s[0] == '\'')
        {
            var end = s.IndexOf('\'', 1);
            return end < 0 ? null : s[1..end];
        }
        if (s[0] == '"')
        {
            var b = new StringBuilder();
            for (var i = 1; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    i++;
                    b.Append(s[i] switch { 'n' => '\n', 'r' => '\r', 't' => '\t', _ => s[i] });
                    continue;
                }
                if (s[i] == '"') return b.ToString();
                if (s[i] == '$' && i + 1 < s.Length && s[i + 1] == '$') i++;   // "$$" is a dollar sign to Compose
                b.Append(s[i]);
            }
            return null;
        }
        // not quoted: a comment starts at a "#" that follows a space; the end is trimmed
        for (var i = 1; i < s.Length; i++)
            if (s[i] == '#' && char.IsWhiteSpace(s[i - 1])) { s = s[..i]; break; }
        return s.TrimEnd().Replace("$$", "$", StringComparison.Ordinal);
    }

    /// <summary>The variables of a file, in order. A name that stands twice is listed twice (Compose takes the last).</summary>
    public static EnvParsed Parse(string text)
    {
        var vars = new List<EnvVar>();
        var lines = LinesOf(text);
        for (var i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].TrimStart();
            if (trimmed.Length == 0 || trimmed[0] == '#') continue;
            if (Assignment().Match(lines[i]) is not { Success: true } m) continue;
            if (Decode(m.Groups[2].Value) is not { } value) return new EnvParsed(vars, "multiline");
            vars.Add(new EnvVar(m.Groups[1].Value, value, i));
        }
        return new EnvParsed(vars, null);
    }

    [GeneratedRegex(@"^\s*(?:export\s+)?([A-Za-z_][A-Za-z0-9_.-]{0,127})\s*[=:](.*)$")] private static partial Regex AnyAssignment();

    /// <summary>
    /// Every name and value the file may give Compose, read generously (for hiding them, never for writing): <c>NAME=value</c> and <c>NAME: value</c>, and a value in quotes that runs over lines, whole and line by line. <see cref="Parse"/> stops at such a
    /// quote; this goes on.
    /// </summary>
    public static IReadOnlyList<EnvVar> Everything(string text)
    {
        var vars = new List<EnvVar>();
        var lines = LinesOf(text);
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].TrimStart().StartsWith('#') || AnyAssignment().Match(lines[i]) is not { Success: true } m) continue;
            var (name, raw, at) = (m.Groups[1].Value, m.Groups[2].Value, i);
            if (Decode(raw) is { } value) { vars.Add(new EnvVar(name, value, at)); continue; }
            var quote = raw.TrimStart()[0];
            var parts = new List<string> { raw.TrimStart()[1..] };
            while (++i < lines.Length)
            {
                var end = lines[i].IndexOf(quote);
                parts.Add(end < 0 ? lines[i] : lines[i][..end]);
                if (end >= 0) break;
            }
            vars.Add(new EnvVar(name, string.Join('\n', parts), at));
            vars.AddRange(parts.Select(part => new EnvVar(name, part.Trim(), at)));
        }
        return vars;
    }

    /// <summary>
    /// The file with the same names and a placeholder for every value, so a text can be rendered without the settings: empty stays empty, digits become a number, <c>true</c> and <c>false</c> stay, a path stays a path, else <c>env-name</c>.
    /// </summary>
    public static string Placeholders(string text) => string.Concat(Everything(text).DistinctBy(v => v.Name, StringComparer.Ordinal).Select(v => v.Name + "=" + Placeholder(v) + "\n"));

    private static string Placeholder(EnvVar v) =>
        v.Value.Length == 0 ? ""
        : v.Value.All(char.IsAsciiDigit) ? "10000"
        : v.Value is "true" or "false" ? v.Value
        : (v.Value.StartsWith('/') ? "/env-" : "env-") + v.Name.ToLowerInvariant();

    /// <summary>The line a value is written as.</summary>
    public static string Encode(string name, string value)
    {
        if (PlainValue().IsMatch(value)) return name + "=" + value;
        if (!value.Contains('\'')) return name + "='" + value + "'";
        return name + "=\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal).Replace("$", "$$", StringComparison.Ordinal) + "\"";
    }

    /// <summary>The file with the variable set: its last line rewritten, or a new line at the end. Null when the file cannot be rewritten or the name or value cannot be written.</summary>
    public static string? Set(string text, string name, string value)
    {
        if (!ValidValue(value) || Parse(text) is not { Why: null } parsed) return null;
        var existing = parsed.Vars.LastOrDefault(v => v.Name == name);
        if (existing is null && !ValidName(name)) return null;
        var lines = LinesOf(text).ToList();
        if (existing is not null)
        {
            // keep the "export " of the line when it had one
            var export = Regex.IsMatch(lines[existing.Line], @"^\s*export\s");
            lines[existing.Line] = (export ? "export " : "") + Encode(name, value);
            return string.Join('\n', lines);
        }
        var body = text.Length == 0 || text.EndsWith('\n') ? text : text + "\n";
        return body + Encode(name, value) + "\n";
    }

    /// <summary>The file without the lines that give the variable a value. Null when the file cannot be rewritten.</summary>
    public static string? Remove(string text, string name)
    {
        if (Parse(text) is not { Why: null } parsed) return null;
        var gone = parsed.Vars.Where(v => v.Name == name).Select(v => v.Line).ToHashSet();
        return string.Join('\n', LinesOf(text).Where((_, i) => !gone.Contains(i)));
    }
}
