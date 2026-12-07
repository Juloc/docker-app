using System.Text;

namespace DockerApp.Install;

/// <summary>
/// What of a foreign program's file may go to the AI for a review, pure (decision 73, AI-01): the Compose text with every value of an environment entry replaced by <c>&lt;hidden&gt;</c> (a secret may have been pasted into it), and the NAMES of the
/// settings the person gave (never their values). The file's other words (images, ports, volumes) are what the review is about and stay. The AI is a model on the other side of the hub: nothing that could be a secret leaves the machine.
/// </summary>
public static class ForeignRules
{
    public const string Hidden = "<hidden>";
    public const int MaxPromptChars = 24_000;

    /// <summary>The file with the values of the environment hidden: the lines under an <c>environment:</c> key, as a list (<c>- A=b</c>) or a map (<c>A: b</c>).</summary>
    public static string StripValues(string compose)
    {
        var lines = compose.Replace("\r\n", "\n").Split('\n');
        var output = new StringBuilder();
        var envIndent = -1;
        foreach (var line in lines)
        {
            var trimmed = line.TrimStart();
            var indent = line.Length - trimmed.Length;
            if (envIndent >= 0 && trimmed.Length > 0 && indent <= envIndent) envIndent = -1;
            if (envIndent >= 0 && trimmed.Length > 0 && !trimmed.StartsWith('#')) { output.Append(Hide(line, trimmed, indent)).Append('\n'); continue; }
            output.Append(line).Append('\n');
            if (trimmed.StartsWith("environment:", StringComparison.Ordinal)) envIndent = indent;
            // `environment: {A: b}` or `environment: [A=b]` on one line is hidden as a whole
            if (trimmed.StartsWith("environment:", StringComparison.Ordinal) && trimmed["environment:".Length..].Trim() is { Length: > 0 } rest && !rest.StartsWith('#'))
            {
                output.Length -= line.Length + 1;
                output.Append(line[..indent]).Append("environment: ").Append(Hidden).Append('\n');
                envIndent = -1;
            }
        }
        return output.ToString().TrimEnd('\n');
    }

    private static string Hide(string line, string trimmed, int indent)
    {
        var pad = line[..indent];
        var dash = trimmed.StartsWith("- ", StringComparison.Ordinal);
        var entry = dash ? trimmed[2..] : trimmed;
        var cut = dash ? entry.IndexOf('=') : entry.IndexOf(':');
        if (cut < 0) return pad + (dash ? "- " : "") + entry.TrimEnd();     // a name alone (`- A`) has no value
        return pad + (dash ? "- " : "") + entry[..cut].TrimEnd() + (dash ? "=" : ": ") + Hidden;
    }

    /// <summary>The names of the settings of a .env text (the part before the first <c>=</c> of each line that is no comment).</summary>
    public static IReadOnlyList<string> EnvNames(string env) =>
        [.. env.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#') && l.Contains('=')).Select(l => l[..l.IndexOf('=')].Trim()).Where(n => n.Length is > 0 and <= 80 && n.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '_')).Distinct().Take(100)];

    public static string System(string language) =>
        "You review a Docker Compose file for the owner of a small home server who wants to run a program of someone else. Say in at most eight short lines, in " + language + ", what the program probably is, what it can reach on the machine "
        + "(ports, folders of the host, the Docker socket, capabilities, privileged mode, other networks) and whether anything about the file looks risky or unusual, with one clear recommendation. Do not repeat the file. Values of settings are hidden on purpose; "
        + "never ask for them. If you do not know the program, say so.";

    public static string Prompt(string name, string compose, IReadOnlyList<string> envNames)
    {
        var text = StripValues(compose);
        if (text.Length > MaxPromptChars) text = text[..MaxPromptChars] + "\n# (cut)";
        return "Program name: " + name + "\nSettings the owner will give (names only): " + (envNames.Count == 0 ? "none" : string.Join(", ", envNames)) + "\n\nCompose file (values of the environment are hidden):\n" + text;
    }
}
