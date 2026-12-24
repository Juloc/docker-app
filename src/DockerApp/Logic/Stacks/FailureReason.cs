namespace DockerApp.Stacks;

/// <summary>
/// Why Compose or the engine refused to start something, where the app knows it (decision 240): a fixed code with a plain sentence (<c>err.&lt;code&gt;</c>) instead of "a step failed". The engine's own words go to the log only, with the values
/// of the stack's environment taken out.
/// </summary>
public static class FailureReason
{
    /// <summary>No free address range for a new network.</summary>
    public const string NoAddressRange = "no_address_range";

    private static readonly string[] AddressRange = ["all predefined address pools have been fully subnetted", "could not find an available, non-overlapping IPv4 address pool"];

    public static bool IsPlain(string? code) => code == NoAddressRange;

    /// <summary>The code the lines of a failed call name, or null.</summary>
    public static string? Of(IEnumerable<string> lines) =>
        lines.Any(line => AddressRange.Any(words => line.Contains(words, StringComparison.OrdinalIgnoreCase))) ? NoAddressRange : null;

    /// <summary>The lines as they may be logged: every value of the settings file (of three characters and more, longer ones first) and every secret-looking value of the Compose text is <c>***</c>.</summary>
    public static IReadOnlyList<string> Safe(IEnumerable<string> lines, string? env, string? compose)
    {
        var values = SecretMask.EnvValues(env).Concat(SecretMask.ComposeSecretValues(compose)).Where(v => v.Length >= 3).Distinct(StringComparer.Ordinal).OrderByDescending(v => v.Length).ToList();
        return [.. lines.Select(line => SecretMask.Shapes.Apply(values.Aggregate(line, (text, value) => text.Replace(value, SecretMask.Stars, StringComparison.Ordinal))).Text)];
    }
}
