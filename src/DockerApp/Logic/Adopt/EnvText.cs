using System.Text.RegularExpressions;

namespace DockerApp.Adopt;

/// <summary>What of a settings file (<c>.env</c>) and of a Compose file the app may say aloud: the NAMES, never a value (pure).</summary>
public static partial class EnvText
{
    [GeneratedRegex(@"^\s*(?:export\s+)?([A-Za-z_][A-Za-z0-9_.-]*)\s*=", RegexOptions.Multiline)] private static partial Regex Assignment();
    [GeneratedRegex(@"\$\{([A-Za-z_][A-Za-z0-9_]*)\}|(?<!\$)\$([A-Za-z_][A-Za-z0-9_]*)")] private static partial Regex Reference();

    /// <summary>The names a settings file gives a value to.</summary>
    public static IReadOnlyList<string> Names(string env) =>
        [.. Assignment().Matches(env).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>
    /// The names a Compose file asks for with <c>${NAME}</c> or <c>$NAME</c> and no fallback (<c>${NAME:-x}</c> brings its own), that the settings do not give: the values the owner still has to provide. A name written as <c>$$NAME</c> is not one.
    /// </summary>
    public static IReadOnlyList<string> Missing(string compose, IReadOnlyList<string> given) =>
        [.. Reference().Matches(compose).Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Distinct(StringComparer.Ordinal).Where(n => !given.Contains(n)).Order(StringComparer.Ordinal)];
}
